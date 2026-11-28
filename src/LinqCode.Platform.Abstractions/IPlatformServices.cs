namespace LinqCode.Platform.Abstractions;

public enum PlatformKind
{
    Unknown,
    Windows,
    MacOS,
    Linux,
}

[Flags]
public enum PlatformCapabilities
{
    None = 0,
    SecureStorage = 1 << 0,
    WebView = 1 << 1,
    SystemTheme = 1 << 2,
    SingleInstance = 1 << 3,
    FileAssociation = 1 << 4,
    TrayIcon = 1 << 5,
}

public interface IAppPaths
{
    string RoamingAppData { get; }

    string LocalAppData { get; }

    string Temp { get; }

    string RecoveryDirectory { get; }

    string CompileCacheDirectory { get; }

    string LogDirectory { get; }

    void EnsureCreated();
}

/// <summary>凭据存储。业务代码不得直接调用 DPAPI / Keychain。</summary>
public interface IPasswordStore : LinqCode.Abstractions.Connections.ISecretStore
{
}

public sealed class SingleInstanceActivationEventArgs : EventArgs
{
    public SingleInstanceActivationEventArgs(IReadOnlyList<string> arguments) => Arguments = arguments;

    public IReadOnlyList<string> Arguments { get; }
}

public interface ISingleInstance : IDisposable
{
    bool IsPrimary { get; }

    bool TryAcquire();

    /// <summary>主实例收到后来者转发的启动参数（仅在主实例触发）。</summary>
    event EventHandler<SingleInstanceActivationEventArgs>? Activated;

    /// <summary>非主实例把启动参数交给已运行的主实例；返回是否送达。</summary>
    bool TryNotifyPrimary(IReadOnlyList<string> arguments);
}

public interface IThemeService
{
    bool IsDarkMode { get; }
}

public interface IFileDialogService
{
    string? PickOpenFile(string title, string filter);

    string? PickSaveFile(string title, string filter, string? suggestedFileName);
}

public interface IPlatformServices
{
    PlatformKind Kind { get; }

    PlatformCapabilities Capabilities { get; }

    IAppPaths Paths { get; }

    IPasswordStore Passwords { get; }

    ISingleInstance SingleInstance { get; }

    IThemeService Theme { get; }

    IFileDialogService FileDialogs { get; }
}
