using System.Globalization;

namespace LinqCode.Core.Settings;

/// <summary>
/// 设置弹窗的编辑逻辑：草稿、搜索、校验、应用、重置全在这里，界面只负责画。
/// </summary>
/// <remarks>
/// <para>
/// 为什么不让界面直接改设置对象：设置项分散在语言 / 主题 / 超时 / 结果限制多处，
/// 而且「取消」必须能整体丢弃。这里维护一份草稿（<see cref="Value"/>），
/// 只有 <see cref="TryApply"/> 才写回绑定器，界面因此不需要自己记「改过哪些」。
/// </para>
/// <para>
/// 没有任何界面类型，两个前端（WPF / Avalonia）共用同一份行为：
/// 同样的目录、同样的搜索、同样的校验错误，避免「WPF 能存 5 项、Arc 能存 3 项」。
/// </para>
/// </remarks>
public sealed class SettingsEditor
{
    /// <summary>数字格式非法。</summary>
    public const string InvalidNumber = "Settings.Invalid.Number";

    /// <summary>数字超出允许范围。</summary>
    public const string InvalidRange = "Settings.Invalid.Range";

    /// <summary>硬超时小于软超时（跨字段约束，单条校验看不出来）。</summary>
    public const string InvalidHardCancel = "Settings.Invalid.HardCancel";

    private readonly ISettingsBinder _binder;
    private readonly Func<string, string> _resolve;
    private readonly Dictionary<string, object?> _original = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object?> _draft = new(StringComparer.Ordinal);
    private string _search = string.Empty;

