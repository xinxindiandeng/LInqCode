using System.Text;

namespace LinqCode.Core.Text;

/// <summary>文件编码与换行元数据；写回时按此恢复原貌。</summary>
public sealed record TextFileInfo(Encoding Encoding, bool HasBom, LineEnding LineEnding, bool HasMixedLineEndings)
{
    public string NewLine => LineEndings.ToNewLine(LineEnding == LineEnding.Mixed ? LineEnding.Lf : LineEnding);
}
