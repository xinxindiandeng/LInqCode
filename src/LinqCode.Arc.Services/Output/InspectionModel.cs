using System.Globalization;
using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Output;

/// <summary>
/// 反汇编列表里的一行：地址/偏移、助记符、操作数或伪代码；方法标题与提示也占一行。
/// </summary>
/// <param name="Gutter">行首的地址或 IL 偏移（<c>IL_0003</c>、<c>00007FF...</c>），为空表示没有。</param>
/// <param name="Mnemonic">助记符（<c>ldarg.0</c>、<c>call</c>）；C# 伪代码行留空。</param>
/// <param name="Text">余下内容：操作数、伪代码、方法标题或提示。</param>
/// <param name="IlOffset">对应的 IL 偏移；用来在三栏之间同步选中，没有关联时为 null。</param>
/// <param name="Comment">IL 常量末尾的十进制注释；单独放一列用弱化颜色显示。</param>
/// <param name="IsHeader">方法标题行：整行显示方法签名，不参与偏移同步。</param>
/// <param name="IsComment">提示行（原生生成中/失败/无代码）：用弱化斜体显示。</param>
/// <param name="MethodIndex">属于第几个方法；同名 IL 偏移在不同方法里不会串选中。</param>
public sealed record DeclarationLine(
    string Gutter,
    string Mnemonic,
    string Text,
    int? IlOffset,
    string Comment = "",
    bool IsHeader = false,
    bool IsComment = false,
    int MethodIndex = -1)
{
    /// <summary>真正的指令/伪代码行；标题与提示不是。</summary>
    public bool IsCode => !IsHeader && !IsComment;

    /// <summary>界面用：标题与提示走整行纯文本，不显示偏移/助记符列。</summary>
    public bool IsPlain => !IsCode;
}

/// <summary>
/// 检查页签：编译产物的类型/方法列表 + C# 伪代码 / IL / 原生反汇编三栏。
/// </summary>
/// <remarks>
/// 与 WPF 版一致，三栏把<b>所有方法</b>连续排下来，每个方法前插一条标题行——
/// 只在「方法下拉」里选一个的话，入口方法 <c>Main</c> 很容易被漏掉。
/// 三栏同步选中仍是这一页的核心体验：点 IL 里的 <c>call</c>，左边 C# 伪代码要跳到对应行，
/// 右边原生反汇编要跳到同一条指令。同步按「方法序号 + IL 偏移」匹配，不同方法里相同的
/// <c>IL_0000</c> 不会互相串。所以这套逻辑放在模型里、可以单测，界面只绑三个
/// <c>SelectedIndex</c>。
/// <para>
/// 原生反汇编要经 <c>LinqCode.Host.exe --inspect</c> 走进程间，拿不到时只写提示（不抛）：
/// 新前端还没随宿主一起发布，这条链路本来就是「有就用，没有也能看 IL」。
/// </para>
/// </remarks>
public sealed class InspectionModel : ObservableObject
{
    private readonly IQueryInspectionService? _service;
    private QueryInspection? _inspection;
    private NativeInspectionResult? _native;
    private string? _loadedPath;

    private IReadOnlyList<InspectedMethod> _methods = [];
    private IReadOnlyList<DeclarationLine> _csharpLines = [];
    private IReadOnlyList<DeclarationLine> _ilLines = [];
    private IReadOnlyList<DeclarationLine> _nativeLines = [];
    private int _selectedCSharpIndex = -1;
    private int _selectedIlIndex = -1;
    private int _selectedNativeIndex = -1;
    private int _selectedMethodIndex = -1;
    private int? _selectedIlOffset;
    private bool _isLoading;
    private bool _isLoadingNative;
    private bool _showCSharp = true;
    private bool _showNative = true;
    private string _statusText = string.Empty;
    private string _nativeNotes = string.Empty;
    private string _nativeEmptyHint = string.Empty;
    private string _emptyHint = string.Empty;

    /// <summary>防回环：一次点击会同时改三个选中项，不加锁就会互相触发。</summary>
    private bool _syncing;

