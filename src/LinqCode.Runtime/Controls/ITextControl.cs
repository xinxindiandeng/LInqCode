namespace LINQPad.Controls;

/// <summary>
/// 有文本输入面的控件（<c>TextBox</c> / <c>TextArea</c> / <c>DataListBox</c> / <c>FilePicker</c>）。
/// </summary>
/// <remarks>
/// 本批不实现任何具体输入控件 —— 输入控件的全部价值在 <see cref="TextInput"/> 上，
/// 没有事件通道就只剩一个「能看不能改」的框。先把接口按原形状放好，
/// 下一批实现时调用方（<c>panel.Children.Add(textBox)</c> 这类代码）不用改。
/// </remarks>
public interface ITextControl
{
    /// <summary>控件里的文本。</summary>
    string Text { get; set; }

    /// <summary>文本被修改。本批不会触发。</summary>
    event EventHandler? TextInput;

    /// <summary>全选内容。</summary>
    void SelectAll();
}
