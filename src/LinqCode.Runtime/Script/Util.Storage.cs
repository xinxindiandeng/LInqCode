using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Storage;
using LinqCode.Runtime.Results;

namespace LINQPad;

public static partial class Util
{
    // 跨运行保存的小状态：令牌、上次跑到的位置、抓下来的一份原始响应。
    // 与文件系统的关系是「一个键一个文件」，键只用来命名、不参与路径拼接（防 ../ 穿越）。
    /// <summary>按 <paramref name="key"/> 保存一段文本，下次运行用 <see cref="LoadString"/> 取回。</summary>
    /// <remarks>
    /// 存在 <c>%LOCALAPPDATA%/LinqCode/ScriptState</c> 下，原子替换写入。
    /// 键没有命名空间隔离：两个脚本用同一个键就是同一份数据（参考实现也是如此，
    /// 「同一个键」在语义上就是「同一份共享状态」）。
    /// </remarks>
    public static void SaveString(string key, string data)
    {
        ArgumentNullException.ThrowIfNull(data);
        AtomicFile.WriteAllText(StatePath("ScriptState", key, ".txt"), data);
    }

    /// <summary>按 <paramref name="key"/> 保存一段字节。</summary>
    /// <remarks>
    /// 落盘形态是 Base64 文本：<see cref="AtomicFile"/> 只提供文本写，而「原子替换」这件事
    /// 比「省 33% 体积」重要 —— 这类状态都是小对象，写坏一次比多占几 KB 难查得多。
    /// </remarks>
    public static void SaveBytes(string key, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        AtomicFile.WriteAllText(StatePath("ScriptState", key, ".b64"), Convert.ToBase64String(data));
    }

    /// <summary>取回之前 <see cref="SaveString"/> 存下的文本；没存过返回 <see langword="null"/>。</summary>
    public static string? LoadString(string key)
    {
        var path = StatePath("ScriptState", key, ".txt");
        return File.Exists(path) ? AtomicFile.ReadAllText(path) : null;
    }

    /// <summary>取回之前 <see cref="SaveBytes"/> 存下的字节；没存过返回 <see langword="null"/>。</summary>
    public static byte[]? LoadBytes(string key)
    {
        var path = StatePath("ScriptState", key, ".b64");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return Convert.FromBase64String(AtomicFile.ReadAllText(path));
        }
        catch (FormatException ex)
        {
            // 手工改过这个文件是唯一的成因：报清楚是哪个键，别让脚本作者去猜。
            throw new InvalidDataException($"键 \"{key}\" 的保存内容不是合法的 Base64。", ex);
        }
    }

    /// <summary>把一个相对文件名解析成绝对路径。</summary>
    /// <remarks>
    /// 【与参考实现的差异】参考实现以「脚本所在目录」为基准；我们的执行上下文里没有
    /// 脚本路径（<c>CompiledQuery</c> 只带程序集路径），所以只能用当前工作目录。
    /// 要让结果与脚本位置绑定，请传绝对路径或自己用 <c>Path.Combine</c> 拼。
    /// </remarks>
    public static string GetFullPath(string nameOfReferencedFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameOfReferencedFile);
        return Path.GetFullPath(nameOfReferencedFile, Environment.CurrentDirectory);
    }

    /// <summary>在调试器下断下来（参考实现的 <c>Util.Break</c>）。</summary>
    /// <remarks>没有调试器attach 时 <see cref="Debugger.Break"/> 什么也不做，不会抛异常。</remarks>
    public static void Break() => Debugger.Break();

    /// <summary>先把一段话输出到结果区，再断下来。</summary>
    /// <remarks>
    /// 输出这一步很重要：没挂调试器时 <c>Break</c> 是空操作，
    /// 只留一行「执行到这儿了」的痕迹才知道脚本走到了哪个分支。
    /// </remarks>
    public static void Break(string message)
    {
        if (!string.IsNullOrEmpty(message))
        {
            ResultsWriter.Current?.WriteText(message, "Break");
        }

        Debugger.Break();
    }

    /// <summary>键 → 落盘路径；文件名只由「安全字符 + 键的哈希」组成。</summary>
    /// <remarks>
    /// 【为什么不直接用键当文件名】键可能含 <c>../</c>、<c>:</c>、保留设备名（CON / NUL）——
    /// 直接拼就是一条任意写盘的原语。这里把不安全字符换成下划线，再接 16 位哈希，
    /// 保证「不同键不撞文件」且「键永远出不了这个目录」。
    /// </remarks>
    /// <param name="folderName">子目录名（保存状态与缓存分开，便于「清缓存不动用户数据」）。</param>
    /// <param name="key">调用方给的键。</param>
    /// <param name="extension">文件后缀，含点。</param>
    internal static string StatePath(string folderName, string key, string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var safe = new StringBuilder(key.Length);
        foreach (var character in key)
        {
            safe.Append(char.IsLetterOrDigit(character) || character is '-' or '_' or '.' ? character : '_');
            if (safe.Length >= 48)
            {
                break;
            }
        }

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant();
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LinqCode",
            folderName);
        return Path.Combine(folder, safe + "-" + hash + extension);
    }
}
