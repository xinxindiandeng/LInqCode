namespace LinqCode.Core.Results;

/// <summary>结果对象图中立节点。所有格式化器（HTML/文本/网格）共用这一棵树。</summary>
public class ObjectNode
{
    public ObjectNode(ObjectNodeKind kind, string? typeName = null)
    {
        Kind = kind;
        TypeName = typeName;
    }

    public ObjectNodeKind Kind { get; }

    public string? TypeName { get; }

    /// <summary>作为父节点成员时的名称（对象属性名 / 字典键）。</summary>
    public string? MemberName { get; set; }

    public bool IsTruncated { get; internal set; }

    public bool IsCircular { get; internal set; }

    public string? TruncationNote { get; internal set; }

    /// <summary>对象成员；每个子节点的 MemberName 表示成员名。</summary>
    public List<ObjectNode> Members { get; } = new();

    public void AddMember(string name, ObjectNode value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.MemberName = name;
        Members.Add(value);
    }

    /// <summary>便捷方法：直接添加标量成员。复杂对象请使用 <see cref="ObjectNodeBuilder"/>。</summary>
    public void AddMember(string name, object? value)
    {
        var node = ScalarNode.From(value);
        node.MemberName = name;
        Members.Add(node);
    }
}
