using System.Collections.ObjectModel;
using System.IO;

namespace LinqCode.UI.Shell;

public sealed class ExplorerNode
{
    public ExplorerNode(string name, string? path = null, bool isFolder = false)
    {
        Name = name;
        Path = path;
        IsFolder = isFolder;
        (IconKey, IconBrushKey) = ResolveIcon(path, isFolder);
    }

    public string Name { get; }

    public string? Path { get; }

    public bool IsFolder { get; }

    public string IconKey { get; }

    public string IconBrushKey { get; }

    public ObservableCollection<ExplorerNode> Children { get; } = new();

    public bool IsExpanded { get; set; }

    private static (string IconKey, string IconBrushKey) ResolveIcon(string? path, bool isFolder)
    {
        if (isFolder)
        {
            return ("Folder", "FolderBrush");
        }

        if (string.IsNullOrEmpty(path))
        {
            return (string.Empty, "IconMutedBrush");
        }

        return System.IO.Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".linq" => ("File", "FileLinqBrush"),
            ".cs" or ".csx" => ("File", "FileCodeBrush"),
            ".sql" => ("File", "FileSqlBrush"),
            _ => ("File", "IconMutedBrush"),
        };
    }
}
