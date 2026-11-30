using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
// UseWindowsForms 的隐式全局 using 让 Application 有二义性，显式指向 WPF 版。
using Application = System.Windows.Application;
using LinqCode.App.Composition;
using LinqCode.Core.Updates;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Diagnostics.ErrorReporting.Sinks;
using LinqCode.Diagnostics.Logging;
using LinqCode.Diagnostics.Redaction;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.Platform.Windows;
using LinqCode.Runtime.Settings;
using LinqCode.Runtime.Updates;
using LinqCode.UI.Localization;
using LinqCode.UI.Mvvm;
using LinqCode.UI.Services;
using LinqCode.UI.Themes;
using Microsoft.Extensions.Logging;

namespace LinqCode.App;

public partial class App : Application, IDisposable
{
    // 生命周期辅助：单实例激活转发、带作用域名的 fire-and-forget（失败只上报不抛出）。
    /// <summary>第二个实例转发来参数时，在主实例里打开文件并把窗口拉到前台。</summary>
    private void OnSingleInstanceActivated(object? sender, SingleInstanceActivationEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_composition?.ViewModel is { } viewModel)
            {
                var path = e.Arguments.FirstOrDefault(File.Exists);
                if (path is not null)
                {
                    viewModel.OpenFile(Path.GetFullPath(path));
                }
            }

            if (MainWindow is { } window)
            {
                if (window.WindowState == WindowState.Minimized)
                {
                    window.WindowState = WindowState.Normal;
                }

                window.Activate();
            }
        });
    }

    /// <summary>启动期后台任务兜底：异常进上报，不落成未观察任务。</summary>
    private async Task SafeFireAndForgetAsync(Func<Task> operation, string scope)
    {
        try
        {
            await operation().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _reporter?.Report(ex, new ErrorContext
            {
                Source = ErrorSource.Application,
                ComponentId = scope,
                Operation = scope,
            });
        }
    }
}
