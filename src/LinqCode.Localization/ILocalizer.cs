using System.Globalization;

namespace LinqCode.Localization;

/// <summary>UI 文案访问入口。命令与视图模型只保存资源键，不保存文本。</summary>
public interface ILocalizer
{
    string this[string key] { get; }

    CultureInfo UICulture { get; }

    event EventHandler? CultureChanged;

    string Format(string key, params object[] args);
}
