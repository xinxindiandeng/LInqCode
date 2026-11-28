using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Text;

namespace LinqCode.Arc.Editor;

public sealed partial class SemanticEditor
{
    /// <summary>查找引用（Shift+F12）：列出当前符号在本脚本里的所有使用处，双击跳过去。</summary>
    public async Task FindReferencesAsync()
    {
        if (_document is not { SemanticService: { } service } document || document.IsSqlQuery)
        {
            return;
        }

        _completion?.Hide();
        CloseSignature();
        CloseQuickInfo();

        IReadOnlyList<SourceRange> ranges;
        try
        {
            ranges = await service
                .FindReferencesAsync(document.CreateSnapshot(), _editor.CaretOffset, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            // 语言服务失败不打断编辑：查找引用没有副作用，静默返回即可。
            return;
        }

        var text = _editor.Document;
        var items = new List<ReferenceListItem>(ranges.Count);
        foreach (var range in ranges)
        {
            if (range.Start < 0 || range.End > text.TextLength)
            {
                continue;
            }

            var line = text.GetLineByOffset(range.Start);
            items.Add(new ReferenceListItem(
                $"{line.LineNumber}:",
                text.GetText(line.Offset, line.Length).Trim(),
                range));
        }

        var dialog = new FindReferencesDialog(items);
        if (TopLevel.GetTopLevel(_editor) is not Window owner)
        {
            dialog.Show();
            return;
        }

        await dialog.ShowDialog(owner).ConfigureAwait(true);
        if (dialog.SelectedRange is { } target)
        {
            GoToSpan(target);
        }
    }

    /// <summary>转到成员（Ctrl+Shift+M）：列出光标所在类型的成员，双击跳过去。</summary>
    public async Task GoToMemberAsync()
    {
        if (_document is not { SemanticService: { } service } document || document.IsSqlQuery)
        {
            return;
        }

        _completion?.Hide();
        CloseSignature();
        CloseQuickInfo();

        IReadOnlyList<TypeMemberInfo> members;
        try
        {
            members = await service
                .GetMembersAsync(document.CreateSnapshot(), _editor.CaretOffset, CancellationToken.None)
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

        var text = _editor.Document;
        var items = new List<ReferenceListItem>(members.Count);
        foreach (var member in members)
        {
            var line = text.GetLineByOffset(Math.Clamp(member.Range.Start, 0, text.TextLength));
            items.Add(new ReferenceListItem($"{line.LineNumber}:", member.Name, member.Range));
        }

        var dialog = new FindReferencesDialog(
            items,
            Loc("Menu.Navigate.GoToMember"),
            ArcLocalizationHub.Current?.Format("Dialog.GoToMember.Count", members.Count));

        if (TopLevel.GetTopLevel(_editor) is not Window owner)
        {
            dialog.Show();
            return;
        }

        await dialog.ShowDialog(owner).ConfigureAwait(true);
        if (dialog.SelectedRange is { } target)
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
        if (_document is not { SemanticService: { } service } document || document.IsSqlQuery)
        {
            return;
        }

        _completion?.Hide();
        CloseSignature();
        CloseQuickInfo();

        IReadOnlyList<TypeMemberInfo> members;
        try
        {
            members = await service
                .GetMembersAsync(document.CreateSnapshot(), _editor.CaretOffset, CancellationToken.None)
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
        var caret = _editor.CaretOffset;
        var index = forward
            ? ordered.FindIndex(member => member.Range.Start > caret)
            : ordered.FindLastIndex(member => member.Range.Start < caret);
        GoToSpan((index >= 0 ? ordered[index] : (forward ? ordered[0] : ordered[^1])).Range);
    }
}
