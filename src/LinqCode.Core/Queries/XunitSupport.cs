namespace LinqCode.Core.Queries;

/// <summary>「添加 XUnit 测试支持」的头部变换与脚手架文本。</summary>
public static class XunitSupport
{
    public const string PackageId = "xunit";

    public const string Namespace = "Xunit";

    /// <summary>
    /// 给查询头部补上 xunit 引用与命名空间；已有同名项时不重复添加。
    /// 返回是否真的改动了头部。
    /// </summary>
    public static bool Enable(QueryHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        var changed = false;

        if (!header.NuGetReferences.Any(reference =>
                string.Equals(reference.Id, PackageId, StringComparison.OrdinalIgnoreCase)))
        {
            header.NuGetReferences.Add(new NuGetReference(PackageId, null));
            changed = true;
        }

        if (!header.Namespaces.Any(ns => string.Equals(ns, Namespace, StringComparison.Ordinal)))
        {
            header.Namespaces.Add(Namespace);
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// 运行测试用的入口方法。LINQPad 的测试支持需要固定入口名，
    /// 这里复用既有的 Main1..9 入口机制：脚本菜单「运行 XUnit 测试」按 <c>RunTests</c> 跑。
    /// </summary>
    public const string EntryPoint = "RunTests";

    /// <summary>插入编辑器的一段入口方法；测试本体由用户自己写在查询里。</summary>
    public const string HelperSnippet = "void RunTests() => Util.RunTests();";
}
