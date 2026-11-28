using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Input;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Commands;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Editor;
using LinqCode.UI.Shell;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class MainViewModelNavigationTests
{
    [Fact]
    public void SamplesTreeListsLinqAndSingleFileCSharp()
    {
        var samples = Path.Combine(Path.GetTempPath(), "lp-samples-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(samples, "plugins"));
        File.WriteAllText(Path.Combine(samples, "01-hello.linq"), string.Empty);
        File.WriteAllText(Path.Combine(samples, "02-app.cs"), string.Empty);
        File.WriteAllText(Path.Combine(samples, "plugins", "InsertTemplatePlugin.cs"), string.Empty);

        using var vm = CreateViewModel(samples);
        vm.ShowSamplesCommand.Execute(null);

        // 单文件 .cs 示例要出现在示例树里，但 plugins 目录下的插件源码不能混进来。
        var names = vm.SamplesRoot!.Children.Select(child => child.Name).ToArray();
        Assert.Contains("01-hello", names);
        Assert.Contains("02-app", names);
        Assert.DoesNotContain("InsertTemplatePlugin", names);
    }
    [Fact]
    public void SamplesTreeKeepsCategoryFolders()
    {
        var samples = Path.Combine(Path.GetTempPath(), "lp-samples-" + Guid.NewGuid().ToString("N"));
        var category = Path.Combine(samples, "C# 新特性", "C# 8");
        Directory.CreateDirectory(category);
        File.WriteAllText(Path.Combine(category, "tuple patterns.linq"), string.Empty);
        File.WriteAllText(Path.Combine(samples, "00-hello.linq"), string.Empty);

        using var vm = CreateViewModel(samples);
        vm.ShowSamplesCommand.Execute(null);

        var folder = Assert.Single(vm.SamplesRoot!.Children, node => node.IsFolder);
        Assert.Equal("C# 新特性", folder.Name);
        Assert.Contains(folder.Children, node => node.Name == "C# 8" && node.IsFolder);
        Assert.Contains(vm.SamplesRoot.Children, node => node.Name == "00-hello" && !node.IsFolder);
    }

    [Fact]
    public void BackAndForwardFollowSelectionHistory()
    {
        using var vm = CreateViewModel();
        var first = vm.SelectedTab;
        vm.NewQuery();
        var second = vm.SelectedTab;
        Assert.NotSame(first, second);

        Assert.True(vm.NavigateBackCommand.CanExecute(null));
        vm.NavigateBackCommand.Execute(null);
        Assert.Same(first, vm.SelectedTab);

        Assert.True(vm.NavigateForwardCommand.CanExecute(null));
        vm.NavigateForwardCommand.Execute(null);
        Assert.Same(second, vm.SelectedTab);
    }

    [Fact]
    public void NewSelectionAfterBackTruncatesForwardHistory()
    {
        using var vm = CreateViewModel();
        var first = vm.SelectedTab;
        vm.NewQuery();
        var second = vm.SelectedTab;

        vm.NavigateBackCommand.Execute(null);
        vm.NewQuery();
        var third = vm.SelectedTab;

        Assert.Same(third, vm.SelectedTab);
        Assert.False(vm.NavigateForwardCommand.CanExecute(null));
        Assert.True(vm.NavigateBackCommand.CanExecute(null));
        vm.NavigateBackCommand.Execute(null);
        Assert.Same(first, vm.SelectedTab);
        Assert.True(vm.NavigateForwardCommand.CanExecute(null));
        vm.NavigateForwardCommand.Execute(null);
        Assert.Same(third, vm.SelectedTab);
        Assert.NotSame(second, vm.SelectedTab);
    }

    [Fact]
    public void ClosingCurrentTabRemovesItFromHistory()
    {
        using var vm = CreateViewModel();
        var first = vm.SelectedTab;
        vm.NewQuery();
        var second = vm.SelectedTab;

        vm.CloseTabCommand.Execute(second);

        Assert.Single(vm.Tabs);
        Assert.Same(first, vm.SelectedTab);
        Assert.False(vm.NavigateBackCommand.CanExecute(null));
        Assert.False(vm.NavigateForwardCommand.CanExecute(null));
    }

    [Fact]
    public void CloseTabShortcutWithoutParameterClosesSelectedTab()
    {
        using var vm = CreateViewModel();
        var first = vm.SelectedTab;
        vm.NewQuery();
        var second = vm.SelectedTab;

        // Ctrl+W 的 KeyBinding 不带参数，必须落到当前标签而不是空操作。
        vm.CloseTabCommand.Execute(null);

        Assert.Single(vm.Tabs);
        Assert.Same(first, vm.SelectedTab);
        Assert.NotSame(second, vm.SelectedTab);
    }

    [Fact]
    public void MenuShortcutsAreBoundGloballyAndStayUnique()
    {
        using var vm = CreateViewModel();
        var shortcuts = new List<(Key Key, ModifierKeys Modifiers)>();
        foreach (var descriptor in vm.Commands.GetGlobalShortcuts())
        {
            if (descriptor.Shortcut is { } shortcut)
            {
                shortcuts.Add((shortcut.Key, shortcut.Modifiers));
            }
        }

        // 菜单里展示的手势必须真的绑上，否则按下去毫无反应。
        Assert.Contains((Key.N, ModifierKeys.Control | ModifierKeys.Shift), shortcuts);
        Assert.Contains((Key.F5, ModifierKeys.Control), shortcuts);
        Assert.Contains((Key.OemPlus, ModifierKeys.Control), shortcuts);
        Assert.Contains((Key.OemMinus, ModifierKeys.Control), shortcuts);
        Assert.Equal(shortcuts.Count, shortcuts.Distinct().Count());
    }

    [Fact]
    public void MainWindowLeavesMenuToMenuBar()
    {
        var mainWindow = ShellXaml("MainWindow.xaml");

        // 菜单块已整体抽到 MenuBar，窗口里再出现菜单项说明整理被回退了。
        Assert.Contains("<shell:MenuBar", mainWindow);
        Assert.DoesNotContain("<MenuItem", mainWindow);
    }

    [Fact]
    public void MenuXamlBindsOnlyExistingCommands()
    {
        var bindings = Regex.Matches(ShellXaml("MenuBar.xaml") + ShellXaml("MainWindow.xaml"), @"\{Binding\s+([A-Za-z0-9_.]+)\}")
            .Select(match => match.Groups[1].Value)
            // 裸 {Binding Command} 是插件命令项绑定自身的 Command 属性，不属于视图模型。
            .Where(path => path.EndsWith("Command", StringComparison.Ordinal) && path != "Command")
            .Distinct()
            .ToArray();

        Assert.NotEmpty(bindings);
        foreach (var path in bindings)
        {
            var type = typeof(MainViewModel);
            foreach (var segment in path.Split('.'))
            {
                var property = type.GetProperty(segment)
                    ?? throw new Xunit.Sdk.XunitException($"菜单绑定引用了不存在的属性：{path}");
                type = property.PropertyType;
            }

            Assert.True(typeof(ICommand).IsAssignableFrom(type), $"{path} 不是命令属性");
        }
    }

    [Fact]
    public void MenuEditorActionTagsAreDispatchable()
    {
        var field = typeof(MenuBar).GetField("SyncEditorActions", BindingFlags.NonPublic | BindingFlags.Static);
        var table = Assert.IsType<Dictionary<string, Action<CodeEditor>>>(field?.GetValue(null));
        // 需要 await 的动作走 InvokeEditorActionAsync 的 switch 分支，不放在同步动作表里。
        var asyncActions = new[] { "Format", "ShowCodeFix", "GoToDefinition", "FindReferences", "ExecuteSelection", "GoToMember", "GoToNextMember", "GoToPreviousMember", "GoToNextError", "GoToPreviousError", "CopyMarkdown", "PasteEscaped", "CopyFilePath", "BenchmarkSelected" };
        // 只看走 OnEditorActionClicked 的那些项：Tag 已经是多处共用的分派约定
        // （视图菜单的「滚动结果」也是 Tag 分派，但落到 ResultScrollAction，与编辑器动作表无关）。
        // 按整个 <MenuItem …> 标签取，避免 Tag 与 Click 的先后顺序影响匹配。
        var tags = Regex.Matches(ShellXaml("MenuBar.xaml"), "<MenuItem\\b[^>]*>", RegexOptions.Singleline)
            .Select(match => match.Value)
            .Where(element => element.Contains("OnEditorActionClicked", StringComparison.Ordinal))
            .Select(element => Regex.Match(element, "Tag=\"(\\w+)\""))
            .Where(match => match.Success)
            .Select(match => match.Groups[1].Value)
            .Distinct()
            .ToArray();

        Assert.NotEmpty(tags);
        foreach (var tag in tags)
        {
            Assert.True(table.ContainsKey(tag) || asyncActions.Contains(tag), $"菜单动作 {tag} 没有分派目标");
        }
    }

    [Theory]
    [InlineData(CommandIds.NewQuerySameProperties, "Ctrl+Shift+N")]
    [InlineData(CommandIds.RunWithoutDebugging, "Ctrl+F5")]
    [InlineData(CommandIds.CloseTab, "Ctrl+W")]
    [InlineData(CommandIds.IncreaseFontSize, "Ctrl+OemPlus")]
    [InlineData(CommandIds.DecreaseFontSize, "Ctrl+OemMinus")]
    [InlineData(CommandIds.ShowCommandPalette, "Ctrl+Shift+P")]
    [InlineData(CommandIds.DebugStop, "Shift+F5")]
    [InlineData(CommandIds.NavigateBack, "Alt+Left")]
    public void MenuGestureTextMatchesBoundShortcut(string id, string expected)
    {
        using var vm = CreateViewModel();
        var localizer = Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans"));
        var item = CommandPaletteItem.Create(vm.Commands, localizer).Single(entry => entry.Id == id);

        Assert.Equal(expected, item.Shortcut);
        Assert.Contains($"InputGestureText=\"{expected}\"", ShellXaml("MenuBar.xaml"));
    }

    [Fact]
    public void RegisteredCommandsExposeLocalizedLabels()
    {
        using var vm = CreateViewModel();
        var localizer = Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans"));

        foreach (var descriptor in vm.Commands.GetVisible())
        {
            var label = localizer[descriptor.LabelKey];
            Assert.False(string.IsNullOrWhiteSpace(label), $"{descriptor.Id} 缺少标题资源 {descriptor.LabelKey}");
            Assert.NotEqual(descriptor.LabelKey, label);
        }
    }

    /// <summary>测试运行在 artifacts 下，向上找到含 LinqCode.sln 的仓库根再读源文件。</summary>
    private static string ShellXaml(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LinqCode.sln")))
        {
            directory = directory.Parent;
        }

        var root = directory?.FullName ?? throw new InvalidOperationException("未找到仓库根目录");
        return File.ReadAllText(Path.Combine(root, "src", "LinqCode.UI", "Shell", fileName));
    }

    private static MainViewModel CreateViewModel(string? samplesDirectory = null)
    {
        var samples = samplesDirectory ?? Path.Combine(Path.GetTempPath(), "lp-nav-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(samples);
        return new MainViewModel(new ShellServices
        {
            Core = new ShellCoreServices
            {
                Compiler = new ThrowingCompiler(),
                SessionFactory = new ThrowingSessionFactory(),
                FileService = new EmptyFileService(),
                Dialogs = new NullDialogService(),
                Localizer = Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans")),
                Reporter = new NullReporter(),
                ExecutionOptions = new ExecutionOptions(),
                SamplesDirectory = samples,
            },
        });
    }

    private sealed class ThrowingCompiler : IQueryCompiler
    {
        public Task<CompileResult> CompileAsync(QueryDocument document, CompileOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class ThrowingSessionFactory : IQuerySessionFactory
    {
        public IQuerySession Create(ExecutionOptions options) => throw new NotSupportedException();
    }

    private sealed class EmptyFileService : IQueryFileService
    {
        public QueryFileContent Open(string path) => throw new NotSupportedException();

        public void Save(string path, QueryDocument document) => throw new NotSupportedException();

        public IReadOnlyList<string> LoadRecentFiles() => [];

        public void AddRecentFile(string path)
        {
        }
    }

    private sealed class NullDialogService : IFileDialogService
    {
        public string? PickOpenFile(string title, string filter) => null;

        public string? PickSaveFile(string title, string filter, string? suggestedFileName) => null;
    }

    private sealed class NullReporter : IErrorReporter
    {
        public string? LastReportId => null;

        public string Report(Exception exception, string source) => "test";

        public void Flush()
        {
        }
    }
}
