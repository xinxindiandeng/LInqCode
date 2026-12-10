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

        // 离屏门禁：不建主窗口、不抢单实例、不迁移用户数据，跑完按退出码结束。
        // 分流必须早于 EnsureMigrated —— 门禁不该因为「验收」去动真实用户的目录。
        if (e.Args.Contains("--shot", StringComparer.Ordinal))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = RunShotAsync(e.Args);
            return;
        }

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

    /// <summary>
    /// 离屏门禁的驱动：跑完（或抛异常）都必须自己结束进程。
    /// </summary>
    /// <remarks>
    /// <c>Shutdown(code)</c> 而不是让流程自然返回：门禁是给脚本与 CI 判读的，
    /// 退出码就是唯一可靠的结论；没有它，一次渲染失败会表现成「进程正常退出」。
    /// </remarks>
    private async Task RunShotAsync(string[] args)
    {
        var code = 1;
        try
        {
            code = await Verification.WpfShotRunner.RunAsync(args).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // 门禁自身出错时日志已经由它写过；这里只补一份，避免连目录都没建起来的情况彻底失声。
            try
            {
                File.AppendAllText(
                    Path.Combine(Environment.CurrentDirectory, "wpf-shot-crash.log"),
                    ex.ToString());
            }
            catch (IOException)
            {
            }
        }
        finally
        {
            Shutdown(code);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Dispose();
        base.OnExit(e);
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
}
