namespace LinqCode.Abstractions.Connections;

/// <summary>驱动展示连接对话框时由宿主提供的上下文。</summary>
public sealed record ConnectionDialogOptions(bool IsNew, string? DefaultDriverId = null)
{
    public static ConnectionDialogOptions NewConnection { get; } = new(IsNew: true);

    public static ConnectionDialogOptions Edit { get; } = new(IsNew: false);
}
