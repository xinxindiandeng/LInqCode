using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LinqCode.Abstractions.Modules;
using LinqCode.Diagnostics.Redaction;
using Microsoft.Extensions.Logging;

namespace LinqCode.Diagnostics.ErrorReporting;

/// <summary>导出脱敏后的诊断快照：近期错误、模块清单、应用信息和宿主日志尾部。</summary>
public sealed class DiagnosticsExporter : IDiagnosticsExporter
{
    private const int MaxReports = 500;
    private const int MaxLogLinesPerFile = 200;
    private const int MaxLogLineLength = 4000;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IDiagnosticsQuery _query;
    private readonly string _logDirectory;
    private readonly Func<IReadOnlyList<ModuleDescriptor>>? _modules;
    private readonly ILogger? _logger;

    public DiagnosticsExporter(
        IDiagnosticsQuery query,
        string logDirectory,
        Func<IReadOnlyList<ModuleDescriptor>>? modules = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentException.ThrowIfNullOrEmpty(logDirectory);
        _query = query;
        _logDirectory = logDirectory;
        _modules = modules;
        _logger = logger;
    }

    public Task<string> ExportAsync(string zipPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);
        return Task.Run(() => Export(zipPath, cancellationToken), cancellationToken);
    }

    private string Export(string zipPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = Path.GetFullPath(zipPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        var staging = Path.Combine(Path.GetTempPath(), "lp-diagnostics-" + Guid.NewGuid().ToString("N"));
        var tempZip = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(staging);
        try
        {
            WriteErrors(staging, cancellationToken);
            WriteAppInfo(staging);
            WriteModules(staging);
            WriteLogSummary(staging, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            ZipFile.CreateFromDirectory(staging, tempZip, CompressionLevel.Optimal, includeBaseDirectory: false);
            File.Move(tempZip, fullPath, overwrite: true);
            return fullPath;
        }
        finally
        {
            TryDeleteFile(tempZip);
            TryDeleteDirectory(staging);
        }
    }

    private void WriteErrors(string staging, CancellationToken cancellationToken)
    {
        var path = Path.Combine(staging, "errors.jsonl");
        using var writer = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        foreach (var report in _query.Recent(MaxReports))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var safe = report with
            {
                Message = Redactor.Redact(report.Message),
                StackTrace = Sanitize(report.StackTrace),
                ComponentId = Sanitize(report.ComponentId),
                ModuleId = Sanitize(report.ModuleId),
                PluginId = Sanitize(report.PluginId),
                DriverId = Sanitize(report.DriverId),
                Operation = Sanitize(report.Operation),
                CorrelationId = Sanitize(report.CorrelationId),
                Attributes = report.Attributes?.ToDictionary(
                    pair => pair.Key,
                    pair => Redactor.Redact(pair.Value)),
            };
            writer.WriteLine(JsonSerializer.Serialize(safe, JsonOptions));
        }
    }

    private void WriteAppInfo(string staging)
    {
        var version = typeof(DiagnosticsExporter).Assembly.GetName().Version?.ToString() ?? "unknown";
        var info = new
        {
            product = "LinqCode",
            version,
            runtime = RuntimeInformation.FrameworkDescription,
            os = RuntimeInformation.OSDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            processId = Environment.ProcessId,
            timestamp = DateTimeOffset.UtcNow,
            reportCount = _query.Recent(MaxReports).Count,
            logDirectory = Redactor.Redact(_logDirectory),
        };
        File.WriteAllText(
            Path.Combine(staging, "app-info.json"),
            JsonSerializer.Serialize(info, JsonOptions),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private void WriteModules(string staging)
    {
        IReadOnlyList<ModuleDescriptor>? modules;
        try
        {
            modules = _modules?.Invoke();
        }
        catch (Exception exception)
        {
            _logger?.LogWarning(exception, "导出模块清单失败");
            return;
        }

        if (modules is null)
        {
            return;
        }

        var rows = modules
            .OrderBy(module => module.Id, StringComparer.Ordinal)
            .Select(module => new
            {
                id = module.Id,
                name = module.Name,
                version = module.Version,
                apiVersion = module.ApiVersion,
                kind = module.Kind.ToString(),
                unloadPolicy = module.UnloadPolicy.ToString(),
                activation = module.Activation.Select(item => item.Key).ToArray(),
                contributions = module.Contributions
                    .Select(item => new { point = item.Point, id = item.Id, displayName = item.DisplayName })
                    .ToArray(),
                dependencies = module.Dependencies
                    .Select(item => new { id = item.Id, versionRange = item.VersionRange, optional = item.Optional })
                    .ToArray(),
            })
            .ToArray();

        File.WriteAllText(
            Path.Combine(staging, "modules.json"),
            JsonSerializer.Serialize(rows, JsonOptions),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private void WriteLogSummary(string staging, CancellationToken cancellationToken)
    {
        var path = Path.Combine(staging, "logs-summary.txt");
        using var writer = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.WriteLine("# 近期日志尾部（应用与宿主的 *.log / *.jsonl，已脱敏）");

        if (!Directory.Exists(_logDirectory))
        {
            writer.WriteLine("(日志目录不存在)");
            return;
        }

        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(_logDirectory, "*", SearchOption.TopDirectoryOnly)
                .Where(file =>
                {
                    var extension = Path.GetExtension(file);
                    return extension.Equals(".log", StringComparison.OrdinalIgnoreCase)
                        || extension.Equals(".jsonl", StringComparison.OrdinalIgnoreCase);
                })
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            writer.WriteLine($"(无法枚举日志目录：{exception.GetType().Name})");
            return;
        }

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.WriteLine();
            writer.WriteLine($"== {Path.GetFileName(file)} ==");
            foreach (var line in ReadTail(file, MaxLogLinesPerFile))
            {
                writer.WriteLine(Redactor.Redact(line));
            }
        }
    }

    private static IReadOnlyList<string> ReadTail(string path, int maxLines)
    {
        var lines = new Queue<string>(maxLines);
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            while (reader.ReadLine() is { } line)
            {
                if (line.Length > MaxLogLineLength)
                {
                    line = line[..MaxLogLineLength] + "...";
                }

                if (lines.Count == maxLines)
                {
                    lines.Dequeue();
                }

                lines.Enqueue(line);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ["(跳过：无法读取 " + exception.GetType().Name + ")"];
        }

        return lines.ToArray();
    }

    private static string? Sanitize(string? value) => value is null ? null : Redactor.Redact(value);

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
