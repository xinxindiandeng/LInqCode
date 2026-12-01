using System.Text.Json;

namespace LinqCode.Abstractions.Results;

/// <summary>结果区里的交互控件回传的事件种类。</summary>
/// <remarks>
/// 【为什么是固定枚举而不是字符串】跨进程 RPC 要序列化，枚举在两端都只有一份定义；
/// 用字符串就得靠「两边都记得拼对」维持一致，拼错了表现为「点了没反应」，不报错。
/// </remarks>
public enum ControlEventKind
{
    /// <summary>点击（<c>button</c> / 带 <c>onClick</c> 的链接）。</summary>
    Click,

    /// <summary>文本输入（<c>input[type=text|password]</c> / <c>textarea</c> 每次按键）。</summary>
    TextInput,

    /// <summary>勾选状态变化（<c>checkbox</c> / <c>radio</c>）。</summary>
    Checked,

    /// <summary>选中项变化（<c>select</c>）。</summary>
    Selection,

    /// <summary>滑块数值变化（<c>input[type=range]</c>）。</summary>
    Range,

    /// <summary>获得焦点。</summary>
    Focus,

    /// <summary>失去焦点。</summary>
    Blur,

    /// <summary>元素在浏览器里渲染完成（脚本侧据此翻转 <c>Control.IsReady</c>）。</summary>
    Ready,

    /// <summary>文件选择完成（<c>input[type=file]</c> 的文件名）。</summary>
    File,

    /// <summary>
    /// 在文本框里按了回车（<see cref="Util.ReadLine"/> 用它收线）。
    /// </summary>
    /// <remarks>与 <see cref="Click"/> 分开：回车是「这段输入结束」，点按钮是「这个动作发生」，脚本侧的处理不同。</remarks>
    Submit,
}

/// <summary>
/// 一条来自结果区的控件事件（结果区 JS → 宿主 → 脚本线程）。
/// </summary>
/// <remarks>
/// 【只搬运，不判定】与图表交互同一套路：JS 那边只负责「哪个元素、什么事件、当前值」，
/// 要不要触发 handler、控件状态怎么更新全在脚本侧（<c>ScriptDispatcher</c>）。
/// 这样「浏览器里点得中、Avalonia 自绘点不中」这类分叉不会出现 —— 两端的判定是同一份代码。
/// <para>
/// 【为什么字段都可空】不同事件带的载荷不同：点一下只有 id，输入框要带文本，
/// 下拉框要带索引数组。用一堆子类会把 RPC 的序列化面撑成好几倍，收益只有「类型上更严谨」。
/// </para>
/// </remarks>
/// <param name="ControlId">渲染时分配给控件的 DOM id（<c>lpctl-N</c>）。</param>
/// <param name="Kind">事件种类。</param>
/// <param name="Text">输入的文本（<see cref="ControlEventKind.TextInput"/> / <see cref="ControlEventKind.File"/>）。</param>
/// <param name="Checked">勾选状态（<see cref="ControlEventKind.Checked"/>）。</param>
/// <param name="SelectedIndexes">选中项索引（<see cref="ControlEventKind.Selection"/>）。</param>
/// <param name="Numeric">数值（<see cref="ControlEventKind.Range"/>）。</param>
public sealed record ControlEvent(
    string ControlId,
    ControlEventKind Kind,
    string? Text = null,
    bool? Checked = null,
    int[]? SelectedIndexes = null,
    int? Numeric = null)
{
    /// <summary>
    /// 解析结果区 JS 发来的一条消息；不是控件事件或格式不对时返回 <see langword="null"/>。
    /// </summary>
    /// <remarks>
    /// 【为什么不抛】这条路上「消息坏掉」与「点了一下但没命中控件」对用户是同一件事：
    /// 什么都不该发生。抛异常只会在 WebView 的消息回调里堆一堆没人看的堆栈。
    /// </remarks>
    /// <param name="json">消息原文。</param>
    public static ControlEvent? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            // 结果页上还跑着图表交互脚本，两类消息共用一个 postMessage 通道，靠 kind 分流。
            if (!root.TryGetProperty("kind", out var kindTag)
                || kindTag.ValueKind != JsonValueKind.String
                || kindTag.GetString() != "control")
            {
                return null;
            }

            if (!root.TryGetProperty("id", out var idTag)
                || idTag.ValueKind != JsonValueKind.String
                || idTag.GetString() is not { Length: > 0 } controlId)
            {
                return null;
            }

            if (!root.TryGetProperty("ev", out var eventTag)
                || eventTag.ValueKind != JsonValueKind.String
                || !TryParseKind(eventTag.GetString(), out var kind))
            {
                return null;
            }

            return new ControlEvent(
                controlId,
                kind,
                ReadString(root, "text"),
                ReadBool(root, "checked"),
                ReadIndexes(root, "sel"),
                ReadInt(root, "num"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryParseKind(string? name, out ControlEventKind kind)
    {
        foreach (var candidate in Enum.GetValues<ControlEventKind>())
        {
            // JS 侧用 camelCase（textInput），枚举是 PascalCase（TextInput）。
            if (string.Equals(name, candidate.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                kind = candidate;
                return true;
            }
        }

        kind = default;
        return false;
    }

    private static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var tag) && tag.ValueKind == JsonValueKind.String
            ? tag.GetString()
            : null;

    private static bool? ReadBool(JsonElement root, string name) =>
        root.TryGetProperty(name, out var tag)
            ? tag.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null,
            }
            : null;

    private static int? ReadInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out var tag) && tag.TryGetInt32(out var value) ? value : null;

    private static int[]? ReadIndexes(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var tag) || tag.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var values = new List<int>(tag.GetArrayLength());
        foreach (var item in tag.EnumerateArray())
        {
            if (item.TryGetInt32(out var index))
            {
                values.Add(index);
            }
        }

        return values.Count == 0 ? null : [.. values];
    }
}
