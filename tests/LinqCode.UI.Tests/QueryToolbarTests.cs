using System.Globalization;
using System.IO;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Shell;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class QueryToolbarTests
{
    [Fact]
    public void BreakpointBatchCommandsMoveRowsBetweenEnabledAndDisabled()
    {
        var tab = new QueryTabViewModel(
            QueryDocument.Parse("<Query Kind=\"Statements\" />\n\n1 + 1"),
            filePath: null,
            Local);
        tab.Breakpoints.Add(2);
        tab.Breakpoints.Add(5);

        tab.DisableAllBreakpoints();
        Assert.Empty(tab.Breakpoints);
        Assert.Equal(new[] { 2, 5 }, tab.DisabledBreakpoints);

        // 禁用后新加的断点仍是启用的；恢复时旧行号按升序插回去。
        tab.Breakpoints.Add(9);
        tab.EnableAllBreakpoints();
        Assert.Equal(new[] { 2, 5, 9 }, tab.Breakpoints);
        Assert.Empty(tab.DisabledBreakpoints);

        tab.DisableAllBreakpoints();
        tab.ClearAllBreakpoints();
        Assert.Empty(tab.Breakpoints);
        Assert.Empty(tab.DisabledBreakpoints);
    }

    [Fact]
    public async Task SwitchingLanguageRecomputesExpressionTree()
    {
        var tab = new QueryTabViewModel(
            QueryDocument.Parse("<Query Kind=\"Statements\" />\n\n1 + 1"),
            filePath: null,
            Local,
            inspectionService: new FakeInspection());

        await tab.EnsureSyntaxAsync();
        Assert.Empty(tab.ExpressionTreeText);

        tab.Language = "C# Expression";
        await tab.EnsureSyntaxAsync();

        Assert.Equal("EXPR:1 + 1", tab.ExpressionTreeText);
        Assert.Equal("SYNTAX:1 + 1", tab.SyntaxText);
        Assert.True(tab.IsDirty);
    }

    [Fact]
    public void RuntimeSelectionUsesDetectedRuntimes()
    {
        var tab = new QueryTabViewModel(
            new QueryDocument(new QueryHeader(), "1 + 1", hadHeader: false),
            filePath: null,
            Local);

        Assert.Equal("Auto", tab.Runtime.Label);
        Assert.Null(tab.Runtime.Version);

        var net10 = Assert.Single(
            QueryTabViewModel.RuntimeOptions,
            option => option.Version == "10.0");
        tab.Runtime = net10;
        Assert.Equal("10.0", tab.Document.Header.RuntimeVersion);

        tab.Runtime = QueryTabViewModel.RuntimeOptions[0];
        Assert.Null(tab.Document.Header.RuntimeVersion);
    }

    [Fact]
    public void MyExtensionsToggleWritesDisableFlagIntoHeader()
    {
        var tab = new QueryTabViewModel(
            QueryDocument.Parse("<Query Kind=\"Statements\" />\n\n1 + 1"),
            filePath: null,
            Local);

        Assert.True(tab.MyExtensionsEnabled);

        tab.MyExtensionsEnabled = false;

        Assert.True(tab.Document.Header.DisableMyExtensions);
        Assert.False(tab.MyExtensionsEnabled);
        Assert.True(tab.IsDirty);
    }

    [Fact]
    public void NuGetReferencesCanBeInstalledAndRemoved()
    {
        var tab = new QueryTabViewModel(
            new QueryDocument(new QueryHeader(), "1 + 1", hadHeader: false),
            filePath: null,
            Local);

        tab.AddNuGetReference("Newtonsoft.Json", "13.0.3");
        tab.AddNuGetReference("Newtonsoft.Json", "13.0.4");

        var reference = Assert.Single(tab.Document.Header.NuGetReferences);
        Assert.Equal("13.0.4", reference.Version);
        Assert.Contains("Newtonsoft.Json,13.0.4", tab.Document.ToFileText(), StringComparison.Ordinal);

        Assert.True(tab.RemoveNuGetReference("newtonsoft.json"));
        Assert.Empty(tab.Document.Header.NuGetReferences);
    }

    /// <summary>执行期间捕获的 SQL 进 SQL 页签，清空结果时一并清掉。</summary>
    [Fact]
    public void ExecutedSqlFeedsSqlPanel()
    {
        var tab = new QueryTabViewModel(
            new QueryDocument(new QueryHeader(), "1 + 1", hadHeader: false),
            filePath: null,
            Local);

        tab.SetExecutedSql("select 1");
        Assert.Equal("select 1", tab.SqlText);

        tab.ClearResults();
        Assert.Null(tab.SqlText);
    }

    [Fact]
    public void ConnectionHeaderRoundTripsWithoutSecrets()
    {
        var tab = new QueryTabViewModel(
            new QueryDocument(new QueryHeader(), "1 + 1", hadHeader: false),
            filePath: null,
            Local);

        tab.SetHeaderConnection("11111111-1111-1111-1111-111111111111", "demo-db");

        var connection = Assert.IsType<ConnectionHeader>(tab.Document.Header.Connection);
        Assert.Equal("demo-db", connection.DisplayName);
        Assert.True(tab.IsDirty);

        var text = tab.Document.ToFileText();
        Assert.Contains("<Connection>", text, StringComparison.Ordinal);
        Assert.Contains("demo-db", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Password", text, StringComparison.OrdinalIgnoreCase);

        tab.SetHeaderConnection(null, null);
        Assert.Null(tab.Document.Header.Connection);
    }

    [Fact]
    public void ConnectionSelectionFollowsTheActiveTab()
    {
        using var vm = CreateViewModel();
        var first = Assert.IsType<QueryTabViewModel>(vm.SelectedTab);
        var database = new ConnectionInfo
        {
            Id = Guid.NewGuid(),
            Name = "demo-db",
        };
        vm.Connections.Add(database);

        vm.SelectedConnection = database;
        Assert.Equal(database.Id.ToString("D"), first.Document.Header.Connection?.Id);

        vm.NewQuery();
        var second = Assert.IsType<QueryTabViewModel>(vm.SelectedTab);
        Assert.Equal(database.Id.ToString("D"), second.Document.Header.Connection?.Id);

        vm.SelectedConnection = null;
        Assert.Null(second.Document.Header.Connection);

        vm.SelectedTab = first;
        Assert.Same(database, vm.SelectedConnection);
    }

    /// <summary>
    /// 隐藏结果面板只改可见性：输出仍在、状态仍是"有结果"，再显示时不需要重跑。
    /// </summary>
    [Fact]
    public void HidingResultsPanelKeepsOutput()
    {
        var tab = new QueryTabViewModel(
            new QueryDocument(new QueryHeader(), "1 + 1", hadHeader: false),
            filePath: null,
            Local);

        tab.AddChunk(new ResultChunk(
            tab.QueryId,
            1,
            ResultPayloadKind.Text,
            null,
            "2",
            null,
            null,
            DateTimeOffset.Now));

        Assert.True(tab.HasResults);
        Assert.True(tab.IsResultsPanelShown);

        tab.ResultsPanelEnabled = false;

        Assert.False(tab.IsResultsPanelShown);
        Assert.True(tab.HasResults);
        Assert.Single(tab.Chunks);

        tab.ResultsPanelEnabled = true;
        Assert.True(tab.IsResultsPanelShown);
    }

    /// <summary>视图菜单 / Ctrl+R 的开关要落到新标签页，并写回偏好（否则重启就丢）。</summary>
    [Fact]
    public void ToggleResultsPanelAppliesToTabsAndPersists()
    {
        UiPreferences? saved = null;
        using var vm = CreateViewModel(
            UiPreferences.Default,
            preferences => saved = preferences);

        Assert.True(vm.ShowResultsPanel);
        Assert.Equal("隐藏结果面板", vm.ResultsPanelMenuText);

        vm.ToggleResultsPanelCommand.Execute(null);

        Assert.False(vm.ShowResultsPanel);
        Assert.Equal("显示结果面板", vm.ResultsPanelMenuText);
        Assert.NotNull(saved);
        Assert.False(saved!.ShowResultsPanel);
        Assert.All(vm.Tabs, tab => Assert.False(tab.ResultsPanelEnabled));
        Assert.All(vm.Tabs, tab => Assert.False(tab.IsResultsPanelShown));

        vm.NewQuery();
        Assert.False(((QueryTabViewModel)vm.SelectedTab!).ResultsPanelEnabled);
    }

    /// <summary>下拉里的 .NET 版本必须来自本机安装清单，而不是只有 "Auto"。</summary>
    [Fact]
    public void RuntimeOptionsListInstalledVersions()
    {
        var options = QueryTabViewModel.RuntimeOptions;

        Assert.Equal("Auto", options[0].Label);
        Assert.Null(options[0].Version);
        Assert.True(options.Count > 1, "未探测到任何本机运行时，下拉会只剩 Auto。");
        Assert.All(options.Skip(1), option => Assert.Matches(@"^\d+\.\d+$", option.Version!));
        Assert.DoesNotContain(options, option => option.DisplayLabel.Contains("无引用包", StringComparison.Ordinal));
    }

    /// <summary>
    /// 语言下拉的四种模式必须齐备，且选中即写回头部；SQL 模式下 .NET 版本选择要收起来。
    /// </summary>
    [Fact]
    public void LanguageDropdownCoversFourModesAndHidesFrameworkForSql()
    {
        Assert.Equal(
            ["C# Program", "C# Statement(s)", "C# Expression", "SQL"],
            QueryTabViewModel.LanguageOptions);

        var tab = new QueryTabViewModel(
            new QueryDocument(new QueryHeader(), "1 + 1", hadHeader: false),
            filePath: null,
            Local);

        tab.Language = "C# Program";
        Assert.Equal(QueryKind.Program, tab.Document.Header.Kind);
        Assert.True(tab.IsFrameworkSelectorVisible);

        tab.Language = "C# Statement(s)";
        Assert.Equal(QueryKind.Statements, tab.Document.Header.Kind);

        tab.Language = "SQL";
        Assert.Equal(QueryKind.Sql, tab.Document.Header.Kind);
        Assert.False(tab.IsFrameworkSelectorVisible);
        Assert.Equal("1 + 1", tab.SqlText);
    }

    /// <summary>切到 Program 模式必须给出可编辑的 Main 骨架；来回切换不能重复插。</summary>
    [Fact]
    public void SwitchingToProgramInsertsMainSkeleton()
    {
        var tab = new QueryTabViewModel(
            new QueryDocument(new QueryHeader(), string.Empty, hadHeader: false),
            filePath: null,
            Local);

        tab.Language = "C# Program";

        Assert.Contains("void Main()", tab.Code, StringComparison.Ordinal);
        Assert.Contains("{" + Environment.NewLine, tab.Code, StringComparison.Ordinal);

        tab.Language = "C# Expression";
        tab.Language = "C# Program";

        Assert.Equal(1, CountOccurrences(tab.Code, "void Main()"));
    }

    /// <summary>Statements 切 Program：语句进 Main 方法体，using 指令留在外面。</summary>
    [Fact]
    public void SwitchingStatementsToProgramWrapsBodyIntoMain()
    {
        var tab = new QueryTabViewModel(
            new QueryDocument(
                new QueryHeader(),
                "using System.Text;" + Environment.NewLine + "var sb = new StringBuilder();" + Environment.NewLine + "sb.Dump();",
                hadHeader: false),
            filePath: null,
            Local);

        tab.Language = "C# Program";

        var normalized = tab.Code.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.StartsWith("using System.Text;\n\nvoid Main()\n{\n", normalized, StringComparison.Ordinal);
        Assert.Contains("\n    var sb = new StringBuilder();", normalized, StringComparison.Ordinal);
    }

    /// <summary>含 await 的语句切 Program 必须生成 async Main，否则包出来的普通方法直接 CS4033。</summary>
    [Fact]
    public void SwitchingAsyncStatementsToProgramUsesAsyncMain()
    {
        var tab = new QueryTabViewModel(
            new QueryDocument(
                new QueryHeader(),
                "await Task.Delay(1);" + Environment.NewLine + "1.Dump();",
                hadHeader: false),
            filePath: null,
            Local);

        tab.Language = "C# Program";

        Assert.Contains("async Task Main()", tab.Code, StringComparison.Ordinal);
        Assert.DoesNotContain("void Main()", tab.Code, StringComparison.Ordinal);
    }

    /// <summary>纯表达式切 Program 不改写：Program 模式本身就能直接求值，包进 Main 反而报 CS0201。</summary>
    [Fact]
    public void SwitchingExpressionToProgramKeepsExpression()
    {
        var tab = new QueryTabViewModel(
            new QueryDocument(new QueryHeader(), "1 + 1", hadHeader: false),
            filePath: null,
            Local);

        tab.Language = "C# Program";

        Assert.Equal("1 + 1", tab.Code);
    }

    /// <summary>file-based app 切 Program 不能套 Main：#: 指令进方法体会直接编译失败。</summary>
    [Fact]
    public void FileBasedAppSwitchingToProgramKeepsDirectivesOutsideBody()
    {
        var code = "#!/usr/bin/env dotnet\n#:property PublishAot=false\nusing System.Text;\nvar sb = new StringBuilder();\nsb.Dump();";
        var tab = new QueryTabViewModel(
            new QueryDocument(new QueryHeader(), code, hadHeader: false, isFileBasedApp: true),
            filePath: null,
            Local);

        tab.Language = "C# Program";

        var normalized = tab.Code.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.StartsWith("#!/usr/bin/env dotnet\n#:property PublishAot=false\n", normalized, StringComparison.Ordinal);
        Assert.True(
            normalized.IndexOf("void Main()", StringComparison.Ordinal) > normalized.IndexOf("using System.Text;", StringComparison.Ordinal),
            normalized);
        Assert.DoesNotContain("\n    #:", normalized, StringComparison.Ordinal);
        Assert.DoesNotContain("\n    using System.Text;", normalized, StringComparison.Ordinal);
        Assert.Contains("\n    var sb = new StringBuilder();", normalized, StringComparison.Ordinal);
    }

    /// <summary>普通查询切 Program 时 shebang / #: 指令留在文件头，只有语句进 Main。</summary>
    [Fact]
    public void HeaderDirectivesStayOutsideMainWhenSwitchingToProgram()
    {
        var code = "#:sdk Microsoft.NET.Sdk\nusing System.Text;\nvar sb = new StringBuilder();";
        var tab = new QueryTabViewModel(
            new QueryDocument(new QueryHeader(), code, hadHeader: false),
            filePath: null,
            Local);

        tab.Language = "C# Program";

        var normalized = tab.Code.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.StartsWith("#:sdk Microsoft.NET.Sdk\n", normalized, StringComparison.Ordinal);
        Assert.Contains("\nvoid Main()\n{\n", normalized, StringComparison.Ordinal);
        Assert.DoesNotContain("\n    #:", normalized, StringComparison.Ordinal);
    }

    /// <summary>热重载靠 CodeEdited 事件触发；首次运行前不标记 HasRun。</summary>
    [Fact]
    public void EditingCodeRaisesHotReloadSignal()
    {
        var tab = new QueryTabViewModel(
            new QueryDocument(new QueryHeader(), "1", hadHeader: false),
            filePath: null,
            Local);
        var raised = 0;
        tab.CodeEdited += (_, _) => raised++;

        tab.Code = "2";

        Assert.Equal(1, raised);
        Assert.False(tab.HasRun);
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static ILocalizer Local { get; } =
        Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans"));

    private static MainViewModel CreateViewModel(
        UiPreferences? preferences = null,
        Action<UiPreferences>? savePreferences = null)
    {
        var samples = Path.Combine(Path.GetTempPath(), "lp-toolbar-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(samples);
        return new MainViewModel(new ShellServices
        {
            Core = new ShellCoreServices
            {
                Compiler = new ThrowingCompiler(),
                SessionFactory = new ThrowingSessionFactory(),
                FileService = new EmptyFileService(),
                Dialogs = new NullDialogService(),
                Localizer = Local,
                Reporter = new NullReporter(),
                ExecutionOptions = new ExecutionOptions(),
                SamplesDirectory = samples,
            },
            Workspace = new ShellWorkspaceServices
            {
                Preferences = preferences,
                SavePreferences = savePreferences,
            },
        });
    }

    private sealed class FakeInspection : IQueryInspectionService
    {
        public QueryInspection Inspect(string assemblyPath) => throw new NotSupportedException();

        public Task<NativeInspectionResult> InspectNativeAsync(
            string assemblyPath,
            IReadOnlyList<int> metadataTokens,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public string DumpSyntax(string code) => "SYNTAX:" + code;

        public string DumpExpression(string code) => "EXPR:" + code;

        public SyntaxTreeSnapshot BuildSyntaxTree(string code) => new([]);
    }

    private sealed class ThrowingCompiler : IQueryCompiler
    {
        public Task<CompileResult> CompileAsync(
            QueryDocument document,
            CompileOptions options,
            CancellationToken cancellationToken) => throw new NotSupportedException();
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
