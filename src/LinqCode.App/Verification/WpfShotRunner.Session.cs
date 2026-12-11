using System.Globalization;
using System.IO;
using System.Windows;
using LinqCode.Abstractions.Results;
using LinqCode.App.Composition;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Diagnostics.ErrorReporting.Sinks;
using LinqCode.Diagnostics.Logging;
using LinqCode.Diagnostics.Redaction;
using LinqCode.Localization;
using LinqCode.Platform.Windows;
using LinqCode.Runtime.Settings;
using LinqCode.UI.Localization;
using LinqCode.UI.Mvvm;
using LinqCode.UI.Services;
using LinqCode.UI.Themes;
using Microsoft.Extensions.Logging;

namespace LinqCode.App.Verification;

internal static partial class WpfShotRunner
{
    /// <summary>一轮门禁的共享状态：组合根、日志、输出目录。</summary>
    /// <remarks>
    /// 数据根是临时目录，且设置/连接都不复用用户的 —— 门禁跑完即删，
    /// 不能因为「验收」在用户配置里留下痕迹。
    /// </remarks>
    private sealed partial class ShotSession : IDisposable
    {
        // 一次序列化选项复用：CA1869 明确禁止每写完一个文件就 new 一个。
        private static readonly System.Text.Json.JsonSerializerOptions EvidenceJson = new() { WriteIndented = true };

        private readonly AppComposition _composition;
        private readonly IErrorReporter _reporter;
        private readonly ILoggerFactory _loggerFactory;
        private readonly string _directory;
        private readonly Action<string> _note;

        private ShotSession(
            AppComposition composition,
            IErrorReporter reporter,
            ILoggerFactory loggerFactory,
            string directory,
            Action<string> note)
        {
            _composition = composition;
            _reporter = reporter;
            _loggerFactory = loggerFactory;
            _directory = directory;
            _note = note;
        }

        /// <summary>按真实启动流程建组合根，只把路径换成隔离根、跳过单实例与托盘。</summary>
        public static ShotSession Create(string directory, string dataRoot, Action<string> note)
        {
            var paths = new ShotAppPaths(dataRoot);
            paths.EnsureCreated();

            var settingsStore = new SettingsStore(Path.Combine(paths.RoamingAppData, "settings.json"));
            var settings = settingsStore.Load();
            var theme = ThemeManager.Resolve(settings.Ui.Theme);
            ThemeManager.Apply(theme, updateWindows: false);

            var loggerFactory = LoggerFactory.Create(builder => builder
                .SetMinimumLevel(LogLevel.Information)
                .AddProvider(new RedactingLoggerProvider(
                    new JsonLinesFileLoggerProvider(Path.Combine(paths.LogDirectory, "wpf-shot.log.jsonl")))));

            var reporter = new ErrorReporter(
                loggerFactory.CreateLogger<ErrorReporter>(),
                [
                    // 落输出目录而不是隔离数据根：门禁结束会删数据根，
                    // 而「为什么卡住」恰恰要靠这份记录回答。
                    new JsonLinesErrorSink(
                        Path.Combine(directory, "wpf-errors.jsonl"),
                        loggerFactory.CreateLogger<JsonLinesErrorSink>()),
                ]);

            // 命令异常必须有人接：AsyncRelayCommand 未注册 onError 时会把异常吞掉，
            // 门禁就只剩「卡住了，但没人知道为什么」。
            AsyncCommandErrorSink.Reporter = reporter;

            var localizer = Localizer.Create(CultureInfo.CurrentUICulture);
            LocalizationHub.Current = localizer;

            // 单实例锁刻意不抢：门禁与用户正在运行的界面并存是正常情况。
            var platform = new WindowsPlatformServices(new WpfFileDialogService(), paths);

            var composition = CompositionRoot.Build(new CompositionRequest
            {
                Paths = paths,
                SettingsStore = settingsStore,
                Settings = settings,
                Theme = theme,
                Localizer = localizer,
                LoggerFactory = loggerFactory,
                Reporter = reporter,
                Platform = platform,
                // 结构化的网格 + 纯文本：WebView2 挂掉时也有可读的降级文本，
                // 截图不会因为一条渲染链断掉就变成白纸。
                ResultsFormat = FormatOptions.Default with
                {
                    IsDarkTheme = ThemeManager.IsDark,
                    MaxDepth = settings.Results.MaxDepth,
                    MaxStringLength = settings.Results.MaxStringLength,
                    MaxRows = settings.Results.MaxRows,
                    EmitPlainText = true,
                    EmitGridPayload = true,
                },
            });

            note($"composition ready: data={dataRoot}");

            // 【为什么必须 Show】ResultsView 只在 IsLoaded 之后才初始化控件与绑定；
            // 只做 Measure/Arrange 时 Loaded 永不触发，截出来的结果区必然是空白（实测就是全白）。
            // 窗口移到屏幕外、不显示在任务栏、不激活：用户看不到也点不到，但 HWND 是真的。
            // （截图模式另外用 LINQCODE_SHOT_NO_WEBVIEW 关掉 WebView2，见 WpfShotRunner.RunAsync。）
            ShowOffscreen(composition.Window);
            note("window shown offscreen");

            return new ShotSession(composition, reporter, loggerFactory, directory, note);
        }

        /// <summary>把窗口摆到屏幕外：有句柄、能布局，但不占用户的桌面。</summary>
        private static void ShowOffscreen(Window window)
        {
            var onScreen = Environment.GetEnvironmentVariable("LINQCODE_SHOT_ONSCREEN") is "1";
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.ShowInTaskbar = false;
            // 负坐标在 Win32 上就是「屏幕外」：窗口仍然可见（WebView2 需要可见状态才会绘制），
            // 但不会出现在任何显示器的工作区里。--on-screen 仅供排查「是不是屏幕外导致的」。
            window.Left = onScreen ? 40 : -32000;
            window.Top = onScreen ? 40 : -32000;
            window.Show();
        }

        public void Dispose()
        {
            _composition.Dispose();
            (_reporter as IDisposable)?.Dispose();
            _loggerFactory.Dispose();
        }
    }
}
