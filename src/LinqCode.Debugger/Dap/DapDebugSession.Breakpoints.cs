using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

public sealed partial class DapDebugSession
{
    public async Task<IReadOnlyList<DebugBreakpoint>> SetBreakpointsAsync(
        IReadOnlyList<BreakpointSpec> breakpoints,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(breakpoints);
        _userBreakpoints = breakpoints;

        // 同样串到临时断点链上：一次「运行到光标」的撤销可能还在飞行中，
        // 直接并发下发会让适配器里的断点集合停在两者中任意一份。
        var set = SendBreakpointsAsync(breakpoints, breakpoints.Count, cancellationToken);
        _transientRefresh = RunAfterAsync(_transientRefresh, set);
        return await set.ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<DebugBreakpoint>> SendBreakpointsAsync(
        IReadOnlyList<BreakpointSpec> breakpoints,
        int visibleCount,
        CancellationToken cancellationToken)
    {
        var client = RequireClient();
        var specs = new JsonArray();
        foreach (var breakpoint in breakpoints)
        {
            var item = new JsonObject { ["line"] = breakpoint.Line };
            if (breakpoint.Column is { } column)
            {
                item["column"] = column;
            }

            specs.Add(item);
        }

        var arguments = new JsonObject
        {
            ["source"] = new JsonObject
            {
                ["name"] = Path.GetFileName(_sourcePath),
                ["path"] = _sourcePath,
            },
            ["breakpoints"] = specs,
            ["sourceModified"] = false,
        };
        var body = await client.SendRequestAsync("setBreakpoints", arguments, cancellationToken)
            .ConfigureAwait(false);

        var result = new List<DebugBreakpoint>();
        if (DapJson.Array(body, "breakpoints") is { } array)
        {
            var index = 0;
            foreach (var item in array)
            {
                var fallbackLine = index < breakpoints.Count ? breakpoints[index].Line : 0;
                result.Add(new DebugBreakpoint(
                    DapJson.Int(item, "line") ?? fallbackLine,
                    DapJson.Int(item, "column") ?? 1,
                    DapJson.Bool(item, "verified"),
                    DapJson.String(item, "message")));
                index++;
            }
        }

        if (result.Count == 0)
        {
            result.AddRange(breakpoints.Select(breakpoint =>
                new DebugBreakpoint(breakpoint.Line, breakpoint.Column ?? 1, false, null)));
        }

        // 入口断点追加在请求末尾且属于内部实现细节：只把用户断点对应的结果返回给 UI。
        // 按位置截断而不是按行号过滤，避免适配器把入口断点绑定到相邻行后泄漏到断点列表。
        var visible = result.Take(Math.Clamp(visibleCount, 0, result.Count)).ToArray();

        lock (_gate)
        {
            _breakpoints = visible;
        }

        return visible;
    }

    /// <summary>
    /// 适配器在模块加载或绑定失败后会异步推送 breakpoint 事件。
    /// ponytail: 仅按行号合并，不追踪 DAP 的 breakpoint.id；同一行不会出现两个断点，够用。
    /// </summary>
    private void HandleBreakpointEvent(JsonNode? body)
    {
        var node = body?["breakpoint"];
        if (DapJson.Int(node, "line") is not { } line || IsTransientOnlyLine(line))
        {
            return;
        }

        var reason = DapJson.String(body, "reason");
        var verified = DapJson.Bool(node, "verified");
        IReadOnlyList<DebugBreakpoint> snapshot;
        lock (_gate)
        {
            var list = _breakpoints.ToList();
            var index = list.FindIndex(item => item.Line == line);
            if (reason == "removed")
            {
                if (index >= 0)
                {
                    list.RemoveAt(index);
                }
            }
            else
            {
                var changed = new DebugBreakpoint(
                    line,
                    DapJson.Int(node, "column") ?? 1,
                    verified,
                    DapJson.String(node, "message"));
                if (index >= 0)
                {
                    list[index] = changed;
                }
                else
                {
                    list.Add(changed);
                }
            }

            _breakpoints = list;
            snapshot = list;
        }

        BreakpointsChanged?.Invoke(this, snapshot);
    }

    /// <summary>该行只对应内部临时断点（用户没有在同一行下断点）时才忽略适配器推送的断点事件。</summary>
    private bool IsTransientOnlyLine(int line) =>
        line == _transientLine && _userBreakpoints.All(breakpoint => breakpoint.Line != line);
}
