using System.ComponentModel;
using System.Windows;

namespace LinqCode.UI.Shell;

// 关闭流程：先取消关闭 → 视图模型收尾 → 宿主钩子 → 排到下一轮 Dispatcher 真正 Close（当场 Close 会撞 VerifyNotClosing）。
public partial class MainWindow
{

    private bool _shutdownStarted;
    private bool _shutdownCompleted;

    /// <summary>视图模型收尾之后、窗口销毁之前的异步释放钩子，由宿主组合根接管（LinqCode.UI 不引用 LinqCode.App）。</summary>
    public Func<Task>? BeforeCloseAsync { get; set; }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (_shutdownCompleted)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        if (_shutdownStarted)
        {
            // 关闭流程已在进行：再次点击关闭只忽略，避免并发执行 ShutdownAsync 和重复 Close。
            return;
        }

        _shutdownStarted = true;
        if (DataContext is MainViewModel viewModel)
        {
            try
            {
                await viewModel.ShutdownAsync();
            }
            catch (Exception)
            {
                // 关闭流程不能因为恢复快照/调试会话失败而卡住窗口。
            }
        }

        if (BeforeCloseAsync is { } beforeClose)
        {
            try
            {
                await beforeClose();
            }
            catch (Exception)
            {
                // 释放失败不阻止退出；进程结束会回收剩余资源。
            }
        }

        // 当前 OnClosing 还没返回时直接 Close 会触发 VerifyNotClosing，排到下一轮 Dispatcher 再关。
        _ = Dispatcher.InvokeAsync(() =>
        {
            _shutdownCompleted = true;
            Close();
        });
    }
}