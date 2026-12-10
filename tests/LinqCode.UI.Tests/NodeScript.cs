using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using LinqCode.Abstractions.Results;
using LinqCode.UI.Results;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// 需要在真 <c>node</c> 里执行脚本的用例：本机没有 node 时标记 Skip。
/// </summary>
/// <remarks>
/// 【为什么必须真跑】上一轮的 <c>Eval</c> 拼装把 code 的字面量嵌进了函数体字符串，
/// 引号被吃掉变成 <c>eval(value)</c>；而当时四条字符串断言（含 <c>Contains("eval(")</c>）
/// 全绿。字符串形状证明不了语义 —— 只有真引擎执行一次才会报
/// <c>ReferenceError: value is not defined</c>。
/// <para>
/// 缺失 node 必须是**可见的 Skip**，不能 <c>return</c> 掉装成通过；CI 上没有 node 的平台
/// 会明确显示跳过，而不是混在通过里。
/// </para>
/// </remarks>
internal sealed class NodeFactAttribute : FactAttribute
{
    public NodeFactAttribute()
    {
        if (!NodeScript.Available)
        {
            Skip = "本机没有 node：生成的 JS 只能在字符串层面检查";
        }
    }
}

/// <summary>一次 node 执行的结果：回执 JSON、可选的状态表达式输出、以及原始文本。</summary>
internal sealed record NodeOutput(string Reply, string? State, string Raw);

/// <summary>
/// 把生成的命令脚本放进真 node 执行，再按结果区的规则读回执。
/// </summary>
/// <remarks>
/// 脚本本身依赖 <c>document.getElementById</c> 与 <c>window</c> 上的取值函数，
/// 这里用一段 prelude 造最小桩：只有断言真正用到的那几个成员。
/// 用临时文件而不是 <c>node -e</c>：命令行参数在 Windows 上走 UTF-16 → 命令行转换，
/// 含中文与引号的脚本容易在传递途中被改写，文件按 UTF-8 写进去没有这层风险。
/// </remarks>
internal static class NodeScript
{
    public static bool Available => NodePath is not null;

    private static string? NodePath { get; } = FindNode();

    /// <summary>造一个「页面上有一个元素」的桩；<paramref name="members"/> 是元素字面量的成员列表。</summary>
    public static string Element(string id, string members) =>
        $$"""
          globalThis.__elements = { {{JsonSerializer.Serialize(id)}}: {{members}} };
          globalThis.document = { getElementById: e => globalThis.__elements[e] ?? null };
          globalThis.window = globalThis;
          """;

    /// <summary>执行一条命令；<paramref name="prelude"/> 先跑，<paramref name="state"/> 在命令之后求值。</summary>
    public static NodeOutput Run(ControlCommand command, string prelude, string? state = null)
    {
        var reply = ControlCommandScript.Build(command);
        var script = $$"""
            {{prelude}}
            const __reply = {{reply}};
            const __state = {{(state is null ? "null" : state)}};
            process.stdout.write(JSON.stringify({
              reply: __reply,
              state: __state === undefined ? null : __state
            }));
            """;

        var directory = Path.Combine(Path.GetTempPath(), "lp-node", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "case.js");

        try
        {
            // node 默认按无 BOM 的 UTF-8 读源文件。
            File.WriteAllText(file, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            var raw = Execute(file);
            using var document = JsonDocument.Parse(raw);
            var root = document.RootElement;
            var stateTag = root.TryGetProperty("state", out var s) ? s : default;
            return new NodeOutput(
                Reply: root.GetProperty("reply").GetRawText(),
                State: stateTag.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? null : stateTag.GetRawText(),
                Raw: raw);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
                // 临时目录清理失败不该让测试变红。
            }
        }
    }

    private static string Execute(string file)
    {
        var info = new ProcessStartInfo(NodePath!)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };
        info.ArgumentList.Add(file);

        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(15_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("node 执行超过 15 秒：" + stderr);
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"node 退出码 {process.ExitCode}：{stderr}");
        }

        return stdout;
    }

    /// <summary>在 PATH 上找 node（Windows 带 .exe 后缀）。</summary>
    private static string? FindNode()
    {
        var name = OperatingSystem.IsWindows() ? "node.exe" : "node";
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                 .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim('"'), name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
                // PATH 里有非法字符的段直接跳过。
            }
        }

        return null;
    }
}
