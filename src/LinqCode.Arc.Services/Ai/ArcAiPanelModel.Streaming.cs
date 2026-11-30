using LinqCode.Abstractions.Ai;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Ai;

// 流式回复：SendAsync 组装请求并流式接收，ApplyEvent 把助手事件落到模型，Cancel 终止。
public sealed partial class ArcAiPanelModel : ObservableObject, IDisposable
{
    public async Task SendAsync()
    {
        var text = Input.Trim();
        if (text.Length == 0 || IsBusy)
        {
            return;
        }

        if (!IsConfigured)
        {
            AddMessage("tool", Loc("Ai.ConfigureHint", "尚未配置 AI：点右上角「设置」填写端点、模型与会话密钥（密钥只保存在内存）。"));
            StatusText = Loc("Ai.NeedConfigure", "需要先配置 AI。");
            return;
        }

        Input = string.Empty;
        AddMessage("user", text);
        var reply = AddMessage("assistant", string.Empty, streaming: true);
        IsBusy = true;
        StatusText = Loc("Ai.Replying", "AI 正在回复…");
        _cancellation = new CancellationTokenSource();
        try
        {
            var request = new AiChatRequest(
                text,
                History: _history.ToArray(),
                IncludeSelection: false,
                IncludeLastRun: true);
            await foreach (var item in _assistant.SendAsync(request, _cancellation.Token)
                               .ConfigureAwait(true))
            {
                ApplyEvent(item, reply);
            }

            if (string.IsNullOrWhiteSpace(reply.Text))
            {
                reply.Text = Loc("Ai.NoReplyText", "（AI 没有返回文本）");
            }

            StatusText = Loc("Ai.Done", "回复完成。");
        }
        catch (OperationCanceledException)
        {
            if (string.IsNullOrWhiteSpace(reply.Text))
            {
                reply.Text = Loc("Ai.Cancelled", "已取消。");
            }

            StatusText = Loc("Ai.Cancelled", "已取消。");
        }
        catch (Exception exception)
        {
            reply.Text = ArcLocalizationHub.Current?.Format("Ai.RequestFailed", exception.Message)
                ?? $"请求失败：{exception.Message}";
            StatusText = Loc("Ai.Failed", "请求失败。");
        }
        finally
        {
            reply.IsStreaming = false;
            RaisePropertyChanged(nameof(Messages));
            _cancellation?.Dispose();
            _cancellation = null;
            _history.Add(new AiChatMessage("user", text));
            if (!string.IsNullOrWhiteSpace(reply.Text))
            {
                _history.Add(new AiChatMessage("assistant", reply.Text));
            }

            TrimHistory();
            IsBusy = false;
            RaisePropertyChanged(nameof(HasMessages));
            ClearCommand.RaiseCanExecuteChanged();
        }
    }

    public void Cancel()
    {
        _cancellation?.Cancel();
        StatusText = Loc("Ai.Cancelling", "正在取消…");
    }

    private void ApplyEvent(AiChatEvent item, ArcAiMessage reply)
    {
        switch (item)
        {
            case AiTextDelta delta:
                reply.Text += delta.Text;
                break;
            case AiReasoningDelta:
                break;
            case AiToolCallEvent call:
                AddMessage("tool", ArcLocalizationHub.Current?.Format("Ai.CallingTool", call.ToolName) ?? $"调用 {call.ToolName} …");
                StatusText = ArcLocalizationHub.Current?.Format("Ai.CallingToolStatus", call.ToolName)
                    ?? $"AI 正在调用 {call.ToolName}…";
                break;
            case AiToolResultEvent result:
                AddMessage(
                    "tool",
                    ArcLocalizationHub.Current?.Format(
                        "Ai.ToolResult",
                        result.ToolName,
                        result.Success ? Loc("Ai.ToolDone", "完成") : Loc("Ai.ToolFailed", "失败"),
                        result.Summary)
                    ?? $"{result.ToolName}：{(result.Success ? "完成" : "失败")} {result.Summary}");
                break;
            case AiCompleted:
                StatusText = Loc("Ai.Done", "回复完成。");
                break;
            case AiFailed failed:
                AddMessage("tool", ArcLocalizationHub.Current?.Format("Ai.ErrorDetail", failed.ErrorCode, failed.Message)
                    ?? $"AI 失败（{failed.ErrorCode}）：{failed.Message}");
                StatusText = Loc("Ai.ReturnedError", "AI 返回错误。");
                break;
        }
    }
}