    public InspectionModel(IQueryInspectionService? service = null)
    {
        _service = service;
    }

    /// <summary>
    /// 反编译出的方法。三栏的行集合与它一样都是<b>整体替换</b>而非增量维护——
    /// 增量 <c>Add</c> 会与 <c>ItemsControl</c> 的容器生成撞车（见 <see cref="SyntaxTableModel.Rows"/> 的注释）。
    /// </summary>
    public IReadOnlyList<InspectedMethod> Methods => _methods;

    public IReadOnlyList<DeclarationLine> CSharpLines => _csharpLines;

    public IReadOnlyList<DeclarationLine> IlLines => _ilLines;

    public IReadOnlyList<DeclarationLine> NativeLines => _nativeLines;

    public string CSharpCountText => $"C# 伪代码 · {CountCode(_csharpLines)} 行";

    public string IlCountText => $"IL · {CountCode(_ilLines)} 行";

    public string NativeCountText => $"原生反汇编 · {CountCode(_nativeLines)} 条";

    public bool IsCSharpEmpty => CountCode(_csharpLines) == 0;

    public bool IsIlEmpty => CountCode(_ilLines) == 0;

    public bool IsNativeEmpty => CountCode(_nativeLines) == 0;

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    /// <summary>原生反汇编单独进行：勾上开关时才补一次，不阻塞 IL/C#。</summary>
    public bool IsLoadingNative
    {
        get => _isLoadingNative;
        private set => SetProperty(ref _isLoadingNative, value);
    }

    /// <summary>这次产物是否已经取过原生反汇编（失败也算，避免一开开关就反复起宿主）。</summary>
    public bool HasNativeInspection => _native is not null;

    /// <summary>没有可显示的内容（无产物 / 无方法 / 未接服务）。</summary>
    public bool IsEmpty => Methods.Count == 0;

    public bool HasContent => Methods.Count > 0;

    public bool ShowCSharp
    {
        get => _showCSharp;
        set => SetProperty(ref _showCSharp, value);
    }

    public bool ShowNative
    {
        get => _showNative;
        set => SetProperty(ref _showNative, value);
    }

    /// <summary>状态行：加载中 / 方法数 / 失败原因。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>原生反汇编的说明（多半是「找不到检查宿主」）。</summary>
    public string NativeNotes
    {
        get => _nativeNotes;
        private set => SetProperty(ref _nativeNotes, value);
    }

    /// <summary>原生栏整体为空时的原因；冒烟脚本会把它写进日志。</summary>
    public string NativeEmptyHint
    {
        get => _nativeEmptyHint;
        private set => SetProperty(ref _nativeEmptyHint, value);
    }

    public string EmptyHint
    {
        get => _emptyHint;
        private set => SetProperty(ref _emptyHint, value);
    }

    public int SelectedCSharpIndex
    {
        get => _selectedCSharpIndex;
        set => SelectCSharp(value);
    }

    public int SelectedIlIndex
    {
        get => _selectedIlIndex;
        set => SelectIl(value);
    }

    public int SelectedNativeIndex
    {
        get => _selectedNativeIndex;
        set => SelectNative(value);
    }

