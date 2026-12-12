using System.Globalization;
using LinqCode.Abstractions.Results;
using LINQPad.Controls;

namespace LINQPad;

// 需要「结果区能输入」的那一半 Util：读一行、读密码、保活、清结果。
public static partial class Util
{
    private static int _promptSeed;

    /// <summary>在结果区弹一个输入框，等用户按回车，返回输入的内容。</summary>
    /// <remarks>
    /// 【为什么是阻塞式】参考实现的 <c>Util.ReadLine</c> 就是同步返回：脚本的下一行要拿到值才能继续。
    /// 这期间脚本线程在自己的等待循环里泵事件（<see cref="LinqCode.Runtime.Controls.ScriptDispatcher.WaitAndRun"/>），
    /// 不是「让查询结束再回调」—— 后者会把这个方法变成异步 API，旧脚本全编不过。
    /// <para>
    /// 【没有宿主时返回空串】单测 / 离线执行里没有结果区可输，
    /// 返回 <see langword="null"/> 会让下面的 <c>text.Length</c> 直接 NRE，而调用方无从预判。
    /// </para>
    /// </remarks>
    /// <returns>用户输入的内容；无法输入时为空串。</returns>
    public static string ReadLine() => ReadLine(string.Empty, string.Empty, null);

    /// <summary>同上，带提示文字。</summary>
    /// <param name="prompt">提示文字。</param>
    public static string ReadLine(string prompt) => ReadLine(prompt, string.Empty, null);

    /// <summary>同上，带提示文字与默认值。</summary>
    /// <param name="prompt">提示文字。</param>
    /// <param name="defaultValue">输入框的初始内容。</param>
    public static string ReadLine(string prompt, string defaultValue) => ReadLine(prompt, defaultValue, null);

    /// <summary>同上，带候选值（渲染成浏览器的自动补全列表）。</summary>
    /// <param name="prompt">提示文字。</param>
    /// <param name="defaultValue">输入框的初始内容。</param>
    /// <param name="suggestions">候选值。</param>
    public static string ReadLine(string prompt, string defaultValue, IEnumerable<string>? suggestions) =>
        Prompt(prompt, defaultValue, suggestions, secret: false);

    /// <summary>读一行并转成 <typeparamref name="T"/>；转不了时返回默认值。</summary>
    /// <typeparam name="T">目标类型。</typeparam>
    public static T ReadLine<T>() => ReadLine(string.Empty, default(T)!);

    /// <summary>读一行并转成 <typeparamref name="T"/>。</summary>
    /// <typeparam name="T">目标类型。</typeparam>
    /// <param name="prompt">提示文字。</param>
    public static T ReadLine<T>(string prompt) => ReadLine(prompt, default(T)!);

