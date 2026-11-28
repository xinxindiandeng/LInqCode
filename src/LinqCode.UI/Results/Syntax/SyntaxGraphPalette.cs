using System.Windows;
using System.Windows.Media;

namespace LinqCode.UI.Results;

/// <summary>关系图配色。全部取自主题资源，切换主题时重建，避免自绘控件硬编码颜色。</summary>
public sealed record SyntaxGraphPalette(
    Brush Background,
    Brush Edge,
    Brush NodeFill,
    Brush NodeBorder,
    Brush NodeText,
    Brush TokenFill,
    Brush TokenBorder,
    Brush TokenText,
    Brush TriviaFill,
    Brush TriviaBorder,
    Brush TriviaText,
    Brush Selection,
    Brush MutedText)
{
    public static SyntaxGraphPalette Resolve(FrameworkElement element) => new(
        Get(element, "SyntaxGraphBackgroundBrush", Brushes.White),
        Get(element, "SyntaxGraphEdgeBrush", Brushes.SlateGray),
        Get(element, "SyntaxNodeFillBrush", Brushes.AliceBlue),
        Get(element, "SyntaxNodeBorderBrush", Brushes.SteelBlue),
        Get(element, "SyntaxNodeTextBrush", Brushes.MidnightBlue),
        Get(element, "SyntaxTokenFillBrush", Brushes.MistyRose),
        Get(element, "SyntaxTokenBorderBrush", Brushes.IndianRed),
        Get(element, "SyntaxTokenTextBrush", Brushes.DarkRed),
        Get(element, "SyntaxTriviaFillBrush", Brushes.WhiteSmoke),
        Get(element, "SyntaxTriviaBorderBrush", Brushes.Silver),
        Get(element, "SyntaxTriviaTextBrush", Brushes.DimGray),
        Get(element, "AccentBrush", Brushes.DodgerBlue),
        Get(element, "MutedForegroundBrush", Brushes.Gray));

    public Brush FillOf(SyntaxNodeRole role) => role switch
    {
        SyntaxNodeRole.Token => TokenFill,
        SyntaxNodeRole.Trivia => TriviaFill,
        _ => NodeFill,
    };

    public Brush BorderOf(SyntaxNodeRole role) => role switch
    {
        SyntaxNodeRole.Token => TokenBorder,
        SyntaxNodeRole.Trivia => TriviaBorder,
        _ => NodeBorder,
    };

    public Brush TextOf(SyntaxNodeRole role) => role switch
    {
        SyntaxNodeRole.Token => TokenText,
        SyntaxNodeRole.Trivia => TriviaText,
        _ => NodeText,
    };

    private static Brush Get(FrameworkElement element, string key, Brush fallback) =>
        element.TryFindResource(key) as Brush ?? fallback;
}