    /// <summary>
    /// 载入一个编译产物。已经载过同一条路径就直接返回——切来切去不该反复反编译。
    /// </summary>
    public async Task LoadAsync(string? assemblyPath, CancellationToken cancellationToken = default)
    {
        if (string.Equals(_loadedPath, assemblyPath, StringComparison.OrdinalIgnoreCase) && _inspection is not null)
        {
            return;
        }

        _loadedPath = assemblyPath;
        _methods = [];
        _csharpLines = [];
        _ilLines = [];
        _nativeLines = [];
        RaisePropertyChanged(nameof(Methods));
        NotifyRowsChanged();
        ResetSelection();
        _inspection = null;
        _native = null;
        RaisePropertyChanged(nameof(HasNativeInspection));
        NativeNotes = string.Empty;
        NativeEmptyHint = string.Empty;
        RaisePropertyChanged(nameof(IsEmpty));
        RaisePropertyChanged(nameof(HasContent));

        if (string.IsNullOrWhiteSpace(assemblyPath))
        {
            // 空态文案与 WPF 版同一资源键（Results.Inspection.Empty）。
            EmptyHint = Loc("Results.Inspection.Empty", "运行查询后，可在此查看 IL 与原生代码。");
            StatusText = string.Empty;
            return;
        }

        if (_service is null)
        {
            EmptyHint = Loc("Results.Inspection.NoService", "检查服务未接入：IL 与伪代码需要 Roslyn / Cecil 反编译。");
            StatusText = string.Empty;
            return;
        }

        IsLoading = true;
        StatusText = Loc("Results.Inspection.Decompiling", "正在反编译…");
        try
        {
            var path = assemblyPath;
            var inspection = await Task.Run(() => _service.Inspect(path), cancellationToken).ConfigureAwait(true);
            if (!string.Equals(_loadedPath, path, StringComparison.OrdinalIgnoreCase))
            {
                // 期间又跑了一次，产物已经换了：这次结果作废，别把旧程序集的 IL 显示出来。
                return;
            }

            _inspection = inspection;
            // 编译器生成的类型（闭包类、<Module>）排在后面，入口方法就能落在上面，
            // 与 WPF 一样「进页签先看到 Main」。
            var userTypes = inspection.Types
                .Where(type => !type.IsCompilerGenerated)
                .Select(type => type.FullName)
                .ToHashSet(StringComparer.Ordinal);
            var ordered = inspection.AllMethods
                .OrderBy(method => userTypes.Contains(method.DeclaringTypeName) ? 0 : 1)
                .ToArray();
            _methods = ordered;
            RaisePropertyChanged(nameof(Methods));
            RaisePropertyChanged(nameof(IsEmpty));
            RaisePropertyChanged(nameof(HasContent));
            StatusText = Methods.Count == 0
                ? Loc("Results.Inspection.NoMethods", "产物里没有可显示的方法。")
                : ArcLocalizationHub.Current?.Format("Results.Inspection.MethodCount", Methods.Count)
                    ?? $"共 {Methods.Count} 个方法";
            EmptyHint = Methods.Count == 0
                ? Loc("Results.Inspection.NoMethods", "产物里没有可显示的方法。")
                : string.Empty;

            if (ShowNative && Methods.Count > 0)
            {
                await LoadNativeAsync(cancellationToken).ConfigureAwait(true);
            }

            RebuildRows();
        }
        catch (OperationCanceledException)
        {
            StatusText = Loc("Results.Cancelled", "查询已取消。");
        }
#pragma warning disable CA1031 // 反编译第三方产物可能抛任意异常：这里只做提示。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            EmptyHint = ArcLocalizationHub.Current?.Format("Results.Inspection.Failed", ex.Message)
                ?? $"反编译失败：{ex.Message}";
            StatusText = string.Empty;
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>加载原生反汇编；失败只写 <see cref="NativeNotes"/>。</summary>
    public async Task LoadNativeAsync(CancellationToken cancellationToken = default)
    {
        if (_service is null || _inspection is null || string.IsNullOrWhiteSpace(_loadedPath))
        {
            return;
        }

        var tokens = _inspection.AllMethods.Select(method => method.MetadataToken).ToArray();
        if (tokens.Length == 0)
        {
            return;
        }

        IsLoadingNative = true;
        try
        {
            var path = _loadedPath;
            var native = await _service.InspectNativeAsync(path, tokens, cancellationToken).ConfigureAwait(true);
            _native = native;
            RaisePropertyChanged(nameof(HasNativeInspection));
            // Notes 可空（旧宿主不带说明），所以先取出再判空，别直接点 Count。
            NativeNotes = native.Notes is { Count: > 0 } notes ? string.Join(" ", notes) : string.Empty;
            RebuildRows();
        }
        catch (OperationCanceledException)
        {
            NativeNotes = Loc("Results.Inspection.NativeCancelled", "原生反汇编已取消。");
        }
#pragma warning disable CA1031 // 外部进程的失败形态不可枚举（超时、退出码、协议错）。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            NativeNotes = ArcLocalizationHub.Current?.Format("Results.Inspection.NativeFailed", ex.Message)
            ?? $"原生反汇编失败：{ex.Message}";
        }
        finally
        {
            IsLoadingNative = false;
        }
    }

