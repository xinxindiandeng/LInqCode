using Avalonia;
using Lp.Arc.Diagnostics;
using Lp.Arc.Services.Mvvm;
using Lp.Arc.Verification;

namespace Lp.Arc;

internal static class Program
{
    /// <summary>
    /// 四种启动形态：正常界面、离屏截图（<c>--shot</c>）、无界面冒烟（<c>--smoke</c>）、
    /// 更新清单校验（<c>--update-check</c>）。
    /// </summary>
    /// <remarks>
    /// 冒烟与截图放在同一个可执行文件里，是为了让它们跟界面走完全相同的组合根；
    /// 另起一个测试工程反而容易出现「测试里跑得通、界面里跑不通」。
    /// </remarks>
    [STAThread]
    public static int Main(string[] args)
    {
        // 最先装：之后任何阶段（组合根、窗口、异步回调）抛出的异常都能留下记录。
        ArcExceptionLog.Install();
        // 命令兜底接到同一份日志：RelayCommand 捕获的异常不再裸奔，也不再静默。
        RelayCommand.DefaultExecutionFailed = ex => ArcExceptionLog.Write(ex, "Command");

        if (args.Contains("--update-check", StringComparer.Ordinal))
        {
            return UpdateCheckRunner.Run(args);
        }

        if (args.Contains("--smoke", StringComparer.Ordinal))
        {
            return SmokeRunner.Run(args);
        }

        if (args.Contains("--shot", StringComparer.Ordinal))
        {
            return ShotRunner.Run(args);
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    /// <summary>IDE 预览器也会调用这里，所以保持公开且无副作用。</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
                  .UsePlatformDetect()
                  .UseArcApp()
                  .LogToTrace();
}
