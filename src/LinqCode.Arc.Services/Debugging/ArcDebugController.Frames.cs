using System.Text;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Debugging;

public sealed partial class ArcDebugController
{
    public ArcDebugFrame? SelectedFrame
    {
        get => _selectedFrame;
        set
        {
            if (SetProperty(ref _selectedFrame, value))
            {
                _ = LoadFrameAsync(value);
            }
        }
    }

    private async Task LoadFrameAsync(ArcDebugFrame? frame)
    {
        var session = _session;
        var version = ++_frameVersion;
        Locals.ClearAll();
        if (session is null || frame is null)
        {
            ClearWatchValues();
            return;
        }

        IReadOnlyList<DebugScope> scopes;
        try
        {
            scopes = await session.GetScopesAsync(frame.Id, CancellationToken.None).ConfigureAwait(true);
        }
        catch (DebugSessionException ex)
        {
            AppendOutput(ex.Message);
            return;
        }

        if (version != _frameVersion)
        {
            return;
        }

        _post(() =>
        {
            if (version != _frameVersion)
            {
                return;
            }

            var nodes = new List<ArcDebugVariableNode>(scopes.Count);
            ArcDebugVariableNode? primary = null;
            // 只对栈顶帧做「值变化」对比：切换帧看到的是另一套变量，不应被误标。
            var tracker = Frames.Count == 0 || ReferenceEquals(frame, Frames[0]) ? _valueTracker : null;
            foreach (var scope in scopes)
            {
                var node = ArcDebugVariableNode.CreateScope(scope, LoadVariablesAsync, tracker);
                nodes.Add(node);
                primary ??= node;
            }

            Locals.ReplaceAll(nodes);
            if (primary is not null)
            {
                primary.IsExpanded = true;
            }
        });

        // 局部变量就位后再算监视：同一次停点，两处用同一个 frameId。
        await RefreshWatchesAsync().ConfigureAwait(true);
    }

    private Task<IReadOnlyList<DebugVariable>> LoadVariablesAsync(int reference)
    {
        var session = _session;
        return session is null
            ? Task.FromResult<IReadOnlyList<DebugVariable>>(Array.Empty<DebugVariable>())
            : session.GetVariablesAsync(reference, CancellationToken.None);
    }

    private async Task RefreshFramesAsync()
    {
        var session = _session;
        if (session is null)
        {
            return;
        }

        IReadOnlyList<DebugStackFrame> frames;
        try
        {
            frames = await session.GetStackFramesAsync(session.CurrentThreadId, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (DebugSessionException ex)
        {
            AppendOutput(ex.Message);
            return;
        }

        _post(() =>
        {
            var items = new List<ArcDebugFrame>(frames.Count);
            for (var index = 0; index < frames.Count; index++)
            {
                items.Add(new ArcDebugFrame(frames[index], index));
            }

            Frames.ReplaceAll(items);
            SelectedFrame = Frames.Count > 0 ? Frames[0] : null;
        });
    }
}
