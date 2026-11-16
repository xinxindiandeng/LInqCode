using Lp.Abstractions.Schema;

namespace Lp.UI.Schema;

public enum SchemaCommandKind
{
    EditData,
    NewTable,
    RenameTable,
    DropTable,
}

/// <summary>Schema 树的右键/管理菜单请求；节点为空表示只带了当前连接。</summary>
public sealed class SchemaCommandRequestedEventArgs : EventArgs
{
    public SchemaCommandRequestedEventArgs(SchemaCommandKind command, SchemaNode? node)
    {
        Command = command;
        Node = node;
    }

    public SchemaCommandKind Command { get; }

    public SchemaNode? Node { get; }
}