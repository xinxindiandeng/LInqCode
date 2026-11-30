namespace LinqCode.Core.Results;

public enum ObjectNodeKind
{
    Scalar,
    List,
    Object,
    Exception,

    /// <summary>自带 HTML 的内容（<see cref="IHtmlContent"/>）：不展开成员，原样注入结果区。</summary>
    Html,
}
