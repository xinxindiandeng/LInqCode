using System.ComponentModel;
using System.Globalization;
using System.IO;
using LinqCode.Abstractions.Database;
using LinqCode.Abstractions.Updates;
using LinqCode.Arc.Services.Ai;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Explorer;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Instructions;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Arc.Services.Settings;
using LinqCode.Core.Results;
using LinqCode.Core.Settings;

namespace LinqCode.Arc.Shell;

public sealed partial class ShellViewModel : ObservableObject
{
    // 命令与开关：样例/我的脚本、结果面板、字号、GC、AI 面板。都是 XAML 直接绑定的属性。
    /// <summary>左侧下半区显示「示例」还是「我的脚本」。</summary>
    public bool IsSamples
    {
        get => _isSamples;
        set
        {
            if (!SetProperty(ref _isSamples, value))
            {
                return;
            }

            RaisePropertyChanged(nameof(IsMyScripts));
            RaisePropertyChanged(nameof(ShowScriptsEmpty));
        }
    }

    public bool IsMyScripts => !IsSamples;

    /// <summary>本机是否装了 ILSpy；没有时「在 ILSpy 中查看」置灰。</summary>
    public bool IsILSpyAvailable => LinqCode.Core.Tools.ILSpyLocator.Find() is not null;

    /// <summary>菜单「导航 / 视图」里的「我的脚本」：切页签并把资源管理器叫回来。</summary>
    public RelayCommand ShowMyScriptsCommand { get; }

    /// <summary>菜单「导航 / 视图」里的「示例」。</summary>
    public RelayCommand ShowSamplesCommand { get; }

    /// <summary>Ctrl+R / 菜单「视图 → 结果面板」。</summary>
    public RelayCommand ToggleResultsCommand { get; }

    /// <summary>「视图 → 字体大小」：增大 / 减小 / 重置（13）。</summary>
    public RelayCommand IncreaseFontSizeCommand { get; }

    public RelayCommand DecreaseFontSizeCommand { get; }

    public RelayCommand ResetFontSizeCommand { get; }

    /// <summary>脚本 → 触发 GC：连续执行查询后回收不再引用的编译产物。</summary>
    public RelayCommand TriggerGcCommand { get; }

    /// <summary>菜单「AI → 助手」：把输出面板切到 AI 页。</summary>
    public RelayCommand ShowAiPanelCommand { get; }
}
