using ICSharpCode.AvalonEdit.Search;

namespace Lp.UI.Localization;

/// <summary>AvalonEdit 查找条只内置英文提示；接到本项目的双语资源上。</summary>
public sealed class SearchPanelLocalization : ICSharpCode.AvalonEdit.Search.Localization
{
    public override string MatchCaseText => Text("Find.MatchCase", "Match case");

    public override string MatchWholeWordsText => Text("Find.WholeWord", "Match whole words");

    public override string UseRegexText => Text("Find.Regex", "Use regular expressions");

    public override string FindNextText => Text("Find.Next", "Find next");

    public override string FindPreviousText => Text("Find.Previous", "Find previous");

    public override string ErrorText => Text("Find.Error", "Invalid regular expression:");

    public override string NoMatchesFoundText => Text("Find.NoMatches", "No matches found");

    private static string Text(string key, string fallback) => LocalizationHub.Current?[key] ?? fallback;
}
