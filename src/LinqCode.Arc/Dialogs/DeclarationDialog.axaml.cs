using Avalonia.Controls;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Localization;

namespace LinqCode.Arc.Dialogs;

/// <summary>
/// 引用程序集里的符号没有源码可跳，只能把声明骨架摆出来；
/// 源码符号由编辑器直接跳过去，不会走到这里。
/// </summary>
public partial class DeclarationDialog : Window
{
    public DeclarationDialog()
    {
        InitializeComponent();
    }

    public DeclarationDialog(DefinitionResult result)
        : this()
    {
        ArgumentNullException.ThrowIfNull(result);

        TitleText.Text = result.Title;
        OriginText.Text = result.AssemblyName is { Length: > 0 } assembly
            ? ArcLocalizationHub.Current?.Format("Declaration.Meta.Assembly", assembly)
                ?? $"来自程序集 {assembly}"
            : string.Empty;
        // 截断时给一句提示，免得用户以为骨架本来就不完整。
        var trimmed = ArcLocalizationHub.Current?["Declaration.Meta.Trimmed"] ?? "成员过多，已省略部分";
        DeclarationBox.Text = result.IsTrimmed
            ? result.Declaration + Environment.NewLine + $"// …（{trimmed}）"
            : result.Declaration;
        DocumentationText.Text = result.Documentation ?? string.Empty;
        DocumentationText.IsVisible = !string.IsNullOrWhiteSpace(result.Documentation);
    }
}