    /// <summary>点 IL 行：C# 与原生栏跟到同一位置。</summary>
    public void SelectIl(int index)
    {
        // 列表被整体替换时，控件会把 SelectedIndex 回写成 -1（重置）。那不是用户操作，
        // 若照收会把刚设好的选中项清掉。所以负数直接忽略。
        if (_syncing || index < 0 || index >= IlLines.Count)
        {
            return;
        }

        if (SetProperty(ref _selectedIlIndex, index, nameof(SelectedIlIndex)))
        {
            SyncFrom(Pane.Il);
        }
    }

    /// <summary>点 C# 行：IL 与原生栏跟到同一位置。</summary>
    public void SelectCSharp(int index)
    {
        if (_syncing || index < 0 || index >= CSharpLines.Count)
        {
            return;
        }

        if (SetProperty(ref _selectedCSharpIndex, index, nameof(SelectedCSharpIndex)))
        {
            SyncFrom(Pane.CSharp);
        }
    }

    /// <summary>点原生指令：回到它标注的 IL 偏移。</summary>
    public void SelectNative(int index)
    {
        if (_syncing || index < 0 || index >= NativeLines.Count)
        {
            return;
        }

        if (SetProperty(ref _selectedNativeIndex, index, nameof(SelectedNativeIndex)))
        {
            SyncFrom(Pane.Native);
        }
    }

    private enum Pane
    {
        CSharp,
        Il,
        Native,
    }

