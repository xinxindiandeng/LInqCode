using LinqCode.Platform.Abstractions;

namespace LinqCode.Platform.Windows;

public sealed class WindowsAppPaths : IAppPaths
{
    public string RoamingAppData { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LinqCode");

    public string LocalAppData { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LinqCode");

    public string Temp { get; } = Path.Combine(Path.GetTempPath(), "LinqCode");

    public string RecoveryDirectory => Path.Combine(LocalAppData, "Recovery");

    public string CompileCacheDirectory => Path.Combine(LocalAppData, "Cache", "compile");

    public string LogDirectory => Path.Combine(LocalAppData, "Logs");

    public void EnsureCreated()
    {
        Directory.CreateDirectory(RoamingAppData);
        Directory.CreateDirectory(LocalAppData);
        Directory.CreateDirectory(Temp);
        Directory.CreateDirectory(RecoveryDirectory);
        Directory.CreateDirectory(CompileCacheDirectory);
        Directory.CreateDirectory(LogDirectory);
    }
}
