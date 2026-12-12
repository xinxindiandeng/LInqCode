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
            Skip = "本机没有 node（已试 PATH 与常规安装目录）：生成的 JS 只能在字符串层面检查；"
                + "需要真跑时用 LQ_NODE 指向 node 可执行文件。";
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

    /// <summary>
    /// 找 node：先看显式环境变量，再扫 PATH，最后试各平台的常规安装位置。
    /// </summary>
    /// <remarks>
    /// 【为什么要多路找】项目门禁把 PATH 收窄成 <c>/usr/bin:/bin:/c/Program Files/dotnet</c>
    /// （为了不让 System32 顶掉 Git 的 find）。此时 PATH 上的 node 消失，
    /// 六条真引擎用例全部静默 Skip —— 而 Skip 在「0 失败」的报告里不显眼。
    /// 多一路安装位置探测，把「配置漏了」压到真正的「这台机器没装 node」。
    /// </remarks>
    private static string? FindNode()
    {
        var name = OperatingSystem.IsWindows() ? "node.exe" : "node";

        // 1. 显式指定优先：CI 或非常规安装（如 WorkBuddy 内置的 node 版本目录）用它。
        foreach (var variable in new[] { "LQ_NODE", "NODE_EXE" })
        {
            var configured = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            {
                return configured;
            }
        }

        // 2. PATH。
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

        // 3. 常规安装位置。Windows 的官方安装器与 nvm/Volta 都会落在其中之一。
        var roots = OperatingSystem.IsWindows()
            ? new[]
            {
                Environment.GetEnvironmentVariable("ProgramFiles"),
                Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
                Environment.GetEnvironmentVariable("LOCALAPPDATA") is { } local
                    ? Path.Combine(local, "Programs")
                    : null,
            }
            : ["/usr/local/bin", "/usr/bin", "/opt/homebrew/bin"];

        foreach (var root in roots)
        {
            if (string.IsNullOrEmpty(root))
            {
                continue;
            }

            var candidate = OperatingSystem.IsWindows()
                ? Path.Combine(root, "nodejs", name)
                : Path.Combine(root, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
