using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Ai;

/// <summary>AI 面板里的一条消息；助手流式回复时原地追加文本。</summary>
public sealed class ArcAiMessage : ObservableObject
{
    private string _text;

    public ArcAiMessage(string role, string text, bool isStreaming = false)
    {
        Role = role;
        _text = text;
        IsStreaming = isStreaming;
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public string Role { get; }

    public bool IsUser => Role == "user";

    public bool IsAssistant => Role == "assistant";

    public bool IsTool => Role == "tool";

    public string Header => IsUser ? Loc("Ai.Sender.User", "你") : IsTool ? Loc("Ai.Sender.Tool", "工具") : Loc("Ai.Sender.Assistant", "助手");

    public string Text
    {
        get => _text;
        set
        {
            if (SetProperty(ref _text, value))
            {
                RaisePropertyChanged(nameof(HasText));
            }
        }
    }

    public bool HasText => !string.IsNullOrEmpty(_text);

    public bool IsStreaming { get; set; }
}
