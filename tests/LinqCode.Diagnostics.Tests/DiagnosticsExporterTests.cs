using System.IO.Compression;
using LinqCode.Abstractions.Modules;
using LinqCode.Diagnostics.ErrorReporting;
using Xunit;

namespace LinqCode.Diagnostics.Tests;

public sealed class DiagnosticsExporterTests
{
    [Fact]
    public async Task ExportWritesRedactedSnapshotWithHostLogsAndModules()
    {
        var root = CreateTempDirectory();
        try
        {
            var logDirectory = Path.Combine(root, "logs");
            Directory.CreateDirectory(logDirectory);
            File.WriteAllText(
                Path.Combine(logDirectory, "host-123.log"),
                "host started\nlogin password=hunter2\npath C:\\Users\\alice\\query.linq\n");
            File.WriteAllText(Path.Combine(logDirectory, "ignored.bin"), "hunter2");

            var report = new ErrorReport(
                "abc12345",
                "v1:test",
                ErrorSource.Plugin,
                ErrorSeverity.Error,
                "System.InvalidOperationException",
                "login failed: password=hunter2 at C:\\Users\\alice\\query.linq",
                "at Sample.Plugin.Run() in C:\\Users\\alice\\query.linq:line 3",
                "Command",
                null,
                "sample.plugin",
                null,
                "Run",
                "corr-1",
                DateTimeOffset.UtcNow,
                2,
                new Dictionary<string, string> { ["detail"] = "token=abc123secret" });

            var exporter = new DiagnosticsExporter(
                new FixedQuery([report]),
                logDirectory,
                () => [DiagnosticsModule.Descriptor]);
            var zipPath = Path.Combine(root, "out", "diag.zip");

            var result = await exporter.ExportAsync(zipPath);

            Assert.Equal(Path.GetFullPath(zipPath), result);
            Assert.True(File.Exists(result));

            using var archive = ZipFile.OpenRead(result);
            var names = archive.Entries.Select(entry => entry.FullName).ToArray();
            Assert.Contains("errors.jsonl", names);
            Assert.Contains("app-info.json", names);
            Assert.Contains("modules.json", names);
            Assert.Contains("logs-summary.txt", names);

            var errors = ReadEntry(archive, "errors.jsonl");
            Assert.Contains("\"reportId\":\"abc12345\"", errors);
            Assert.Contains("password=***", errors);
            Assert.Contains("%USERPROFILE%", errors);
            Assert.DoesNotContain("hunter2", errors);
            Assert.DoesNotContain("alice", errors);
            Assert.DoesNotContain("abc123secret", errors);

            var logs = ReadEntry(archive, "logs-summary.txt");
            Assert.Contains("host-123.log", logs);
            Assert.Contains("host started", logs);
            Assert.DoesNotContain("hunter2", logs);
            Assert.DoesNotContain("alice", logs);
            Assert.DoesNotContain("ignored.bin", logs);

            var modules = ReadEntry(archive, "modules.json");
            Assert.Contains("lp.diagnostics", modules);
            Assert.Contains("Never", modules);

            var info = ReadEntry(archive, "app-info.json");
            Assert.Contains("LinqCode", info);
            Assert.DoesNotContain("hunter2", info);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsModuleIsLazyAndNeverUnloads()
    {
        var descriptor = DiagnosticsModule.Descriptor;

        Assert.Equal(DiagnosticsContract.ModuleId, descriptor.Id);
        Assert.Equal(ModuleKind.Builtin, descriptor.Kind);
        Assert.Equal(ModuleUnloadPolicy.Never, descriptor.UnloadPolicy);
        Assert.DoesNotContain(descriptor.Activation, item => item.Kind == ActivationKind.Startup);
        Assert.Contains(
            descriptor.Activation,
            item => item.Kind == ActivationKind.Command && item.Target == DiagnosticsContract.OpenCommand);
        Assert.Contains(
            descriptor.Activation,
            item => item.Kind == ActivationKind.Panel && item.Target == DiagnosticsContract.PanelTarget);
        Assert.Empty(descriptor.Dependencies);
    }

    private static string ReadEntry(ZipArchive archive, string name)
    {
        var entry = Assert.Single(archive.Entries, item => item.FullName == name);
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "lp-diagnostics-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class FixedQuery(IReadOnlyList<ErrorReport> reports) : IDiagnosticsQuery
    {
        public IReadOnlyList<ErrorReport> Recent(int limit = 100) =>
            reports.Take(limit).ToArray();

        public ErrorReport? Find(string reportId) =>
            reports.FirstOrDefault(report => report.ReportId == reportId);

        public IReadOnlyList<ErrorGroup> Groups(int limit = 100) => [];
    }
}
