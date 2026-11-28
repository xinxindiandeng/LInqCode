using System.Globalization;
using System.IO;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Plugins;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Shell;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class PluginCommandFlowTests
{
    [Fact]
    public async Task PluginCommandAppearsLocalizedAndReplacesScript()
    {
        var manager = new FakePluginManager();
        using var viewModel = CreateViewModel(manager);

        manager.CommandsList.Add(new PluginCommandDescriptor(
            "sample.insert-template.hello",
            "sample.insert-template",
            "Plugin.InsertTemplate.Hello",
            null));
        manager.RaiseChanged();

        var command = Assert.Single(viewModel.PluginCommands);
        Assert.True(viewModel.HasPluginCommands);
        Assert.Equal("插入 Hello 模板", command.Display);

        command.Command.Execute(null);
        await WaitUntilAsync(
            () => viewModel.SelectedTab?.Code.Contains("Hello", StringComparison.Ordinal) == true,
            TimeSpan.FromSeconds(3));

        Assert.Equal("sample.insert-template.hello", manager.ExecutedCommandId);
        Assert.True(viewModel.SelectedTab!.IsDirty);
        Assert.Contains("void Hello()", viewModel.SelectedTab.Code, StringComparison.Ordinal);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.True(condition(), "插件命令未在超时内完成。");
    }

    private static MainViewModel CreateViewModel(IPluginManager manager) =>
        new(new ShellServices
        {
            Core = new ShellCoreServices
            {
                Compiler = new NullCompiler(),
                SessionFactory = new NullSessionFactory(),
                FileService = new NullFileService(),
                Dialogs = new NullDialogs(),
                Localizer = Localizer.Create(new CultureInfo("zh-Hans")),
                Reporter = new NullReporter(),
                ExecutionOptions = new ExecutionOptions(),
                SamplesDirectory = Path.Combine(Path.GetTempPath(), "lp-missing-samples"),
            },
            Extensions = new ShellExtensionServices { PluginManager = manager },
        });

    private sealed class FakePluginManager : IPluginManager
    {
        public List<PluginCommandDescriptor> CommandsList { get; } = new();

        public string? ExecutedCommandId { get; private set; }

        public IReadOnlyList<PluginDescriptor> Plugins => Array.Empty<PluginDescriptor>();

        public IReadOnlyList<PluginCommandDescriptor> Commands => CommandsList;

        public IReadOnlyList<PluginDriverRegistration> Drivers => Array.Empty<PluginDriverRegistration>();

        public event EventHandler? Changed;

        public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

        public Task<PluginLoadReport> LoadAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult(PluginLoadReport.Empty);

        public Task EnableAsync(string pluginId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task DisableAsync(string pluginId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task UnloadAsync(string pluginId, CancellationToken cancellationToken) => Task.CompletedTask;

        public async Task ExecuteCommandAsync(
            string commandId,
            PluginCommandInvocation invocation,
            CancellationToken cancellationToken)
        {
            ExecutedCommandId = commandId;
            await invocation.ReplaceScriptTextAsync(
                "void Hello() => Console.WriteLine(\"Hello\");",
                cancellationToken);
        }
    }

    private sealed class NullCompiler : IQueryCompiler
    {
        public Task<CompileResult> CompileAsync(
            QueryDocument document,
            CompileOptions options,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class NullSessionFactory : IQuerySessionFactory
    {
        public IQuerySession Create(ExecutionOptions options) => throw new NotSupportedException();
    }

    private sealed class NullFileService : IQueryFileService
    {
        public QueryFileContent Open(string path) => throw new NotSupportedException();

        public void Save(string path, QueryDocument document) => throw new NotSupportedException();

        public IReadOnlyList<string> LoadRecentFiles() => Array.Empty<string>();

        public void AddRecentFile(string path)
        {
        }
    }

    private sealed class NullDialogs : IFileDialogService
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
