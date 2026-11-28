namespace LinqCode.Core.Results;

public sealed class ListNode : ObjectNode
{
    public ListNode(string? typeName = null, int? totalCount = null)
        : base(ObjectNodeKind.List, typeName)
    {
        TotalCount = totalCount;
    }

    public List<ObjectNode> Items { get; } = new();

    public int? TotalCount { get; }

    public void Add(ObjectNode child)
    {
        ArgumentNullException.ThrowIfNull(child);
        Items.Add(child);
    }
}
