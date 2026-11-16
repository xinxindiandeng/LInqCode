using System.Globalization;
using System.Windows.Controls;

namespace Lp.UI.Localization;

/// <summary>
/// SearchPanel 只在捕获正则语法错误时读取 <c>ValidationRules[0]</c> 来创建 ValidationError，
/// 模板若没有规则会在非法正则时直接 IndexOutOfRange。匹配结果由控件自身逻辑给出，
/// 这里只需要占位，不做真正校验。
/// </summary>
public sealed class PassThroughValidationRule : ValidationRule
{
    public override ValidationResult Validate(object value, CultureInfo cultureInfo) =>
        ValidationResult.ValidResult;
}
