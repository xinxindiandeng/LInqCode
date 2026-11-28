using System.Windows.Threading;
using LinqCode.UI.Editor;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// 缩进设置从属性到 AvaloniaEdit 的那一跳。
/// </summary>
/// <remarks>
/// 【为什么值得单独测】<c>TabSize</c> / <c>UseSpaces</c> 不在样式系统里，
/// 只能由属性回调写进 <c>TextEditorOptions</c>。这条链路断了不会报错——
/// 设置弹窗照样保存、绑定器照样通过，只是按 Tab 永远插 4 个空格。
/// 界面上的表现和「用户没改过」完全一样，只有读回真实选项才分得清。
/// </remarks>
public sealed class EditorIndentSettingsTests
{
    [Fact]
    public void DefaultsMatchSettingsJson()
    {
        RunOnSta(() =>
        {
            var editor = new CodeEditor();

            // 与 settings.json 的 EditorSettings.TabSize=4 / UseSpaces=true 一致。
            Assert.Equal(4, editor.TabSize);
            Assert.True(editor.UseSpaces);
            Assert.Equal(4, editor.EditorBox.Options.IndentationSize);
            Assert.True(editor.EditorBox.Options.ConvertTabsToSpaces);
        });
    }

    [Fact]
    public void ChangedValuesReachTheEditorOptions()
    {
        RunOnSta(() =>
        {
            var editor = new CodeEditor();

            editor.TabSize = 2;
            editor.UseSpaces = false;

            Assert.Equal(2, editor.EditorBox.Options.IndentationSize);
            Assert.False(editor.EditorBox.Options.ConvertTabsToSpaces);
        });
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-4, 1)]
    [InlineData(99, 8)]
    [InlineData(6, 6)]
    public void OutOfRangeTabSizeIsClampedBeforeReachingAvalonEdit(int requested, int expected)
    {
        RunOnSta(() =>
        {
            var editor = new CodeEditor();

            // AvaloniaEdit 对 IndentationSize <= 0 直接抛参数异常；settings.json 可以手改，这里必须兜住。
            editor.TabSize = requested;

            Assert.Equal(expected, editor.EditorBox.Options.IndentationSize);
        });
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                // 控件构造要用到 Dispatcher；线程退出前把排队的工作跑完，避免跨线程残留。
                action();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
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
            throw new InvalidOperationException("编辑器缩进设置验证失败：" + failure.Message, failure);
        }
    }
}
