namespace LinqCode.Abstractions.Schema;

public enum SchemaNodeKind
{
    Connection,
    Folder,
    Table,
    View,
    Column,
    StoredProcedure,
    Function,
    Other,
}

/// <summary>Schema 树节点。驱动通过 Tag 携带私有数据，UI 不解析。</summary>
public sealed record SchemaNode(
    string Name,
    SchemaNodeKind Kind,
    string? Detail = null,
    string? ToolTip = null,
    string? Path = null,
    object? Tag = null)
{
    public bool IsExpandable => Kind is SchemaNodeKind.Connection or SchemaNodeKind.Folder
        or SchemaNodeKind.Table or SchemaNodeKind.View;
}
