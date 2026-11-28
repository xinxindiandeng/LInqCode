using System.Text;

namespace LinqCode.Core.Text;

public sealed record EncodingDetection(Encoding Encoding, bool HasBom, int PreambleLength);

/// <summary>检测 UTF-8/UTF-16/UTF-32 与 BOM。未识别按 UTF-8 无 BOM 处理。</summary>
public static class EncodingDetector
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    private static readonly UnicodeEncoding Utf16LeNoBom = new(bigEndian: false, byteOrderMark: false);
    private static readonly UnicodeEncoding Utf16LeBom = new(bigEndian: false, byteOrderMark: true);
    private static readonly UnicodeEncoding Utf16BeBom = new(bigEndian: true, byteOrderMark: true);

    public static EncodingDetection Detect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 4)
        {
            if (bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF)
            {
                return new EncodingDetection(new UTF32Encoding(bigEndian: true, byteOrderMark: true), true, 4);
            }

            if (bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
            {
                return new EncodingDetection(new UTF32Encoding(bigEndian: false, byteOrderMark: true), true, 4);
            }
        }

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return new EncodingDetection(new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), true, 3);
        }

        if (bytes.Length >= 2)
        {
            if (bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                return new EncodingDetection(Utf16LeBom, true, 2);
            }

            if (bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                return new EncodingDetection(Utf16BeBom, true, 2);
            }
        }

        return new EncodingDetection(Utf8NoBom, false, 0);
    }

    internal static Encoding WithoutBom(Encoding encoding)
    {
        if (encoding is UTF8Encoding)
        {
            return Utf8NoBom;
        }

        if (encoding is UnicodeEncoding unicode && unicode.GetPreamble().Length > 0)
        {
            return Utf16LeNoBom;
        }

        return encoding;
    }
}
