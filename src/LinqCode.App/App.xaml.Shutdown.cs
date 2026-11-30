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
    // 退出：释放组合根（顺序反于构建）与最终异常兜底。
    /// <summary>关闭前释放容器：AI/MCP 只有 DisposeAsync，必须走异步路径。</summary>
    private async Task DisposeCompositionAsync()
    {
        if (_composition is not { } composition)
        {
            return;
        }

        _composition = null;
        await composition.DisposeAsync().ConfigureAwait(true);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var message = UnhandledExceptionBoundary.Report(_reporter, e.Exception);
        MessageBox.Show(
            message,
            "LinqCode",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
