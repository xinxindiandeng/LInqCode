using System.Text;
using System.Text.Json;
using LinqCode.Diagnostics.Redaction;
using Microsoft.Extensions.Logging;

namespace LinqCode.Diagnostics.Logging;

/// <summary>结构化 JSON Lines 日志。写入线程安全，单文件按大小滚动一次。</summary>
public sealed class JsonLinesFileLoggerProvider : ILoggerProvider
{
    private readonly object _gate = new();
    private readonly StreamWriter _writer;
    private readonly long _maxBytes;

    public JsonLinesFileLoggerProvider(string filePath, long maxBytes = 10 * 1024 * 1024)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        _maxBytes = maxBytes;
        _writer = new StreamWriter(new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        { AutoFlush = true };
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    internal void Write(string category, LogLevel level, EventId eventId, string message)
    {
        var line = JsonSerializer.Serialize(new
        {
            ts = DateTimeOffset.Now,
            level = level.ToString(),
            category,
            eventId = eventId.Id,
            message = Redactor.Redact(message),
        });

        lock (_gate)
        {
            if (_writer.BaseStream.Length > _maxBytes)
            {
                // SetLength 只改长度不移动 Position：必须把读写指针拨回 0，
                // 否则下一条日志写在旧末尾偏移处，中间被文件系统填 NUL，JSON Lines 从此损坏。
                _writer.BaseStream.Seek(0, SeekOrigin.Begin);
                _writer.BaseStream.SetLength(0);
            }

            _writer.WriteLine(line);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _writer.Dispose();
        }
    }

    private sealed class FileLogger : ILogger
    {
        private readonly JsonLinesFileLoggerProvider _owner;
        private readonly string _category;

        public FileLogger(JsonLinesFileLoggerProvider owner, string category)
        {
            _owner = owner;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var message = formatter(state, exception);
            if (exception is not null)
            {
                message += Environment.NewLine + exception;
            }

            _owner.Write(_category, logLevel, eventId, message);
        }
    }
}
