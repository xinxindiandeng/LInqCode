using System.Globalization;
using System.IO;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Shell;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class RecoveryFlowTests
{
    [Fact]
    public async Task AcceptedSnapshotReplacesBlankTab()
    {
        var recovery = new FakeRecovery();
        recovery.Available.Add(Snapshot("q1", "var recovered = 1;"));

        var viewModel = CreateViewModel(recovery, accept: true);

        await viewModel.RestoreRecoveryAsync();

        var tab = Assert.Single(viewModel.Tabs);
        Assert.Equal("var recovered = 1;", tab.Code);
        Assert.True(tab.IsDirty);
        Assert.Equal(["q1"], recovery.Deleted);
        Assert.Equal(["q1"], recovery.Scanned);
    }

    [Fact]
    public async Task RejectedSnapshotIsDismissedAndBlankTabKept()
    {
        var recovery = new FakeRecovery();
        recovery.Available.Add(Snapshot("q2", "var skipped = 1;"));

        var viewModel = CreateViewModel(recovery, accept: false);

        await viewModel.RestoreRecoveryAsync();

        var tab = Assert.Single(viewModel.Tabs);
        Assert.Equal(string.Empty, tab.Code);
        Assert.Equal(["q2"], recovery.Dismissed);
        Assert.Empty(recovery.Deleted);
    }

    [Fact]
    public async Task ExpiredSnapshotsAreCleanedWithRetention()
    {
        var recovery = new FakeRecovery();
        var viewModel = CreateViewModel(recovery, accept: false);

        await viewModel.RestoreRecoveryAsync();

        Assert.NotNull(recovery.Cleanup);
        Assert.Equal(TimeSpan.FromDays(7), recovery.Cleanup!.Value.Retention);
    }

    private static RecoverySnapshot Snapshot(string id, string code) =>
        RecoverySnapshot.FromDocument(
            id,
            path: null,
            new QueryDocument(new QueryHeader(), code, hadHeader: false),
            isDirty: true,
            DateTimeOffset.Now);

    private static MainViewModel CreateViewModel(FakeRecovery recovery, bool accept = true) =>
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
            Workspace = new ShellWorkspaceServices
            {
                RecoveryService = recovery,
                ConfirmRecovery = (_, _) => accept,
            },
        });

    private sealed class FakeRecovery : IRecoveryService
    {
        public List<RecoverySnapshot> Available { get; } = new();

        public List<string> Scanned { get; } = new();

        public List<string> Deleted { get; } = new();

        public List<string> Dismissed { get; } = new();

        public (DateTimeOffset Now, TimeSpan Retention)? Cleanup { get; private set; }

        public Task SaveAsync(RecoverySnapshot snapshot, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<IReadOnlyList<RecoverySnapshot>> TryRecoverAsync(CancellationToken cancellationToken)
        {
            Scanned.AddRange(Available.Select(snapshot => snapshot.QueryId));
            return Task.FromResult<IReadOnlyList<RecoverySnapshot>>(Available.ToArray());
        }

        public Task DeleteAsync(string queryId, CancellationToken cancellationToken)
        {
            Deleted.Add(queryId);
            return Task.CompletedTask;
        }

        public Task DismissAsync(string queryId, CancellationToken cancellationToken)
        {
            Dismissed.Add(queryId);
            return Task.CompletedTask;
        }

        public void CleanupExpired(DateTimeOffset now, TimeSpan retention) => Cleanup = (now, retention);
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
