using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LinqCode.Arc.Assets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Diagnostics;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Core.Tools;

// TKCode.Arc 里也有 Button（它的设计系统按钮），与 Avalonia.Controls.Button 同名；
// 这里只需要主题接口，用别名引进来，避免每个类型前都写全名。
using ArcAppearance = TKCode.Arc.ArcAppearance;
using ArcTheme = TKCode.Arc.ArcTheme;

namespace LinqCode.Arc.Shell;

public partial class MainWindow
{
    private void OnNavigateBackClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.NavigateBack();

    private void OnNavigateForwardClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.NavigateForward();

    private void OnToggleBookmarkClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.ToggleBookmark();

    private void OnNextBookmarkClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.GoToNextBookmark();

    private void OnPreviousBookmarkClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.GoToPreviousBookmark();

    private void OnClearBookmarksClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.ClearBookmarks();

    private void OnAddNextOccurrenceClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.AddNextOccurrence();

    private void OnAddAllOccurrencesClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.AddAllOccurrences();

    private void OnMoveLastCursorClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.MoveLastCursorToNext();

    private void OnRemoveLastCursorClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.RemoveLastCursor();

    private void OnToggleFoldClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.ToggleFold();

    private void OnFoldTopLevelClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.FoldTopLevel();

    private void OnToggleAllFoldsClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.ToggleAllFolds();

    private void OnFoldToDefinitionsClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.FoldToDefinitions();

    /// <summary>「设置书签 1–9」用一个处理器：Tag 就是编号，省掉 9 个一字不差的回调。</summary>
    private void OnSetBookmarkClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string text } && int.TryParse(text, out var slot))
        {
            ActiveDocumentPane()?.SetBookmark(slot);
        }
    }

    private void OnGoToBookmarkClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string text } && int.TryParse(text, out var slot))
        {
            ActiveDocumentPane()?.GoToBookmark(slot);
        }
    }

    private void OnFindClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.OpenFind();

    private void OnReplaceClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.OpenReplace();

    private void OnFindNextClick(object? sender, RoutedEventArgs e) =>
        ActiveDocumentPane()?.FindNext(forward: true);

    private void OnFindPreviousClick(object? sender, RoutedEventArgs e) =>
        ActiveDocumentPane()?.FindNext(forward: false);

    private async void OnGoToLineClick(object? sender, RoutedEventArgs e) =>
        await GoToLineAsync().ConfigureAwait(true);

    private void OnFormatDocumentClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.FormatDocumentAsync() ?? Task.CompletedTask);

    private void OnShowCodeFixClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.ShowCodeFixesAsync() ?? Task.CompletedTask);

    private void OnInsertSnippetClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.InsertSnippetAsync() ?? Task.CompletedTask);

    private void OnSurroundWithClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.SurroundWithSnippetAsync() ?? Task.CompletedTask);

    private void OnManageSnippetsClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.ManageSnippetsAsync() ?? Task.CompletedTask);

    private void OnGoToDefinitionClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.GoToDefinitionAsync() ?? Task.CompletedTask);

    private void OnFindReferencesClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.FindReferencesAsync() ?? Task.CompletedTask);

    private void OnGoToMemberClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.GoToMemberAsync() ?? Task.CompletedTask);

    private void OnGoToMatchingBracketClick(object? sender, RoutedEventArgs e) =>
        ActiveDocumentPane()?.GoToMatchingBracket();

    private void OnGoToNextErrorClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.GoToNextErrorAsync() ?? Task.CompletedTask);

    private void OnGoToPreviousErrorClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.GoToPreviousErrorAsync() ?? Task.CompletedTask);

    private void OnGoToNextMemberClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.GoToNextMemberAsync() ?? Task.CompletedTask);

}
