using System.Diagnostics;
using System.IO;
using System.Windows;
using LinqCode.Abstractions.Execution;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Dialogs;

namespace LinqCode.UI.Shell;

internal sealed record TabDocumentServices(
    IQueryFileService Files,
    IFileDialogService Dialogs,
    ILocalizer Localizer,
    IErrorReporter Reporter);

/// <summary>文件打开 / 保存 / 重命名 / 定位等与磁盘交互的命令。</summary>
internal sealed partial class QueryFileCoordinator
{
    private readonly TabDocumentCoordinator _tabs;
    private readonly ITabDocumentHost _host;
    private readonly TabDocumentServices _services;

    public QueryFileCoordinator(
        TabDocumentCoordinator tabs,
        ITabDocumentHost host,
        TabDocumentServices services)
    {
        _tabs = tabs;
        _host = host;
        _services = services;
    }
}