    private void SyncFrom(Pane source)
    {
        var row = RowsOf(source)[IndexOf(source)];
        _selectedMethodIndex = row.MethodIndex;
        _selectedIlOffset = row.IsCode ? row.IlOffset : null;

        _syncing = true;
        try
        {
            if (row.IsPlain)
            {
                // 标题/提示没有偏移：三栏一起落到同一个方法的标题上，别拿上一行的偏移去猜。
                foreach (var pane in OtherPanes(source))
                {
                    SelectHeader(pane, row.MethodIndex);
                }

                return;
            }

            if (source == Pane.Native)
            {
                SyncFromNative(row);
                return;
            }

            if (row.IlOffset is not { } offset)
            {
                return;
            }

            if (source == Pane.CSharp)
            {
                SelectOffset(Pane.Il, row.MethodIndex, offset);
            }
            else
            {
                SelectOffset(Pane.CSharp, row.MethodIndex, offset);
            }

            SelectNativeApprox(row.MethodIndex, offset);
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>原生行按方法内序号比例映射回 IL（WPF `SyncFromNative` 同款算法）。</summary>
    /// <remarks>
    /// 不用指令上的偏移提示：同一段 IL 往往对应一串原生指令，提示值会重复；
    /// 按「最后一条提示 ≤ 目标偏移」去挑，就会跳到方法末尾那条，看起来像选错了行。
    /// </remarks>
    private void SyncFromNative(DeclarationLine row)
    {
        var ilRows = RowsOf(Pane.Il);
        var ilIndices = CodeIndices(Pane.Il, row.MethodIndex);
        var nativeIndices = CodeIndices(Pane.Native, row.MethodIndex);
        if (ilIndices.Count == 0 || nativeIndices.Count == 0)
        {
            return;
        }

        var nativeOrdinal = nativeIndices.IndexOf(_selectedNativeIndex);
        var target = ilIndices[MapOrdinal(
            nativeOrdinal < 0 ? 0 : nativeOrdinal, nativeIndices.Count, ilIndices.Count)];

        SetPaneIndex(Pane.Il, target);
        _selectedIlOffset = ilRows[target].IlOffset;
        if (_selectedIlOffset is { } ilOffset)
        {
            SelectOffset(Pane.CSharp, row.MethodIndex, ilOffset);
        }
    }

    private void RebuildRows()
    {
        if (_methods.Count == 0)
        {
            _csharpLines = [];
            _ilLines = [];
            _nativeLines = [];
            NotifyRowsChanged();
            NativeEmptyHint = string.Empty;
            ResetSelection();
            return;
        }

        var csharp = new List<DeclarationLine>();
        var il = new List<DeclarationLine>();
        var native = new List<DeclarationLine>();
        Dictionary<int, NativeMethodDisassembly> nativeByToken = _native is null
            ? []
            : _native.Methods.ToDictionary(candidate => candidate.MetadataToken);

        for (var index = 0; index < _methods.Count; index++)
        {
            var method = _methods[index];
            csharp.Add(HeaderRow(method.DisplayName, index));
            il.Add(HeaderRow(method.DisplayName, index));
            native.Add(HeaderRow(method.DisplayName, index));

            foreach (var line in method.CSharp)
            {
                csharp.Add(new DeclarationLine(
                    line.IlOffset is { } offset ? string.Create(CultureInfo.InvariantCulture, $"IL_{offset:x4}") : string.Empty,
                    string.Empty,
                    line.Text,
                    line.IlOffset,
                    MethodIndex: index));
            }

            foreach (var line in method.Il)
            {
                var (operand, comment) = SplitComment(line.Operand);
                il.Add(new DeclarationLine(
                    string.Create(CultureInfo.InvariantCulture, $"IL_{line.Offset:x4}"),
                    line.OpCode,
                    operand,
                    line.Offset,
                    comment,
                    MethodIndex: index));
            }

            nativeByToken.TryGetValue(method.MetadataToken, out var nativeMethod);
            AddNativeRows(native, index, nativeMethod);
        }

        _csharpLines = csharp;
        _ilLines = il;
        _nativeLines = native;
        NotifyRowsChanged();
        NativeEmptyHint = DescribeNativeState();
        RestoreSelection();
    }

    private void AddNativeRows(List<DeclarationLine> rows, int methodIndex, NativeMethodDisassembly? native)
    {
        if (_native is null)
        {
            rows.Add(CommentRow(Loc("Results.Inspection.NativePending", "正在生成原生反汇编..."), methodIndex));
            return;
        }

        if (native is null)
        {
            rows.Add(CommentRow(
            Loc("Results.Inspection.NativeMissing", "没有返回此方法的原生指令（可能尚未 JIT，或宿主未提供）。"),
            methodIndex));
            return;
        }

        if (native.Instructions.Count == 0)
        {
            rows.Add(CommentRow("; " + (string.IsNullOrWhiteSpace(native.Error) ? "no native code" : native.Error), methodIndex));
            return;
        }

        // 绝对地址每台机器、每次 JIT 都不同；转成方法内的 L 偏移，三栏才能按行对照。
        var origin = ParseAddress(native.Instructions[0].Address);
        foreach (var instruction in native.Instructions)
        {
            var (mnemonic, operand) = SplitInstruction(instruction.Text);
            rows.Add(new DeclarationLine(
                RelativeAddress(instruction.Address, origin),
                mnemonic,
                operand,
                instruction.IlOffsetHint,
                MethodIndex: methodIndex));
        }
    }

    private static DeclarationLine HeaderRow(string text, int methodIndex) =>
        new(string.Empty, string.Empty, text, null, IsHeader: true, MethodIndex: methodIndex);

    private static DeclarationLine CommentRow(string text, int methodIndex) =>
        new(string.Empty, string.Empty, text, null, IsComment: true, MethodIndex: methodIndex);

    /// <summary>
    /// 取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。
    /// </summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    private string DescribeNativeState()
    {
        if (_native is null)
        {
            return string.Empty;
        }

        var error = _native.Methods
            .Select(method => method.Error)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        if (error is not null)
        {
            return error;
        }

        return _native.Methods.Count == 0 || _native.Methods.All(method => method.Instructions.Count == 0)
            ? Loc("Results.Inspection.NoNativeCode", "此产物没有可读取的本机代码。")
            : string.Empty;
    }

    private void NotifyRowsChanged()
    {
        RaisePropertyChanged(nameof(CSharpLines));
        RaisePropertyChanged(nameof(IlLines));
        RaisePropertyChanged(nameof(NativeLines));
        RaisePropertyChanged(nameof(CSharpCountText));
        RaisePropertyChanged(nameof(IlCountText));
        RaisePropertyChanged(nameof(NativeCountText));
        RaisePropertyChanged(nameof(IsCSharpEmpty));
        RaisePropertyChanged(nameof(IsIlEmpty));
        RaisePropertyChanged(nameof(IsNativeEmpty));
    }

    /// <summary>IL 常量操作数常带 <c>// 十进制</c>，拆出来用弱化颜色显示。</summary>
    private static (string Operand, string Comment) SplitComment(string operand)
    {
        var index = operand.IndexOf("  // ", StringComparison.Ordinal);
        return index < 0
            ? (operand, string.Empty)
            : (operand[..index], operand[index..]);
    }

    /// <summary>宿主输出 <c>助记符\t操作数</c>；测试替身可能只给 <c>mov rax, rcx</c>。</summary>
    private static (string Mnemonic, string Operand) SplitInstruction(string text)
    {
        var separator = text.IndexOf('\t');
        if (separator < 0)
        {
            separator = text.IndexOf(' ');
        }

        return separator < 0
            ? (text, string.Empty)
            : (text[..separator], text[(separator + 1)..]);
    }

    private static string RelativeAddress(string address, ulong? origin)
    {
        if (origin is not { } start || ParseAddress(address) is not { } current || current < start)
        {
            return address;
        }

        return string.Create(CultureInfo.InvariantCulture, $"L{current - start:x4}");
    }

    private static ulong? ParseAddress(string? address) =>
        ulong.TryParse(address, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    private static int CountCode(IReadOnlyList<DeclarationLine> rows)
    {
        var count = 0;
        foreach (var row in rows)
        {
            if (row.IsCode)
            {
                count++;
            }
        }

        return count;
    }

    private IReadOnlyList<DeclarationLine> RowsOf(Pane pane) => pane switch
    {
        Pane.CSharp => CSharpLines,
        Pane.Il => IlLines,
        _ => NativeLines,
    };

    private int IndexOf(Pane pane) => pane switch
    {
        Pane.CSharp => _selectedCSharpIndex,
        Pane.Il => _selectedIlIndex,
        _ => _selectedNativeIndex,
    };

    private static IEnumerable<Pane> OtherPanes(Pane source)
    {
        if (source != Pane.CSharp)
        {
            yield return Pane.CSharp;
        }

        if (source != Pane.Il)
        {
            yield return Pane.Il;
        }

        if (source != Pane.Native)
        {
            yield return Pane.Native;
        }
    }

    private void SetPaneIndex(Pane pane, int index)
    {
        switch (pane)
        {
            case Pane.CSharp when _selectedCSharpIndex != index:
                _selectedCSharpIndex = index;
                RaisePropertyChanged(nameof(SelectedCSharpIndex));
                break;

            case Pane.Il when _selectedIlIndex != index:
                _selectedIlIndex = index;
                RaisePropertyChanged(nameof(SelectedIlIndex));
                break;

            case Pane.Native when _selectedNativeIndex != index:
                _selectedNativeIndex = index;
                RaisePropertyChanged(nameof(SelectedNativeIndex));
                break;

            default:
                break;
        }
    }

    private void SelectHeader(Pane pane, int methodIndex)
    {
        var rows = RowsOf(pane);
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].IsHeader && rows[index].MethodIndex == methodIndex)
            {
                SetPaneIndex(pane, index);
                return;
            }
        }
    }

