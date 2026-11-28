namespace LinqCode.Core.Queries;

/// <summary>「My Extensions」脚本的位置与模板：两端共用同一份路径约定。</summary>
/// <remarks>
/// 放在「我的文档\LINQPad Scripts」下，和 WPF 的脚本目录一致；Arc 的脚本根在 LocalAppData，
/// 但 My Extensions 是全机器的公共扩展库，不跟着前端走。
/// </remarks>
public static class MyExtensionsPaths
{
    public const string FileName = "My Extensions.linq";

    /// <summary>扩展库脚本的完整路径（文件可能尚不存在）。</summary>
    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "LINQPad Scripts",
        FileName);

    /// <summary>确保目录与文件存在；新建时写入一个最小可编辑的模板。</summary>
    public static string EnsureTemplate()
    {
        var path = FilePath;
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);

        if (!File.Exists(path))
        {
            File.WriteAllText(path, Template);
        }

        return path;
    }

    /// <summary>模板正文：头部给出 Program 形态，正文用注释说明作用与关闭方式。</summary>
    public const string Template = """
        <Query Kind="Program" />
        // My Extensions：这里的公开类型与扩展方法会被所有查询引用。
        // 在任意查询头部加 <DisableMyExtensions>true</DisableMyExtensions> 可单独关闭。
        // 修改保存后重新运行查询即可生效（按文件内容缓存编译产物）。
        """;
}
