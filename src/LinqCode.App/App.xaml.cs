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
    private ILoggerFactory? _loggerFactory;
    private IErrorReporter? _reporter;
    private IPlatformServices? _platform;
    private AppComposition? _composition;
    private Win32TrayIcon? _trayIcon;
    private string? _rollbackVersion;

    protected override void OnStartup(StartupEventArgs e)
    {
        // 虚拟显示器/RDP 环境下 D3D 合成可能不上屏，可用环境变量强制软件渲染。
        if (Environment.GetEnvironmentVariable("LINQCODE_SOFTWARE_RENDER") is "1" or "true")
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        }

        System.Runtime.ProfileOptimization.StartProfile("LinqCode.startup");

        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        // 品牌改名：把旧 %APPDATA%\Lp、%LOCALAPPDATA%\Lp 迁到新目录，必须在解析任何路径前完成。
        Core.Storage.AppDataMigration.EnsureMigrated();

        // 更新暂存：指针指向新版本时先由当前版本把关，连续两次起不来就回退（见 UpdateStartupGuard）。
        var updateOptions = UpdateOptions.Load(AppContext.BaseDirectory, out _);
        var updateStartup = UpdateStartupGuard.TryRunStagedVersion(updateOptions.InstallRoot);
        if (updateStartup.Outcome == StartupRollbackOutcome.Launched)
        {
            Shutdown(0);
            return;
        }

        _rollbackVersion = updateStartup.FailedVersion
            ?? UpdateStartupGuard.ConsumeRollbackNotice(updateOptions.InstallRoot);

        var paths = new WindowsAppPaths();
        paths.EnsureCreated();

        var settingsStore = new SettingsStore(Path.Combine(paths.RoamingAppData, "settings.json"));
        var settings = settingsStore.Load();
        var theme = ThemeManager.Resolve(settings.Ui.Theme);
        ThemeManager.Apply(theme, updateWindows: false);

        _loggerFactory = LoggerFactory.Create(builder => builder
            .SetMinimumLevel(LogLevel.Information)
            .AddProvider(new RedactingLoggerProvider(
                new JsonLinesFileLoggerProvider(Path.Combine(paths.LogDirectory, "app.log")))));

        _reporter = new ErrorReporter(
            _loggerFactory.CreateLogger<ErrorReporter>(),
            [
                new JsonLinesErrorSink(
                    Path.Combine(paths.LogDirectory, "errors.jsonl"),
                    _loggerFactory.CreateLogger<JsonLinesErrorSink>()),
            ]);
        CrashGuard.Install(_reporter, _loggerFactory.CreateLogger("Crash"));
        // 未注册 onError 的 AsyncRelayCommand 默认走这里：命令异常至少进错误日志，不再只留 Debug 输出。
        AsyncCommandErrorSink.Reporter = _reporter;

        var culture = settings.Ui.Culture;
        var localizer = Localizer.Create(
            string.IsNullOrEmpty(culture) ? CultureInfo.CurrentUICulture : CultureInfo.GetCultureInfo(culture));
        LocalizationHub.Current = localizer;
        var localizationLogger = _loggerFactory.CreateLogger("Localization");
        localizer.FallbackUsed += (_, fallback) => localizationLogger.LogWarning(
            "本地化键 {Key} 在 {Culture} 中缺失，已回退英文",
            fallback.Key,
            fallback.Culture.Name);

        _platform = new WindowsPlatformServices(new WpfFileDialogService(), paths);
        if (!_platform.SingleInstance.TryAcquire())
        {
            // 作为“打开方式”启动时，参数要送到已运行实例，不能只弹一句“已经在运行”。
            if (!_platform.SingleInstance.TryNotifyPrimary(e.Args))
            {
                MessageBox.Show(
                    localizer.Format("Error.AlreadyRunning", localizer["App.Title"]),
                    localizer["App.Title"],
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            Shutdown(0);
            return;
        }

        _platform.SingleInstance.Activated += OnSingleInstanceActivated;

        var composition = CompositionRoot.Build(new CompositionRequest
        {
            Paths = paths,
            SettingsStore = settingsStore,
            Settings = settings,
            Theme = theme,
            Localizer = localizer,
            LoggerFactory = _loggerFactory,
            Reporter = _reporter,
            Platform = _platform,
        });
        _composition = composition;

        var window = composition.Window;
        MainWindow = window;
        window.BeforeCloseAsync = DisposeCompositionAsync;
        window.ContentRendered += OnWindowReady;
        window.Show();
        InitializeTray(window, localizer);

        if (e.Args.Length > 0 && File.Exists(e.Args[0]))
        {
            composition.ViewModel.OpenFile(Path.GetFullPath(e.Args[0]));
        }

        // 首帧之后再跑恢复/插件/模块：启动期只保留窗口与主题所需的最小同步工作。
        void OnWindowReady(object? sender, EventArgs args)
        {
            window.ContentRendered -= OnWindowReady;
            // 首帧到了才叫「可交互」：启动守卫据此判定新版本启动成功。
            UpdateStartupGuard.MarkInteractive();
            if (_rollbackVersion is { Length: > 0 } rolledBack)
            {
                MessageBox.Show(
                    localizer.Format("Status.UpdateRolledBack", rolledBack),
                    localizer["App.Title"],
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            _ = SafeFireAndForgetAsync(composition.ViewModel.InitializeConnectionsAsync, "Connections");
            _ = SafeFireAndForgetAsync(composition.ViewModel.RestoreRecoveryAsync, "RecoveryRestore");
            _ = SafeFireAndForgetAsync(
                () => composition.StartBackgroundAsync(CancellationToken.None),
                "Startup");
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Dispose();
        base.OnExit(e);
    }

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

    public void Dispose()
    {
        _trayIcon?.Dispose();
        _composition?.Dispose();
        _platform?.SingleInstance.Dispose();
        (_reporter as IDisposable)?.Dispose();
        _loggerFactory?.Dispose();
        GC.SuppressFinalize(this);
    }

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
