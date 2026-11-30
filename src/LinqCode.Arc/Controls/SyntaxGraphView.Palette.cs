using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Output;

namespace LinqCode.Arc.Controls;

/// <summary>
/// 关系图配色：节点=蓝、标记=红、琐碎=灰（与表格里「种类」的观感对应）。
/// 全部从主题资源取，取不到才用兜底色 —— 硬编码会让深色主题下出现白底黑字。
/// </summary>
internal sealed record SyntaxGraphPalette(
    IBrush Background,
    IBrush Edge,
    IBrush NodeFill,
    IBrush NodeBorder,
    IBrush NodeText,
    IBrush TokenFill,
    IBrush TokenBorder,
    IBrush TokenText,
    IBrush TriviaFill,
    IBrush TriviaBorder,
    IBrush TriviaText,
    IBrush Selection,
    IBrush MutedText)
{
    public static SyntaxGraphPalette Resolve(Control owner) => new(
        Get(owner, "SyntaxGraphBackgroundBrush", "#FFFFFFFF"),
        Get(owner, "SyntaxGraphEdgeBrush", "#FFB9C9D8"),
        Get(owner, "SyntaxNodeFillBrush", "#FFEAF3FC"),
        Get(owner, "SyntaxNodeBorderBrush", "#FFA9CDEB"),
        Get(owner, "SyntaxNodeTextBrush", "#FF14406B"),
        Get(owner, "SyntaxTokenFillBrush", "#FFFDECEC"),
        Get(owner, "SyntaxTokenBorderBrush", "#FFEBB8B8"),
        Get(owner, "SyntaxTokenTextBrush", "#FFA31515"),
        Get(owner, "SyntaxTriviaFillBrush", "#FFF4F4F4"),
        Get(owner, "SyntaxTriviaBorderBrush", "#FFDCDCDC"),
        Get(owner, "SyntaxTriviaTextBrush", "#FF6E6E6E"),
        Get(owner, "DisassemblySelectionBrush", "#FF2B8CE0"),
        Get(owner, "MutedTextBrush", "#FF808080"));

    public IBrush FillOf(SyntaxNodeRole role) => role switch
    {
        SyntaxNodeRole.Token => TokenFill,
        SyntaxNodeRole.Trivia => TriviaFill,
        _ => NodeFill,
    };

    public IBrush BorderOf(SyntaxNodeRole role) => role switch
    {
        SyntaxNodeRole.Token => TokenBorder,
        SyntaxNodeRole.Trivia => TriviaBorder,
        _ => NodeBorder,
    };

    public IBrush TextOf(SyntaxNodeRole role) => role switch
    {
        SyntaxNodeRole.Token => TokenText,
        SyntaxNodeRole.Trivia => TriviaText,
        _ => NodeText,
    };

    /// <remarks>
    /// 取色必须带上 <see cref="StyledElement.ActualThemeVariant"/>：这套刷子放在
    /// <c>Styles.Resources</c> 的 <c>ThemeDictionaries</c> 里，不带变体查出来的永远是最先命中的那一份，
    /// 深色主题下就会画出一整块白底（自绘控件最典型的「一半在旧主题里」）。
    /// </remarks>
    private static IBrush Get(Control owner, string key, string fallback) =>
        owner.TryFindResource(key, owner.ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : new SolidColorBrush(Color.Parse(fallback));
}
