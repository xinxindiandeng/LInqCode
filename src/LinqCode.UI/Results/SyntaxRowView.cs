using System.ComponentModel;
using System.Windows;
using LinqCode.Abstractions.Inspection;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Results;

/// <summary>Syntax 表格的行包装：附加缩进、展开状态与配色判定所需的派生属性。</summary>
public sealed class SyntaxRowView : INotifyPropertyChanged
{
    private bool _isExpanded;

    public SyntaxRowView(SyntaxRow row, bool isExpanded)
    {
        Row = row;
        _isExpanded = isExpanded;
    }

    public SyntaxRow Row { get; }

    /// <summary>节点显示 Roslyn 类型名（CompilationUnitSyntax），标记显示 Kind 名（IdentifierToken）。</summary>
    public string Kind => Row.DisplayKind;

    /// <summary>Roslyn 的 SyntaxKind 名称，与类型名区分开后便于对照 API。</summary>
    public string SyntaxKindName => Row.Kind;

    public string PropertyName => Row.PropertyName;

    public string SpanText => FormattableString.Invariant($"{Row.Start}..{Row.End}");

    public string DisplayText => Row.Text;

    public string ToolTipText => string.Join(
        Environment.NewLine,
        $"{Label("Results.Syntax.Kind", "Kind")}: {Row.Kind}",
        $"{Label("Results.Syntax.PropertyName", "Property Name")}: {PropertyName}",
        $"{Label("Results.Syntax.Span", "Span")}: {SpanText}",
        $"{Label("Results.Syntax.Text", "Text")}: {Row.Text}");

    /// <summary>首个层级不缩进，其余按深度缩进，与树形视图的引导感一致。</summary>
    public Thickness Indent => new(Row.Depth * 14, 0, 0, 0);

    public Visibility ExpanderVisibility => Row.HasChildren ? Visibility.Visible : Visibility.Hidden;

    public bool IsToken => Row.IsToken;

    public bool IsTrivia => Row.IsTrivia;

    public bool IsMissing => Row.IsMissing;

    public bool IsStringLiteral =>
        Row.Text.Length > 0 && (Row.Text[0] is '"' or '\'');

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
            {
                return;
            }

            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private static string Label(string key, string fallback) =>
        LocalizationHub.Current?[key] ?? fallback;
}

/// <summary>右侧属性面板的一行键值。</summary>
public sealed record SyntaxProperty(string Name, string Value);
