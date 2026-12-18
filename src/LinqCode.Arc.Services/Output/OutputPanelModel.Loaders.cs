using System.Collections.ObjectModel;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Inspection;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Ai;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Results;

namespace LinqCode.Arc.Services.Output;

public sealed partial class OutputPanelModel : ObservableObject
{
    // 按需加载：表达式、SQL、语法树三块的惰性加载与缓存键。
    private async Task EnsureExpressionAsync(CancellationToken cancellationToken)
    {
        var code = _document.Code;
        var isExpression = _document.IsExpressionQuery;
        if (string.Equals(_computedForCode, code, StringComparison.Ordinal) && _computedAsExpression == isExpression)
        {
            return;
        }

        if (_inspection is null)
        {
            RememberExpression(code, isExpression);
            ExpressionText = string.Empty;
            ExpressionHint = Loc("Results.Expression.NoService", "检查服务未接入：表达式树需要 Roslyn 语义服务。");
            return;
        }

        if (!isExpression)
        {
            // 语句模式没有「一个表达式」可言：硬算只会得到一棵包着整段代码的树。
            // 提示文案与 WPF 版同一资源键（Results.Expression.Empty）。
            RememberExpression(code, isExpression);
            ExpressionText = string.Empty;
            ExpressionHint = Loc("Results.Expression.Empty", "λ 视图仅适用于 C# Expression 查询。");
            return;
        }

        try
        {
            var text = await Task
                .Run(() => _inspection.DumpExpression(code), cancellationToken)
                .ConfigureAwait(true);
            if (!string.Equals(_document.Code, code, StringComparison.Ordinal)
                || _document.IsExpressionQuery != isExpression)
            {
                return;
            }

            ExpressionText = text;
            RememberExpression(code, isExpression);
            ExpressionHint = string.IsNullOrWhiteSpace(ExpressionText)
                ? Loc("Results.Expression.Empty", "λ 视图仅适用于 C# Expression 查询。")
                : string.Empty;
        }
        catch (OperationCanceledException)
        {
            // 取消/失败不写缓存键：同一段代码再切回来必须重试，不能永久停在提示上。
            ExpressionText = string.Empty;
            ExpressionHint = Loc("Results.Cancelled", "查询已取消。");
        }
#pragma warning disable CA1031 // 语义服务对破损代码可能抛任意异常；输出区不能因此崩掉。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            ExpressionText = string.Empty;
            ExpressionHint = ArcLocalizationHub.Current?.Format("Results.Expression.Failed", ex.Message)
                ?? $"表达式树生成失败：{ex.Message}";
        }
    }

    private void RememberExpression(string code, bool isExpression)
    {
        _computedForCode = code;
        _computedAsExpression = isExpression;
    }

    private void RefreshSql()
    {
        if (_document.IsSqlQuery)
        {
            SqlText = _document.Code;
            SqlHint = string.Empty;
            return;
        }

        SqlText = _document.ExecutedSql ?? string.Empty;
        SqlHint = string.IsNullOrWhiteSpace(SqlText)
            ? Loc("Results.Sql.Empty", "本次查询未使用 SQL。")
            : string.Empty;
    }

    private async Task EnsureSyntaxAsync(CancellationToken cancellationToken)
    {
        var code = _document.Code;
        if (string.Equals(_syntaxComputedForCode, code, StringComparison.Ordinal))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(code) || _inspection is null)
        {
            Syntax.LoadFailed(Loc("Results.Syntax.Empty", "运行查询后可查看语法树。"));
            return;
        }

        // 每次真正解析都领一个版本号：解析期间代码被改掉或又发起一次，旧快照不能盖掉新结果。
        var version = ++_syntaxLoadVersion;
        try
        {
            // 解析（Roslyn 建树 + 建行）放后台；装表必须回界面线程，
            // 否则 Rows/GraphNodes 的通知会让控件在工作线程上重绑 ItemsSource、重绘关系图。
            var snapshot = await Task.Run(() => _inspection.BuildSyntaxTree(code), cancellationToken)
                .ConfigureAwait(true);
            if (version != _syntaxLoadVersion
                || !string.Equals(_document.Code, code, StringComparison.Ordinal))
            {
                return;
            }

            Syntax.Apply(snapshot);
            _syntaxComputedForCode = code;
        }
        catch (OperationCanceledException)
        {
            if (version == _syntaxLoadVersion)
            {
                Syntax.LoadFailed(Loc("Results.Cancelled", "查询已取消。"));
            }
        }
#pragma warning disable CA1031 // 同上：语法树是只读辅助视图，失败只写提示。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (version == _syntaxLoadVersion)
            {
                Syntax.LoadFailed(ArcLocalizationHub.Current?.Format("Results.Syntax.Failed", ex.Message)
                    ?? $"语法树生成失败：{ex.Message}");
            }
        }
    }
}
