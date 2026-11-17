using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Lp.App.Composition;
using Lp.Diagnostics.ErrorReporting;
using Lp.Diagnostics.ErrorReporting.Sinks;
using Lp.Diagnostics.Logging;
using Lp.Diagnostics.Redaction;
using Lp.Localization;
using Lp.Platform.Abstractions;
using Lp.Platform.Windows;
using Lp.Runtime.Settings;
using Lp.UI.Localization;
using Lp.UI.Mvvm;
using Lp.UI.Services;
using Lp.UI.Themes;
using Microsoft.Extensions.Logging;

namespace Lp.App;

public partial class App : Application, IDisposable
{
    private ILoggerFactory? _loggerFactory;
    private IErrorReporter? _reporter;
    private IPlatformServices? _platform;
    private AppComposition? _composition;

    protected override void OnStartup(StartupEventArgs e)
    {
        // 虚拟显示器/RDP 环境下 D3D 合成可能不上屏，可用环境变量强制软件渲染。
        if (Environment.GetEnvironmentVariable("LP_SOFTWARE_RENDER") is "1" or "true")
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        }

        System.Runtime.ProfileOptimization.StartProfile("Lp.startup");

        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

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

        if (e.Args.Length > 0 && File.Exists(e.Args[0]))
        {
            composition.ViewModel.OpenFile(Path.GetFullPath(e.Args[0]));
        }

        // 首帧之后再跑恢复/插件/模块：启动期只保留窗口与主题所需的最小同步工作。
        void OnWindowReady(object? sender, EventArgs args)
        {
            window.ContentRendered -= OnWindowReady;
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

    public void Dispose()
    {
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
            "Lp",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
