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
    // 托盘：图标提取、菜单初始化、从托盘恢复主窗口。
    // ------------------------------------------------------------------ 托盘

    /// <summary>
    /// 托盘：常驻图标，单击恢复窗口，右键菜单「显示窗口 / 退出」。
    /// 最小化即藏进托盘（StateChanged → Hide），符合「缩小后只保留托盘」的交互约定。
    /// 用 Win32 托盘（<see cref="Win32TrayIcon"/>），不引 WinForms——它与 app.manifest
    /// 的 DPI 配置冲突，还会造成类型二义性。
    /// </summary>
    private void InitializeTray(Window window, ILocalizer localizer)
    {
        var tray = new Win32TrayIcon(
            localizer["App.Title"],
            [localizer["Tray.Show"], localizer["Tray.Exit"]],
            ExtractAppIcon());
        _trayIcon = tray;
        tray.RestoreRequested += RestoreFromTray;
        tray.MenuItemSelected += index =>
        {
            switch (index)
            {
                case 0:
                    RestoreFromTray();
                    break;
                case 1:
                    MainWindow?.Close();
                    break;
            }
        };

        window.StateChanged += (_, _) =>
        {
            if (window.WindowState == WindowState.Minimized)
            {
                window.Hide(); // 缩小 = 藏进托盘：任务栏按钮消失，托盘图标保留
            }
        };
    }

    /// <summary>取应用图标（app.ico）的 32×32 句柄给托盘用。</summary>
    private static IntPtr ExtractAppIcon()
    {
        if (Win32TrayIcon.ExtractIcons(Environment.ProcessPath, 0, out var largeIcons, out _, 1) > 0
            && largeIcons[0] != IntPtr.Zero)
        {
            return largeIcons[0];
        }

        return IntPtr.Zero; // 托盘允许无图标：只剩气泡位置，右键菜单仍然可用
    }

    private void RestoreFromTray()
    {
        if (MainWindow is not { } window)
        {
            return;
        }

        window.Show();
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
    }
}
