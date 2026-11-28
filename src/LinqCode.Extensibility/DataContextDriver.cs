using LinqCode.Abstractions.Connections;
using LinqCode.Core.Results;

namespace LinqCode.Extensibility;

/// <summary>第三方驱动基类：连接、编译注入、上下文生命周期与展示扩展点。</summary>
public abstract class DataContextDriver
{
    public abstract string Name { get; }

    public abstract string Author { get; }

    public virtual Version Version => typeof(DataContextDriver).Assembly.GetName().Version ?? new Version(1, 0);

    public abstract string GetConnectionDescription(IConnectionInfo cxInfo);

    public virtual bool ShowConnectionDialog(IConnectionInfo cxInfo, ConnectionDialogOptions options) => false;

    public virtual bool TestConnection(IConnectionInfo cxInfo) => true;

    public virtual IEnumerable<string> GetAssembliesToAdd(IConnectionInfo cxInfo) => [];

    public virtual IEnumerable<string> GetNamespacesToAdd(IConnectionInfo cxInfo) => [];

    public virtual IEnumerable<string> GetNamespacesToRemove(IConnectionInfo cxInfo) => [];

    public virtual object? CreateContext(IConnectionInfo cxInfo, QueryExecutionManager mgr) => null;

    public virtual void InitializeContext(IConnectionInfo cxInfo, object context, QueryExecutionManager mgr)
    {
    }

    public virtual void OnQueryFinishing(IConnectionInfo cxInfo, object context, QueryExecutionManager mgr)
    {
    }

    public virtual void TearDownContext(IConnectionInfo cxInfo, object context, QueryExecutionManager mgr)
    {
    }

    public virtual ICustomMemberProvider? GetCustomDisplayMemberProvider(object obj) => null;

    public virtual void PreprocessObjectToWrite(ref object obj, ObjectGraphInfo info)
    {
    }
}

/// <summary>自定义列名/类型/取值，供结果网格使用。</summary>
public interface ICustomMemberProvider
{
    IEnumerable<string> GetNames();

    IEnumerable<Type> GetTypes();

    IEnumerable<object?> GetValues();
}

public sealed class ObjectGraphInfo
{
    public int Depth { get; init; }

    public int MaxDepth { get; init; } = 20;
}

/// <summary>驱动在查询执行期间可用的少量宿主能力。</summary>
public sealed class QueryExecutionManager
{
    public CancellationToken CancellationToken { get; init; }

    public string? ConnectionName { get; init; }

    public Action<object?, string?>? Dump { get; init; }

    public void Write(object? value, string? title = null) => Dump?.Invoke(value, title);
}