    /// <summary>按偏移找行：先精确命中，再取同一方法里「最后一个不超过它的偏移」。</summary>
    private int FindCodeIndex(IReadOnlyList<DeclarationLine> rows, int methodIndex, int offset)
    {
        var exact = -1;
        var nearest = -1;
        var first = -1;
        for (var index = 0; index < rows.Count; index++)
        {
            var candidate = rows[index];
            if (!candidate.IsCode || candidate.MethodIndex != methodIndex)
            {
                continue;
            }

            if (first < 0)
            {
                first = index;
            }

            if (candidate.IlOffset == offset)
            {
                exact = index;
                break;
            }

            if (candidate.IlOffset is { } value && value <= offset)
            {
                nearest = index;
            }
        }

        return exact >= 0 ? exact : nearest >= 0 ? nearest : first;
    }

    private void SelectOffset(Pane pane, int methodIndex, int offset)
    {
        var index = FindCodeIndex(RowsOf(pane), methodIndex, offset);
        if (index >= 0)
        {
            SetPaneIndex(pane, index);
        }
    }

    /// <summary>IL 行 → 原生行：按方法内序号比例映射（WPF `SelectNativeApprox` 同款算法）。</summary>
    private void SelectNativeApprox(int methodIndex, int offset)
    {
        var ilIndices = CodeIndices(Pane.Il, methodIndex);
        var nativeIndices = CodeIndices(Pane.Native, methodIndex);
        if (ilIndices.Count == 0 || nativeIndices.Count == 0)
        {
            return;
        }

        var ilRows = RowsOf(Pane.Il);
        var ilOrdinal = 0;
        for (var ordinal = 0; ordinal < ilIndices.Count; ordinal++)
        {
            var candidate = ilRows[ilIndices[ordinal]].IlOffset;
            if (candidate == offset)
            {
                ilOrdinal = ordinal;
                break;
            }

            if (candidate is { } value && value < offset)
            {
                ilOrdinal = ordinal;
            }
        }

        SetPaneIndex(Pane.Native, nativeIndices[MapOrdinal(ilOrdinal, ilIndices.Count, nativeIndices.Count)]);
    }

