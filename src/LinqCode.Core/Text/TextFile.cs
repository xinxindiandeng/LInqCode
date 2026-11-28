using System.Text;

namespace LinqCode.Core.Text;

/// <summary>文本读写：保留编码、BOM 与换行；写入使用临时文件后原子替换。</summary>
public static class TextFile
{
    public const long MaxFileBytes = 50L * 1024 * 1024;

    public static TextFileContent Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new FileNotFoundException("文件不存在。", path);
        }

        if (info.Length > MaxFileBytes)
        {
            throw new IOException($"文件超过 {MaxFileBytes / 1024 / 1024} MB 上限，已拒绝读取。");
        }

        var bytes = File.ReadAllBytes(path);
        var detection = EncodingDetector.Detect(bytes);
        var text = detection.Encoding.GetString(bytes, detection.PreambleLength, bytes.Length - detection.PreambleLength);
        var lineEnding = LineEndings.Detect(text);
        var result = new TextFileInfo(detection.Encoding, detection.HasBom, lineEnding, lineEnding == LineEnding.Mixed);
        return new TextFileContent(text, result);
    }

    public static void Write(string path, string text, TextFileInfo info)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(info);

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var encoding = info.HasBom ? info.Encoding : EncodingDetector.WithoutBom(info.Encoding);
        var preamble = info.HasBom ? encoding.GetPreamble() : ReadOnlySpan<byte>.Empty;
        var body = encoding.GetBytes(text);

        var tempPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(preamble);
                stream.Write(body);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // 清理失败不覆盖原始异常。
        }
        catch (UnauthorizedAccessException)
        {
            // 同上。
        }
    }
}
