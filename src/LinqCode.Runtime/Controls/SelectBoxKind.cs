namespace LINQPad.Controls;

/// <summary>下拉框的形态（参考实现的 <c>SelectBoxKind</c>）。</summary>
public enum SelectBoxKind
{
    /// <summary>普通下拉（点开才展开）。</summary>
    DropDown,

    /// <summary>展开的列表框（一次性显示若干项）。</summary>
    ListBox,

    /// <summary>可多选的列表框。</summary>
    MultiSelectListBox,
}
