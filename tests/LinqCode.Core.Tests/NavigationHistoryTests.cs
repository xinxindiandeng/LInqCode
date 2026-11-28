using LinqCode.Core.Text;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 前后导航历史的契约：连续落点去重、回退补记当前位、新导航作废前进栈。
/// </summary>
public sealed class NavigationHistoryTests
{
    [Fact]
    public void BackReturnsToPreviousPosition()
    {
        var history = new NavigationHistory();
        history.Push(10);
        history.Push(200);
        history.Push(300);

        Assert.Equal(200, history.Back(300));
        Assert.Equal(10, history.Back(200));
        Assert.Null(history.Back(10));
    }

    [Fact]
    public void ForwardReplaysAfterBack()
    {
        var history = new NavigationHistory();
        history.Push(10);
        history.Push(200);
        history.Push(300);

        _ = history.Back(300);
        _ = history.Back(200);

        Assert.True(history.CanGoForward);
        Assert.Equal(200, history.Forward(10));
        Assert.Equal(300, history.Forward(200));
        Assert.Null(history.Forward(300));
    }

    [Fact]
    public void PushClearsForwardStack()
    {
        var history = new NavigationHistory();
        history.Push(10);
        history.Push(20);
        _ = history.Back(20);
        Assert.True(history.CanGoForward);

        history.Push(99);
        Assert.False(history.CanGoForward);
    }

    [Fact]
    public void RepeatedOffsetIsRecordedOnce()
    {
        var history = new NavigationHistory();
        history.Push(50);
        history.Push(50);

        // 只有一处落点，回退应当没有目标——否则 Alt+← 看起来"点了没反应"。
        Assert.False(history.CanGoBack);
        Assert.Null(history.Back(50));
    }

    [Fact]
    public void ManualCaretMoveIsRecordedBeforeGoingBack()
    {
        var history = new NavigationHistory();
        history.Push(10);
        history.Push(200);

        // 用户手动把光标移到 500，然后按 Alt+←：应先回到 200，而不是跳过它。
        Assert.Equal(200, history.Back(500));
    }

    [Fact]
    public void NegativeOffsetIsIgnored()
    {
        var history = new NavigationHistory();
        history.Push(-1);
        Assert.False(history.CanGoBack);
    }
}
