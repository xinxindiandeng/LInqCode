using LinqCode.Abstractions.Database;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Dialogs;

/// <summary>
/// 数据库管理窗口左侧的表项：表名 + 「N 列 · N 行」摘要。
/// </summary>
/// <remarks>
/// 行数要单独查一次 <c>COUNT(*)</c>，所以先给「…」占位、加载完成再回填；
/// 直接把 <see cref="TableSchemaInfo"/> 绑到界面会让列表只能显示表名，用户没法判断哪张是空表。
/// </remarks>
public sealed class DatabaseTableItem : ObservableObject
{
    private string _detail;

    public DatabaseTableItem(TableSchemaInfo schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        Schema = schema;
        _detail = ArcLocalizationHub.Current?.Format("Schema.TableSummary", schema.Columns.Count, "…")
            ?? $"{schema.Columns.Count} cols";
    }

    public TableSchemaInfo Schema { get; }

    public string Name => Schema.Name;

    /// <summary>只读（视图或缺少主键的表）在界面上要能看出「能不能改」。</summary>
    public bool IsEditable => Schema.IsEditable;

    public string Detail
    {
        get => _detail;
        private set => SetProperty(ref _detail, value);
    }

    /// <summary>回填行数；只影响摘要，不动表结构。</summary>
    public void SetRowCount(int total) =>
        Detail = ArcLocalizationHub.Current?.Format("Schema.TableSummary", Schema.Columns.Count, total)
            ?? $"{Schema.Columns.Count} cols · {total} rows";
}
