using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Core.Text;
using TextSearch = LinqCode.Core.Text.TextSearch;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Editor;

public partial class CodeEditor
{
    /// <summary>查找引用（Shift+F12）：列出当前符号在本脚本里的所有使用处，双击跳过去。</summary>
    public async Task FindReferencesAsync()
    {
        var service = SemanticService;
        if (service is null)
        {
            return;
        }

        // 和转到定义一样：跳转前先把浮层收掉，否则它们会停在旧位置挡路。
        _completion.Close();
        _parameterHint.Hide();
        ClearNavigationAffordance();

        IReadOnlyList<SourceRange> ranges;
        try
        {
            ranges = await service.FindReferencesAsync(Snapshot, EditorBox.CaretOffset, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            // 语言服务失败不打断编辑：查找引用没有副作用，静默返回即可。
            return;
        }

        var document = EditorBox.Document;
        var items = new List<ReferenceListItem>(ranges.Count);
        foreach (var range in ranges)
        {
            if (range.Start < 0 || range.End > document.TextLength)
            {
                continue;
            }

            var line = document.GetLineByOffset(range.Start);
            items.Add(new ReferenceListItem(
                $"{line.LineNumber}:",
                document.GetText(line.Offset, line.Length).Trim(),
                range));
        }

        var dialog = new FindReferencesDialog(items) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true && dialog.SelectedRange is { } target)
        {
            GoToSpan(target);
        }
    }

    /// <summary>转到匹配的括号（Ctrl+]）：光标下没有括号时看光标前一个字符。</summary>
    /// <remarks>
    /// 纯文本操作，不依赖语义服务——它和折叠共用 <see cref="BracketMatcher"/> 的字符串/注释过滤。
    /// </remarks>
    public void GoToMatchingBracket()
    {
        var match = BracketMatcher.FindMatch(EditorBox.Text, EditorBox.CaretOffset);
        if (match < 0)
        {
            return;
        }

        _navigation.Push(EditorBox.CaretOffset);
        EditorBox.Select(match, 1);
        EditorBox.CaretOffset = match;
        if (EditorBox.Document.LineCount > 0)
        {
            EditorBox.ScrollToLine(EditorBox.Document.GetLineByOffset(match).LineNumber);
        }

        EditorBox.Focus();
    }

    /// <summary>转到下一个错误（F8）：从光标往后找，到底后绕回第一个；没有错误时什么都不做。</summary>
    public Task GoToNextErrorAsync() => GoToErrorAsync(forward: true);

    /// <summary>转到上一个错误（Shift+F8）：从光标往前找，到顶后绕回最后一个。</summary>
    public Task GoToPreviousErrorAsync() => GoToErrorAsync(forward: false);

    private async Task GoToErrorAsync(bool forward)
    {
        var service = SemanticService;
        if (service is null)
        {
            return;
        }

        IReadOnlyList<DiagnosticInfo> diagnostics;
        try
        {
            diagnostics = await service.GetDiagnosticsAsync(Snapshot, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            // 语义服务失败不打断编辑：诊断只是导航依据。
            return;
        }

        var errors = diagnostics
            .Where(diagnostic => diagnostic.IsError)
            .Select(diagnostic => (
                Start: OffsetOf(diagnostic.StartLine, diagnostic.StartColumn),
                End: OffsetOf(diagnostic.EndLine, diagnostic.EndColumn)))
            .Where(item => item.Start >= 0)
            .OrderBy(item => item.Start)
            .ToList();
        if (errors.Count == 0)
        {
            return;
        }

        var caret = EditorBox.CaretOffset;
        var index = forward
            ? errors.FindIndex(item => item.Start > caret)
            : errors.FindLastIndex(item => item.Start < caret);
        var target = index >= 0 ? errors[index] : (forward ? errors[0] : errors[^1]);

        var length = Math.Max(1, target.End - target.Start);
        GoToSpan(new SourceRange(target.Start, length));
    }

    /// <summary>转到成员（Ctrl+Shift+M）：列出光标所在类型的成员，双击跳过去。</summary>
    public async Task GoToMemberAsync()
    {
        var service = SemanticService;
        if (service is null)
        {
            return;
        }

        _completion.Close();
        _parameterHint.Hide();
        ClearNavigationAffordance();

        IReadOnlyList<TypeMemberInfo> members;
        try
        {
            members = await service.GetMembersAsync(Snapshot, EditorBox.CaretOffset, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            return;
        }

        if (members.Count == 0)
        {
            return;
        }

        var document = EditorBox.Document;
        var items = new List<ReferenceListItem>(members.Count);
        foreach (var member in members)
        {
            var line = document.GetLineByOffset(Math.Clamp(member.Range.Start, 0, document.TextLength));
            items.Add(new ReferenceListItem($"{line.LineNumber}:", member.Name, member.Range));
        }

        var dialog = new FindReferencesDialog(
            items,
            LocalizationHub.Current?["Menu.Navigate.GoToMember"],
            LocalizationHub.Current?.Format("Dialog.GoToMember.Count", members.Count))
        {
            Owner = Window.GetWindow(this),
        };

        if (dialog.ShowDialog() == true && dialog.SelectedRange is { } target)
        {
            GoToSpan(target);
        }
    }

    /// <summary>转到下一个成员（Ctrl+Shift+Down）：按声明位置顺序跳到光标之后的下一个成员，末尾绕回第一个。</summary>
    public Task GoToNextMemberAsync() => GoToMemberByOffsetAsync(forward: true);

    /// <summary>转到上一个成员（Ctrl+Shift+Up）：跳到光标之前的最近成员，开头绕回最后一个。</summary>
    public Task GoToPreviousMemberAsync() => GoToMemberByOffsetAsync(forward: false);

    private async Task GoToMemberByOffsetAsync(bool forward)
    {
        var service = SemanticService;
        if (service is null)
        {
            return;
        }

        _completion.Close();
        _parameterHint.Hide();
        ClearNavigationAffordance();

        IReadOnlyList<TypeMemberInfo> members;
        try
        {
            members = await service.GetMembersAsync(Snapshot, EditorBox.CaretOffset, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            return;
        }

        if (members.Count == 0)
        {
            return;
        }

        var ordered = members.OrderBy(member => member.Range.Start).ToList();
        var caret = EditorBox.CaretOffset;
        var index = forward
            ? ordered.FindIndex(member => member.Range.Start > caret)
            : ordered.FindLastIndex(member => member.Range.Start < caret);
        GoToSpan((index >= 0 ? ordered[index] : (forward ? ordered[0] : ordered[^1])).Range);
    }

}
