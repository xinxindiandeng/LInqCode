using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Platform;
using LinqCode.Arc.Services;
using LinqCode.Arc.Services.Platform;
using LinqCode.Arc.Services.Settings;
using LinqCode.Arc.Shell;
using LinqCode.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace LinqCode.Arc;

/// <summary>应用入口：装配服务层容器，再把主窗口接到壳层视图模型上。</summary>
public partial class App : Application
{
    private ServiceProvider? _services;

    /// <summary>启动守卫回滚后的版本号；由 <see cref="Program"/> 写入，开窗后提示一次。</summary>
    internal static string? RollbackNotice { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 设置先于窗口读：语言决定本地化资源，主题决定首帧颜色。
            // 文件落在 Arc 自己的漫游目录，和 WPF 版的 settings.json 互不覆盖。
            var initialDark = false;
            ShellViewModel? shell = null;
            var platform = new ArcPlatformServices(() => shell?.Settings.IsDarkTheme ?? initialDark);
            var settingsStore = new ArcSettingsStore(
                Path.Combine(platform.Paths.RoamingAppData, "arc", "settings.json"));
            // 用户片段与设置同目录：便携/漫游策略保持一致，卸载时一起清。
            LinqCode.Abstractions.Snippets.UserSnippetStore.FilePath =
                Path.Combine(platform.Paths.RoamingAppData, "arc", "snippets.json");
            var preferences = settingsStore.Load();
            var preferencesSession = new ArcPreferencesSession(settingsStore, preferences);

            var systemDark = PlatformSettings?.GetColorValues().ThemeVariant == Avalonia.Platform.PlatformThemeVariant.Dark;
            initialDark = preferences.Theme switch
            {
                "dark" => true,
                "light" => false,
                _ => systemDark,
            };

            // 与 WPF 版同一条本地化资源：菜单、对话框都从 ILocalizer 取词，
            // 缺键时回退英文（AC-LOC-02），不会在界面上露出资源键名以外的占位。
            ArcLocalizationHub.Current = Localizer.Create(ResolveCulture(preferences.Culture));

            _services = ArcComposition.Create(new ArcStartupOptions
            {
                Platform = platform,
                UseProcessIsolation = preferences.ProcessIsolation,
                SoftCancelMs = preferences.SoftCancelMs,
                HardCancelMs = preferences.HardCancelMs,
                MaxRows = preferences.MaxRows,
                MaxDepth = preferences.MaxDepth,
                MaxStringLength = preferences.MaxStringLength,
                RecentLimit = preferences.RecentLimit,
                // 服务层不认识 Dispatcher：界面在这里把「切回界面线程」的能力注入进去。
                Post = action =>
                {
                    if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
                    {
                        action();
                    }
                    else
                    {
                        Avalonia.Threading.Dispatcher.UIThread.Post(action);
                    }
                },
                Clipboard = new AvaloniaClipboardBackend(),
                // 进程插件申请权限时要当面征询：不给入口宿主会直接拒绝，插件就永远激活不了。
                PermissionPrompt = new Dialogs.PluginPermissionPrompt(),
                IsDarkMode = () => shell?.Settings.IsDarkTheme ?? initialDark,
            });

            var documents = _services.GetRequiredService<Services.Documents.ArcDocumentHost>();
            shell = new ShellViewModel(
                documents,
                _services.GetRequiredService<Services.Plugins.ArcPluginService>(),
                _services.GetRequiredService<Services.Explorer.ArcExplorerService>(),
                preferencesSession,
                _services.GetRequiredService<Services.Connections.ArcConnectionService>(),
                _services.GetRequiredService<Services.Connections.ArcSchemaService>(),
                _services.GetRequiredService<Services.Ai.ArcAiAssistantService>(),
                _services.GetRequiredService<Services.Instructions.ArcInstructionService>(),
                _services.GetRequiredService<LinqCode.Abstractions.Database.ITableDataService>(),
                _services.GetRequiredService<LinqCode.Abstractions.Updates.IUpdateService>());

            shell.ApplyPreferences(preferences, initialDark);

            if (RollbackNotice is { Length: > 0 } rolledBack)
            {
                shell.UpdateNotice = ArcLocalizationHub.Current?.Format("Status.UpdateRolledBack", rolledBack);
            }

            // 启动检查更新：fire-and-forget，不阻塞开窗；关闭该选项或失败都静默。
            if (preferences.CheckOnStart)
            {
                _ = shell.CheckUpdatesOnStartAsync();
            }

            // 脚本列表按需扫描（构造期不读盘），首次打开窗口时列一次。
            shell.Explorer.Reload();

            // 命令行带文件路径（含「打开方式」）时直接开成标签。
            if (desktop.Args?.FirstOrDefault(File.Exists) is { } startupFile)
            {
                try
                {
                    shell.Documents.OpenFile(startupFile);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    // 启动期打不开就保持默认文档；详细错误等接入日志后再报。
                }
            }

            var window = new MainWindow { DataContext = shell };
            // 首帧（Opened）之后才算可交互：启动守卫据此判定新版本启动成功。
            window.Opened += (_, _) => LinqCode.Runtime.Updates.UpdateStartupGuard.MarkInteractive();

            // 「跟随系统」时监听系统配色变化；显式选明/暗则忽略。
            if (preferences.Theme == "system" && PlatformSettings is { } platformSettings)
            {
                var shellForTheme = shell;
                platformSettings.ColorValuesChanged += (_, _) =>
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                        shellForTheme.ApplySystemTheme(
                            PlatformSettings?.GetColorValues().ThemeVariant == Avalonia.Platform.PlatformThemeVariant.Dark));
            }

