using System.Collections.ObjectModel;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Ai;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Core.Queries;

namespace LinqCode.Arc.Services.Documents;

public sealed partial class ArcDocumentHost : ObservableObject
{
    // 文件操作：打开、保存、另存、还原、改名。改名要连带最近文件与磁盘上的旧名，五段必须一起看。
    /// <summary>
    /// 打开一个磁盘文件：已经开着就切过去，不重复开标签。
    /// </summary>
    /// <exception cref="InvalidOperationException">组合根没有注入文件服务。</exception>
    public ArcDocument OpenFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (_files is null)
        {
            throw new InvalidOperationException(Loc("Documents.NoFileService", "当前组合根没有配置文件服务。"));
        }

        var fullPath = Path.GetFullPath(path);
        if (Documents.FirstOrDefault(document => string.Equals(
                document.FilePath,
                fullPath,
                StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            Select(existing);
            return existing;
        }

        var content = _files.Open(fullPath);

        // 文件头与正文分开传：LoadFile 要拿它决定「种类/引用是文件里写死的，还是按代码推断的」。
        var document = CreateDocument(
            Path.GetFileName(fullPath),
            content.Document.Code,
            fullPath,
            content.Document);
        _files.AddRecentFile(fullPath);
        return document;
    }

    /// <summary>写回原路径；从未保存过的新文档会抛异常，调用方应先走另存为。</summary>
    public void SaveFile(ArcDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.FilePath is not { } path)
        {
            throw new InvalidOperationException(Loc("Documents.NoSavePath", "文档还没有保存路径，请使用另存为。"));
        }

        SaveFileAs(document, path);
    }

    /// <summary>保存到指定路径；没有扩展名时按 WPF 版补 <c>.linq</c>。</summary>
    public void SaveFileAs(ArcDocument document, string path)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (_files is null)
        {
            throw new InvalidOperationException(Loc("Documents.NoFileService", "当前组合根没有配置文件服务。"));
        }

        if (!Path.HasExtension(path))
        {
            path += ".linq";
        }

        var fullPath = Path.GetFullPath(path);

        // 走文档自己的 ParseForSave：文件头（种类/引用/NuGet）要跟着一起写回去，
        // 只 `QueryDocument.Parse(Code)` 会把头部整段丢掉，另存为之后引用全没了。
        _files.Save(fullPath, document.ParseForSave());
        document.MarkSaved(fullPath);
        _files.AddRecentFile(fullPath);
    }

    /// <summary>丢弃未保存改动，重新从磁盘读当前标签。</summary>
    public void RevertFile(ArcDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (_files is null || document.FilePath is not { } path || !File.Exists(path))
        {
            return;
        }

        var content = _files.Open(path);
        document.LoadFile(
            path,
            content.Document.Code,
            content.Document.HadHeader ? content.Document.Header : null);
    }

    /// <summary>把磁盘文件改名，并让标签指向新路径；未保存的改动仍然保留。</summary>
    public void RenameFile(ArcDocument document, string newName)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        if (document.FilePath is not { } path)
        {
            throw new InvalidOperationException(Loc("Documents.NoSavePathRename", "文档还没有保存路径，无法重命名。"));
        }

        if (!Path.HasExtension(newName))
        {
            newName += ".linq";
        }

        // 只接受文件名：用户想换目录应当走「另存为」。
        var fileName = Path.GetFileName(newName);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException(Loc("Documents.EmptyFileName", "文件名不能为空。"), nameof(newName));
        }

        var target = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, fileName);
        if (string.Equals(target, path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (File.Exists(target))
        {
            throw new IOException(
                ArcLocalizationHub.Current?.Format("Documents.TargetExists", fileName)
                ?? $"目标文件已存在：{fileName}");
        }

        File.Move(path, target);
        document.MarkRenamed(target);
        _files?.AddRecentFile(target);
    }
}