    /// <summary>读一行并转成 <typeparamref name="T"/>；转不了时返回 <paramref name="defaultValue"/>。</summary>
    /// <typeparam name="T">目标类型。</typeparam>
    /// <param name="prompt">提示文字。</param>
    /// <param name="defaultValue">解析失败时的返回值。</param>
    public static T ReadLine<T>(string prompt, T defaultValue)
    {
        var text = Prompt(prompt, defaultValue?.ToString() ?? string.Empty, null, secret: false);
        if (string.IsNullOrWhiteSpace(text))
        {
            return defaultValue;
        }

        try
        {
            // Convert.ChangeType 覆盖了数字 / 日期 / 布尔；枚举要单独走 Enum.Parse。
            if (typeof(T).IsEnum)
            {
                return (T)Enum.Parse(typeof(T), text.Trim(), ignoreCase: true);
            }

            return (T)Convert.ChangeType(text, typeof(T), CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or ArgumentException)
        {
            // 解析失败退回默认值：脚本作者拿到的是「没填」，比抛一个转换异常更接近意图。
            return defaultValue;
        }
    }

    /// <summary>读一个密码（输入时不显示字符）。</summary>
    /// <param name="prompt">提示文字。</param>
    public static string GetPassword(string prompt = "") => Prompt(prompt, string.Empty, null, secret: true);

    /// <summary>要求查询在脚本跑完后继续等待用户操作。</summary>
    /// <remarks>
    /// 页面上只要还有绑了处理器的控件，本仓库也会自动保活 —— 这个方法给「什么都没有、就是别退出」的场景补一个显式开关。
    /// </remarks>
    public static void KeepRunning() => LinqCode.Runtime.Results.ResultsWriter.Current?.Dispatcher.RequestKeepAlive();

    /// <summary>结束保活，让查询回到「完成」状态。</summary>
    public static void StopRunning() => LinqCode.Runtime.Results.ResultsWriter.Current?.Dispatcher.RequestStop();

    /// <summary>清空结果区。</summary>
    /// <remarks>
    /// 【为什么不抛】参考实现里这是「发一条指令给结果区」的成员，清不掉（结果区正在重建、
    /// 前端不支持）也不该让查询失败 —— 脚本作者用它只是想让输出干净一点。
    /// </remarks>
    public static void ClearResults() =>
        LinqCode.Runtime.Controls.ControlInterop.SendOrDefault(
            new ControlCommand(ControlCommandKind.ClearResults),
            "Util.ClearResults()");

    /// <summary>渲染一个输入框并阻塞等回车。</summary>
    private static string Prompt(string? prompt, string? defaultValue, IEnumerable<string>? suggestions, bool secret)
    {
        var writer = LinqCode.Runtime.Results.ResultsWriter.Current;
        var dispatcher = writer?.Dispatcher;
        if (writer is null || dispatcher is null || dispatcher.IsStopRequested)
        {
            return string.Empty;
        }

        // 没有结果区接管（CLI / 批处理）：没有任何人能点「提交」。
        // 在这里等下去就是等一个永远不会来的事件 —— 实测 lprun 下 `Util.ReadLine()` 挂到
        // 30 秒超时被杀（exit=124），与 P0-2 的「保活」是同一个判据漏在了另一条路上。
        // 控制台可读时退回标准输入；不可读（Arc / 测试进程）则按「没有输入源」返回空串。
        if (!LinqCode.Runtime.Controls.ScriptSessions.HasCommandHost(writer.QueryId))
        {
            return LinqCode.Runtime.Script.ScriptInput.ConsoleAvailable
                ? ReadStandardInput(prompt, defaultValue, secret)
                : string.Empty;
        }

        var box = new PromptBox(secret, defaultValue);
        string? result = null;
        box.Submitted += (_, _) =>
        {
            result = box.Text;
            // 收线：处理器已经跑完，会话不该因为「这里还绑着一个 Submitted」继续挂着。
            dispatcher.Detach(box);
        };

        var children = new List<Control>(3);
        if (!string.IsNullOrEmpty(prompt))
        {
            children.Add(new Span(prompt));
        }

        var listId = AddSuggestions(children, suggestions);
        if (listId is not null)
        {
            box.HtmlElement["list"] = listId;
        }

        children.Add(box);
        writer.WriteObject(new Div(children));

        while (result is null && !dispatcher.IsStopRequested)
        {
            dispatcher.WaitAndRun(TimeSpan.FromMilliseconds(120));
        }

        return result ?? string.Empty;
    }

    /// <summary>无结果区时的降级：读标准输入。</summary>
    /// <remarks>
    /// <paramref name="secret"/> 在这里没有意义（终端不做掩码），保持签名一致即可；
    /// stdin 已关闭（<c>&lt; /dev/null</c>、GUI 宿主）时 <see cref="Console.ReadLine"/>
    /// 返回 <see langword="null"/>，按「用户给了空输入」处理，返回默认值而不是抛。
    /// </remarks>
    private static string ReadStandardInput(string? prompt, string? defaultValue, bool secret)
    {
        _ = secret;
        if (!string.IsNullOrEmpty(prompt))
        {
            // 与结果输出同一条流（CLI 把 Console.Out 传给了 OutputWriter），
            // 否则提示会跑到重定向之外的地方，用户只看到程序在发呆。
            Console.Out.Write(prompt);
            Console.Out.Write(' ');
            Console.Out.Flush();
        }

        return Console.ReadLine() ?? defaultValue ?? string.Empty;
    }

    /// <summary>把候选值渲染成 <c>datalist</c>；没有候选值时返回 <see langword="null"/>。</summary>
    private static string? AddSuggestions(List<Control> children, IEnumerable<string>? suggestions)
    {
        if (suggestions is null)
        {
            return null;
        }

        var values = suggestions.Where(value => !string.IsNullOrEmpty(value)).ToArray();
        if (values.Length == 0)
        {
            return null;
        }

        var id = "lpdl-" + Interlocked.Increment(ref _promptSeed).ToString(CultureInfo.InvariantCulture);
        var builder = new System.Text.StringBuilder("<datalist id=\"").Append(id).Append("\">");
        foreach (var value in values)
        {
            builder.Append("<option value=\"").Append(System.Net.WebUtility.HtmlEncode(value)).Append("\"></option>");
        }

        children.Add(new Literal(builder.Append("</datalist>").ToString()));
        return id;
    }

    /// <summary>读一行的输入框：额外认「回车」这一条，把它当成收线信号。</summary>
    internal sealed class PromptBox : TextBox
    {
        public PromptBox(bool secret, string? defaultValue)
            : base(defaultValue, secret ? "220" : "260")
        {
            if (secret)
            {
                HtmlElement["type"] = "password";
            }
        }

        public event EventHandler? Submitted;

        internal override bool HasHandlers => base.HasHandlers || Submitted is not null;

        internal override void ApplyEvent(ControlEvent controlEvent)
        {
            if (controlEvent.Kind != ControlEventKind.Submit)
            {
                base.ApplyEvent(controlEvent);
                return;
            }

            // 回车的载荷带着当时框里的文本：先同步再触发，回调里读 box.Text 才是最新值。
            Text = controlEvent.Text ?? Text;
            Submitted?.Invoke(this, EventArgs.Empty);
        }
    }
}
