namespace LINQPad.Controls;

/// <summary>
/// 单选按钮（参考实现的 <c>RadioButton</c>）：同组内互斥，点中一个就取消同组其他。
/// </summary>
/// <remarks>
/// 【互斥交给浏览器】<c>input[type=radio]</c> 加相同的 <c>name</c>，选中互斥是浏览器的原生行为。
/// 在脚本侧自己维护「组内谁被选中」需要知道全组实例，而「同组的另一个」可能是在另一次
/// <c>Dump</c> 里创建的 —— 那条路要么漏要么重。
/// <para>
/// 【<see cref="CheckBox.Text"/> / <see cref="CheckBox.Checked"/> 照常可用】
/// 继承来的成员语义不变，只是多了组名。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// new RadioButton("排序", "按金额", true).Dump();
/// new RadioButton("排序", "按时间").Dump();
/// </code>
/// </example>
public class RadioButton : CheckBox
{
    /// <summary>用组名、说明文字与回调构造。</summary>
    /// <param name="groupName">组名：同名的一组互斥。</param>
    /// <param name="text">说明文字。</param>
    /// <param name="isChecked">初始是否选中。</param>
    /// <param name="onClick">选中时回调。</param>
    public RadioButton(
        string groupName,
        string? text = null,
        bool isChecked = false,
        Action<RadioButton>? onClick = null)
        : this(groupName, new Label(text ?? string.Empty), isChecked, onClick)
    {
    }

    /// <summary>用组名、说明控件与回调构造。</summary>
    /// <param name="groupName">组名：同名的一组互斥。</param>
    /// <param name="captionControl">说明控件。</param>
    /// <param name="isChecked">初始是否选中。</param>
    /// <param name="onClick">选中时回调。</param>
    public RadioButton(
        string groupName,
        Control? captionControl,
        bool isChecked = false,
        Action<RadioButton>? onClick = null)
        : base(captionControl, isChecked)
    {
        // 基类构造里已经把 type 设成 checkbox 了，这里改掉。
        InputControl.HtmlElement["type"] = "radio";
        GroupName = groupName ?? string.Empty;

        // 回调不能直接透传给 base：Action<RadioButton> 与 Action<CheckBox> 方向相反（委托逆变）。
        if (onClick is not null)
        {
            Click += (_, _) => onClick(this);
        }
    }

    /// <summary>组名（渲染成 <c>name</c> 属性）。</summary>
    public string GroupName
    {
        get => InputControl.HtmlElement["name"] ?? string.Empty;
        set
        {
            if (string.IsNullOrEmpty(value))
            {
                InputControl.HtmlElement.SetAttribute("name", string.Empty);
                return;
            }

            InputControl.HtmlElement["name"] = value;
        }
    }
}
