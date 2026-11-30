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
    // 输入区：表达式与 SQL 的文本/提示/是否有内容。
    public string ExpressionText
    {
        get => _expressionText;
        private set
        {
            if (SetProperty(ref _expressionText, value))
            {
                RaisePropertyChanged(nameof(HasExpressionText));
            }
        }
    }

    /// <summary>有内容才显示正文，否则显示原因——空白页什么都不说最让人困惑。</summary>
    public bool HasExpressionText => !string.IsNullOrEmpty(_expressionText);

    /// <summary>表达式页为空时的原因（不是表达式查询 / 没接检查服务），比空白页有用。</summary>
    public string ExpressionHint
    {
        get => _expressionHint;
        private set => SetProperty(ref _expressionHint, value);
    }

    public string SqlText
    {
        get => _sqlText;
        private set
        {
            if (SetProperty(ref _sqlText, value))
            {
                RaisePropertyChanged(nameof(HasSqlText));
            }
        }
    }

    public bool HasSqlText => !string.IsNullOrEmpty(_sqlText);

    public string SqlHint
    {
        get => _sqlHint;
        private set => SetProperty(ref _sqlHint, value);
    }
}
