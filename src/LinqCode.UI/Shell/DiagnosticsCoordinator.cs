using System.Windows;
using LinqCode.Abstractions.Modules;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Dialogs;

namespace LinqCode.UI.Shell;

internal sealed record DiagnosticsServices(
    IModuleManager? Modules,
    IDiagnosticsQuery? Query,
    IDiagnosticsExporter? Exporter,
    IFileDialogService? Dialogs);

/// <summary>诊断入口：先按需激活诊断模块，再打开面板；模块被禁用时仍可查看常驻捕捉的错误。</summary>
internal sealed class DiagnosticsCoordinator
{
    private readonly DiagnosticsServices _services;

    public DiagnosticsCoordinator(DiagnosticsServices services)
    {
        _services = services;
    }

    public bool IsAvailable => _services.Query is not null;

    public async Task OpenAsync()
    {
        if (_services.Query is not { } query)
        {
            return;
        }

        await ActivateAsync();
        new DiagnosticsDialog(query, _services.Exporter, _services.Dialogs)
        {
            Owner = Application.Current?.MainWindow,
        }.ShowDialog();
    }

    private async Task ActivateAsync()
    {
        if (_services.Modules is not { } modules)
        {
            return;
        }

        try
        {
            await modules.ActivateAsync(
                DiagnosticsContract.ModuleId,
                new ActivationEvent(ActivationKind.Command, DiagnosticsContract.OpenCommand),
                CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ModuleException)
        {
            // 激活失败已由 ModuleManager 上报；面板读取常驻 reporter，仍应可用。
        }
    }
}
