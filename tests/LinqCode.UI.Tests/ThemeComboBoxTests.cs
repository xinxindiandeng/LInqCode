using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// 主题里 ComboBox 模板的命中层验收。
/// </summary>
/// <remarks>
/// 【为什么专门盯这一条】模板用一个铺满控件的透明 <see cref="ToggleButton"/> 承接点击，
/// 点它才把 <c>IsDropDownOpen</c> 置真。这个按钮自身不放内容，一旦对齐不是 Stretch
/// （主题里 ToggleButton 的默认对齐是 Left/Center），它就会被按"内容尺寸"量成 0×0，
/// 点击全部漏到下面的 Border 上——现象是**下拉框能聚焦、用 Alt+Down 能展开，鼠标怎么点都不开**。
/// 这类"属性都设对了、就是点不动"的问题在单测里只断言绑定是抓不到的，必须拿命中测试判。
/// </remarks>
public sealed class ThemeComboBoxTests
{
    [Fact]
    public void ToggleLayerCoversWholeComboBox()
    {
        RunOnSta(() =>
        {
            Application.ResourceAssembly ??= typeof(ComboBox).Assembly;

            var theme = new ResourceDictionary
            {
                Source = new Uri("/LinqCode.UI;component/Themes/BaseTheme.xaml", UriKind.Relative),
            };

            var combo = new ComboBox
            {
                Width = 126,
                Height = 28,
                ItemsSource = new[] { "C# Program", "C# Statement(s)", "C# Expression", "SQL" },
                SelectedIndex = 2,
                Style = (Style)theme["ToolbarComboBoxStyle"],
            };

            // 窗口在 App 里会设 ThemeMode（Fluent），它给没有显式样式的 ToggleButton 套上
            // "按内容对齐"的隐式样式，会把这块透明命中层压成 0×0。无窗口的单测里复现不了这个环境，
            // 所以换个能抓死的判据：模板里必须**显式**声明 Stretch（局部值存在），
            // 而不是依赖"默认就是 Stretch"——后者一旦遇到 Fluent 的隐式样式就没了。
            var templateRoot = (FrameworkElement)combo.Template!.LoadContent();
            var templateToggle = FindDescendant<ToggleButton>(templateRoot);
            Assert.NotNull(templateToggle);
            Assert.Equal(
                HorizontalAlignment.Stretch,
                templateToggle!.ReadLocalValue(FrameworkElement.HorizontalAlignmentProperty));
            Assert.Equal(
                VerticalAlignment.Stretch,
                templateToggle.ReadLocalValue(FrameworkElement.VerticalAlignmentProperty));

            combo.ApplyTemplate();
            combo.Measure(new Size(126, 28));
            combo.Arrange(new Rect(0, 0, 126, 28));
            combo.UpdateLayout();

            var toggle = FindDescendant<ToggleButton>(combo);
            Assert.NotNull(toggle);
            Assert.True(
                toggle!.ActualWidth >= 120 && toggle.ActualHeight >= 24,
                $"承接点击的 ToggleButton 只有 {toggle.ActualWidth:F0}×{toggle.ActualHeight:F0}，点击会漏到外层 Border");
        });
    }

    /// <summary>下拉展开后，列表项要能按 DisplayMemberPath 显示文本（.NET 下拉靠它显示"Auto / .NET 8.0"）。</summary>
    [Fact]
    public void RuntimeOptionsRenderDisplayLabel()
    {
        var options = Shell.QueryTabViewModel.RuntimeOptions;

        Assert.NotEmpty(options);
        Assert.Equal("Auto", options[0].DisplayLabel);
        Assert.All(options, option => Assert.False(string.IsNullOrWhiteSpace(option.DisplayLabel)));
    }

    private static T? FindDescendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                return match;
            }

            var nested = FindDescendant<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            throw new InvalidOperationException("ComboBox 模板验收失败：" + failure.Message, failure);
        }
    }
}