    /// <param name="binder">各前端的取值桥；决定「本前端有哪些项」。</param>
    /// <param name="resolve">资源键 → 当前语言文案。</param>
    public SettingsEditor(ISettingsBinder binder, Func<string, string> resolve)
    {
        _binder = binder ?? throw new ArgumentNullException(nameof(binder));
        _resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));

        foreach (var item in SettingsCatalog.AllItems.Where(item => binder.IsSupported(item.Key)))
        {
            var value = item.Coerce(binder.Read(item.Key));
            _original[item.Key] = value;
            _draft[item.Key] = value;
        }

        SelectedPageId = FirstPageId();
    }

    /// <summary>搜索词；改动后如果当前页被过滤掉，自动落到第一页。</summary>
    public string SearchText
    {
        get => _search;
        set
        {
            _search = value ?? string.Empty;
            if (VisiblePages.All(page => !string.Equals(page.Id, SelectedPageId, StringComparison.Ordinal)))
            {
                SelectedPageId = FirstPageId();
            }
        }
    }

    /// <summary>当前可见页面（已按「本前端支持面 + 搜索词」裁剪）。</summary>
    public IReadOnlyList<SettingPage> VisiblePages => SettingsCatalog.Filter(_resolve, _search, _binder.IsSupported);

    /// <summary>当前选中页的 id。</summary>
    public string SelectedPageId { get; set; }

    /// <summary>当前页的条目；页被过滤掉时为空。</summary>
    public IReadOnlyList<SettingItem> Items =>
        VisiblePages.FirstOrDefault(page => string.Equals(page.Id, SelectedPageId, StringComparison.Ordinal))
            ?.Items
            .ToList()
        ?? [];

    /// <summary>把设置项恢复成出厂默认值（仅草稿，不落盘）。</summary>
    public void ResetAll()
    {
        foreach (var item in SettingsCatalog.AllItems)
        {
            if (_draft.ContainsKey(item.Key))
            {
                _draft[item.Key] = item.Coerce(item.Default);
            }
        }
    }

    /// <summary>单条重置。</summary>
    public void ResetItem(string key)
    {
        if (SettingsCatalog.Find(key) is { } item && _draft.ContainsKey(key))
        {
            _draft[key] = item.Coerce(item.Default);
        }
    }

    /// <summary>该条当前是否与出厂默认值相同（界面据此允许「重置」按钮置灰）。</summary>
    public bool IsDefault(string key) =>
        _draft.TryGetValue(key, out var value)
        && SettingsCatalog.Find(key) is { } item
        && Equals(item.Coerce(value), item.Coerce(item.Default));

    /// <summary>该条是否被改过。</summary>
    public bool IsChanged(string key) =>
        _draft.TryGetValue(key, out var value)
        && _original.TryGetValue(key, out var original)
        && !Equals(value, original);

    /// <summary>草稿里的当前值（已按条目类型收敛）。</summary>
    public object? Value(string key) =>
        _draft.TryGetValue(key, out var value) && SettingsCatalog.Find(key) is { } item
            ? item.Coerce(value)
            : null;

    /// <summary>数字项的显示文本；非数字项返回空串。</summary>
    public string Text(string key) => Value(key) switch
    {
        double number => number.ToString("0.###", CultureInfo.InvariantCulture),
        _ => string.Empty,
    };

    /// <summary>已改动的 key，按目录顺序（落盘与「需重启」判断都用它）。</summary>
    public IReadOnlyList<string> ChangedKeys =>
        SettingsCatalog.AllItems
            .Select(item => item.Key)
            .Where(IsChanged)
            .ToList();

    /// <summary>是否有未应用的改动。</summary>
    public bool HasChanges => ChangedKeys.Count > 0;

    /// <summary>已改动的项里是否含「需要重启」的项。</summary>
    public bool RestartRequired =>
        SettingsCatalog.AllItems.Any(item => item.RequiresRestart && IsChanged(item.Key));

    /// <summary>写勾选框；返回 null 表示成功，否则是错误资源键。</summary>
    public string? SetToggle(string key, bool value)
    {
        if (SettingsCatalog.Find(key) is not { Kind: SettingKind.Toggle } item || !_draft.ContainsKey(key))
        {
            return null;
        }

        _draft[item.Key] = value;
        return null;
    }

    /// <summary>写下拉；值不在选项里时保留原值。</summary>
    public string? SetChoice(string key, string? value)
    {
        if (SettingsCatalog.Find(key) is not { Kind: SettingKind.Choice } item || !_draft.ContainsKey(key))
        {
            return null;
        }

        var match = item.ChoiceOptions.FirstOrDefault(option =>
            string.Equals(option.Value, value ?? string.Empty, StringComparison.Ordinal));

        // 空字符串是「跟随系统」的合法取值，所以不能把 null 和空串当成「没选」。
        _draft[item.Key] = match?.Value ?? _draft[item.Key];
        return null;
    }

    /// <summary>写数字；解析失败或越界时保留原值并返回错误资源键。</summary>
    public string? SetNumber(string key, string? text)
    {
        if (SettingsCatalog.Find(key) is not { Kind: SettingKind.Number } item || !_draft.ContainsKey(key))
        {
            return null;
        }

        if (!TryParseNumber(text, out var number))
        {
            return InvalidNumber;
        }

        if (number < item.Min || number > item.Max)
        {
            return InvalidRange;
        }

        _draft[item.Key] = number;
        return null;
    }

    /// <summary>跨字段校验；返回 null 表示通过。</summary>
    public string? Validate()
    {
        if (_draft.TryGetValue(SettingsCatalog.HardCancelMs, out var hard)
            && _draft.TryGetValue(SettingsCatalog.SoftCancelMs, out var soft)
            && hard is double hardMs
            && soft is double softMs
            && hardMs < softMs)
        {
            return InvalidHardCancel;
        }

        return null;
    }

    /// <summary>
    /// 校验并写回绑定器。写回只覆盖真正改过的项，避免把没动过的值按当前默认值重写一遍。
    /// </summary>
    public bool TryApply(out IReadOnlyList<string> changed, out string? errorKey)
    {
        errorKey = Validate();
        if (errorKey is not null)
        {
            changed = [];
            return false;
        }

        var keys = ChangedKeys;
        foreach (var key in keys)
        {
            _binder.Write(key, _draft[key]);
            _original[key] = _draft[key];
        }

        changed = keys;
        return true;
    }

    /// <summary>丢弃草稿改动（取消按钮走这里）。</summary>
    public void Discard()
    {
        foreach (var pair in _original)
        {
            _draft[pair.Key] = pair.Value;
        }
    }

    /// <summary>资源键 → 当前语言文案（页标题等非条目文本也走这里）。</summary>
    public string Resolve(string key) => _resolve(key);

    /// <summary>标题文案。</summary>
    public string Label(SettingItem item) => _resolve(item.LabelKey);

    /// <summary>副标题文案；没有副标题时返回空串。</summary>
    public string Description(SettingItem item) =>
        item.HasDescription ? _resolve(item.DescriptionKey!) : string.Empty;

    /// <summary>单位文案；没有单位时返回空串。</summary>
    public string Unit(SettingItem item) => item.HasUnit ? _resolve(item.UnitKey!) : string.Empty;

    /// <summary>下拉项文案。</summary>
    public string OptionLabel(SettingOption option) => _resolve(option.LabelKey);

    /// <summary>错误资源键 → 文案。</summary>
    public string ErrorText(string errorKey) => _resolve(errorKey);

    /// <summary>第一页的 id；全部被过滤掉时为空串。</summary>
    private string FirstPageId()
    {
        var pages = VisiblePages;
        return pages.Count > 0 ? pages[0].Id : string.Empty;
    }

    /// <summary>
    /// 数字解析：先按固定区域（"1.5"），再按当前区域（"1,5"）。
    /// 只认整数与小数，不认千位分隔符——"10,000" 在这里是含混输入，宁可让用户改。
    /// </summary>
    private static bool TryParseNumber(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        return double.TryParse(trimmed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
            || double.TryParse(trimmed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out value);
    }
}
