using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LinqCode.Diagnostics.Redaction;
using Microsoft.Extensions.Logging;

namespace LinqCode.Diagnostics.ErrorReporting.Sinks;

/// <summary>结构化错误文件 Sink；按大小轮转，任何 IO/序列化异常都只记 fallback 日志。</summary>
public sealed class JsonLinesErrorSink : IErrorSink, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly TimeSpan FallbackLogWindow = TimeSpan.FromMinutes(1);

    private readonly string _filePath;
    private readonly long _maxBytes;
    private readonly int _retainedFiles;
    private readonly ILogger? _logger;
    private readonly object _gate = new();
    private StreamWriter? _writer;
    private long _bytes;
    private DateTimeOffset _lastFailureLog;
    private int _disposed;

    public JsonLinesErrorSink(
        string filePath,
        ILogger? logger = null,
        long maxBytes = 5 * 1024 * 1024,
        int retainedFiles = 3)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1024);
        ArgumentOutOfRangeException.ThrowIfLessThan(retainedFiles, 1);

        _filePath = filePath;
        _logger = logger;
        _maxBytes = maxBytes;
        _retainedFiles = retainedFiles;

        lock (_gate)
        {
            TryOpen();
        }
    }

    public void Write(ErrorReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        try
        {
            var sanitized = Sanitize(report);
            var line = JsonSerializer.Serialize(sanitized, JsonOptions);
            var size = Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;

            lock (_gate)
            {
                if (_writer is null && !TryOpen())
                {
                    return;
                }

                if (_bytes > 0 && _bytes + size > _maxBytes)
                {
                    Rotate();
                }

                if (_writer is null)
                {
                    return;
                }

                _writer.WriteLine(line);
                _bytes += size;
            }
        }
        catch (Exception exception)
        {
            LogFailure(exception);
        }
    }

    public void Flush()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        try
        {
            lock (_gate)
            {
                _writer?.Flush();
            }
        }
        catch (Exception exception)
        {
            LogFailure(exception);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        lock (_gate)
        {
            try
            {
                _writer?.Dispose();
            }
            catch (Exception exception)
            {
                LogFailure(exception);
            }
            finally
            {
                _writer = null;
            }
        }
    }

    private bool TryOpen()
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            _writer = new StreamWriter(
                new FileStream(_filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
            {
                AutoFlush = true,
            };
            _bytes = _writer.BaseStream.Length;
            return true;
        }
        catch (Exception exception)
        {
            _writer = null;
            LogFailure(exception);
            return false;
        }
    }

    private void Rotate()
    {
        _writer?.Dispose();
        _writer = null;

        var oldest = _filePath + "." + _retainedFiles;
        if (File.Exists(oldest))
        {
            File.Delete(oldest);
        }

        for (var index = _retainedFiles - 1; index >= 1; index--)
        {
            var source = _filePath + "." + index;
            if (File.Exists(source))
            {
                File.Move(source, _filePath + "." + (index + 1), overwrite: true);
            }
        }

        if (File.Exists(_filePath))
        {
            File.Move(_filePath, _filePath + ".1", overwrite: true);
        }

        _bytes = 0;
        TryOpen();
    }

    private void LogFailure(Exception exception)
    {
        var now = DateTimeOffset.UtcNow;
        if (now - _lastFailureLog < FallbackLogWindow)
        {
            return;
        }

        _lastFailureLog = now;
        _logger?.LogWarning(exception, "错误文件 Sink 失败，主流程继续：{Path}", _filePath);
    }

    private static ErrorReport Sanitize(ErrorReport report) => report with
    {
        Message = Redactor.Redact(report.Message),
        StackTrace = Redactor.Redact(report.StackTrace),
        ComponentId = Redactor.Redact(report.ComponentId),
        ModuleId = Redactor.Redact(report.ModuleId),
        PluginId = Redactor.Redact(report.PluginId),
        DriverId = Redactor.Redact(report.DriverId),
        Operation = Redactor.Redact(report.Operation),
        Attributes = report.Attributes is null
            ? null
            : report.Attributes.ToDictionary(
                pair => Redactor.Redact(pair.Key),
                pair => Redactor.Redact(pair.Value),
                StringComparer.Ordinal),
    };
}
