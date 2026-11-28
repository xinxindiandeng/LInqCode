using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;

namespace LinqCode.UI.Shell;

/// <summary>工具栏二级菜单中的一项工具：标题来自本地化资源，命令负责启动独立程序。</summary>
public sealed record ToolMenuItem(string Title, ICommand Command);

/// <summary>独立工具程序。新增助手时在这里登记一项，工具栏二级菜单会自动出现。</summary>
internal sealed record ExternalTool(string Id, string TitleKey, string ExecutableName);

internal static class ExternalToolCatalog
{
    public const string InstructionAssistantId = "InstructionAssistant";

    public static ExternalTool InstructionAssistant { get; } =
        new(InstructionAssistantId, "Menu.Tools.InstructionAssistant", "LinqCode.InstructionAssistant.exe");

    public static IReadOnlyList<ExternalTool> All { get; } = [InstructionAssistant];
}

internal sealed record ToolLaunchServices(ILocalizer Localizer, IErrorReporter Reporter);

/// <summary>定位并启动 tools 目录下的独立程序，不把工具程序集加载进主进程。</summary>
internal sealed class ExternalToolLauncher
{
    private readonly IShellCommandHost _host;
    private readonly ToolLaunchServices _services;

    public ExternalToolLauncher(IShellCommandHost host, ToolLaunchServices services)
    {
        _host = host;
        _services = services;
    }

    public void Launch(ExternalTool tool)
    {
        var title = _services.Localizer[tool.TitleKey];
        var path = FindExecutable(tool.ExecutableName);
        if (path is null)
        {
            _host.StatusText = _services.Localizer.Format("Tool.LaunchFailed", title);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            _host.StatusText = _services.Localizer.Format("Tool.Launched", title);
        }
        catch (Exception ex)
        {
            _services.Reporter.Report(ex, "ToolLaunch");
            _host.StatusText = _services.Localizer.Format("Tool.LaunchFailed", title);
        }
    }

    /// <summary>查找顺序：发布布局 tools/&lt;程序&gt;/、同目录、开发时的 artifacts 布局。</summary>
    internal static string? FindExecutable(string executableName)
    {
        foreach (var candidate in CandidatePaths(executableName))
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static IEnumerable<string> CandidatePaths(string executableName)
    {
        var baseDirectory = AppContext.BaseDirectory;
        var toolFolder = Path.GetFileNameWithoutExtension(executableName);
        yield return Path.Combine(baseDirectory, "tools", toolFolder, executableName);
        yield return Path.Combine(baseDirectory, executableName);

        // 开发布局：artifacts/bin/LinqCode.App/<配置>/ → artifacts/bin/<工具项目>/<配置>/
        var artifactsRoot = Path.GetFullPath(Path.Combine(baseDirectory, "..", ".."));
        var configuration = new DirectoryInfo(baseDirectory).Name;
        yield return Path.Combine(artifactsRoot, toolFolder, configuration, executableName);
    }
}