            // 关窗时释放所有文档的宿主会话：每个标签各有一个进程内会话，都会持有编译出来的程序集。
            // 这里不等待：Close 已经是最后一步，阻塞界面线程等 Dispose 只会让窗口卡住。
            // 脏文档确认会先 Cancel 一次关闭，此时不能释放会话（用户可能还在继续编辑）。
            window.Closing += (_, args) =>
            {
                if (args.Cancel)
                {
                    return;
                }

                // 设置写盘是防抖的：退出前必须收割最后一次改动，否则拖完字号立刻关窗会丢配置。
                preferencesSession.Flush();

                documents.DisposeAllAsync().ContinueWith(
                    task => _ = task.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted,
                    TaskScheduler.Default);
            };

            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, _) =>
            {
                // 与关窗路径双保险：某些退出方式不经过 Closing，这里再收割一次设置并释放防抖定时器。
                preferencesSession.Dispose();

                // 进程隔离模式下每个标签各有一个 LinqCode.Host 子进程：不等到释放完成就退出，
                // 这些子进程会变成孤儿（任务管理器里留一片 LinqCode.Host.exe）。
                // 这里做有界等待（最多 3 秒）：已经要退出，短暂卡住界面没有副作用。
                // AI/MCP 只实现 IAsyncDisposable：同步 Dispose 会抛异常。
                if (_services is { } services)
                {
                    _services = null;
                    try
                    {
                        Task.Run(async () =>
                            {
                                await documents.DisposeAllAsync().ConfigureAwait(false);
                                await services.DisposeAsync().ConfigureAwait(false);
                            })
                            .Wait(TimeSpan.FromSeconds(3));
                    }
                    catch (AggregateException)
                    {
                        // 退出阶段的释放失败没有补救动作，吞掉即可（不吞会变成未观察异常）。
                    }
                }
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>语言配置可能被手改成不存在的文化名：回退到系统 UI 文化，不让启动因此失败。</summary>
    private static CultureInfo ResolveCulture(string? culture)
    {
        if (!string.IsNullOrWhiteSpace(culture))
        {
            try
            {
                return CultureInfo.GetCultureInfo(culture);
            }
            catch (CultureNotFoundException)
            {
                // 回退到系统文化。
            }
        }

        return CultureInfo.CurrentUICulture;
    }
}
