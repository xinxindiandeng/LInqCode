using LinqCode.Platform.Abstractions;

namespace LinqCode.Platform.Windows;

public sealed class WindowsPlatformServices : IPlatformServices
{
    public WindowsPlatformServices(IFileDialogService fileDialogs, IAppPaths? paths = null)
    {
        FileDialogs = fileDialogs;
        Paths = paths ?? new WindowsAppPaths();
        Passwords = new DpapiPasswordStore(Path.Combine(Paths.LocalAppData, "secrets"));
        SingleInstance = new MutexSingleInstance();
        Theme = new WindowsThemeService();
    }

    public PlatformKind Kind => PlatformKind.Windows;

    public PlatformCapabilities Capabilities =>
        PlatformCapabilities.SecureStorage |
        PlatformCapabilities.SystemTheme |
        PlatformCapabilities.SingleInstance |
        PlatformCapabilities.FileAssociation;

    public IAppPaths Paths { get; }

    public IPasswordStore Passwords { get; }

    public ISingleInstance SingleInstance { get; }

    public IThemeService Theme { get; }

    public IFileDialogService FileDialogs { get; }
}