    private List<int> CodeIndices(Pane pane, int methodIndex)
    {
        var rows = RowsOf(pane);
        var indices = new List<int>();
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].IsCode && rows[index].MethodIndex == methodIndex)
            {
                indices.Add(index);
            }
        }

        return indices;
    }

    private static int MapOrdinal(int ordinal, int fromCount, int toCount)
    {
        if (fromCount <= 1 || toCount <= 1)
        {
            return 0;
        }

        var scaled = (int)Math.Round(ordinal * (toCount - 1.0) / (fromCount - 1));
        return Math.Clamp(scaled, 0, toCount - 1);
    }

    private void ResetSelection()
    {
        _syncing = true;
        try
        {
            _selectedMethodIndex = -1;
            _selectedIlOffset = null;
            _selectedCSharpIndex = -1;
            _selectedIlIndex = -1;
            _selectedNativeIndex = -1;
            RaisePropertyChanged(nameof(SelectedCSharpIndex));
            RaisePropertyChanged(nameof(SelectedIlIndex));
            RaisePropertyChanged(nameof(SelectedNativeIndex));
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>原生汇编异步到达会整表重建：选中项按「方法 + 偏移」补回去。</summary>
    private void RestoreSelection()
    {
        if (_selectedMethodIndex < 0)
        {
            return;
        }

        _syncing = true;
        try
        {
            SelectHeader(Pane.CSharp, _selectedMethodIndex);
            SelectHeader(Pane.Il, _selectedMethodIndex);
            SelectHeader(Pane.Native, _selectedMethodIndex);

            if (_selectedIlOffset is { } offset)
            {
                SelectOffset(Pane.Il, _selectedMethodIndex, offset);
                SelectOffset(Pane.CSharp, _selectedMethodIndex, offset);
            }
        }
        finally
        {
            _syncing = false;
        }
    }
}
