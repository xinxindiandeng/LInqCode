using Lp.Runtime.Settings;
using Lp.UI.Dialogs;

namespace Lp.App.Composition;

/// <summary>持有当前设置快照，并把 UI 偏好写回 settings.json；其余字段保持原值。</summary>
public sealed class AppSettingsSession
{
    private readonly SettingsStore _store;

    public AppSettingsSession(SettingsStore store, AppSettings settings, string theme)
    {
        _store = store;
        Current = settings;
        Theme = theme;
    }

    public AppSettings Current { get; private set; }

    public string Theme { get; private set; }

    public UiPreferences CreatePreferences() => new(
        Current.Ui.Culture,
        Current.Execution.ProcessIsolation,
        Current.Execution.SoftCancelMs,
        Current.Execution.HardCancelMs,
        Theme,
        Current.Ui.ShowResultsPanel);

    public void SavePreferences(UiPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        Theme = preferences.Theme;

        Current = new AppSettings
        {
            Version = Current.Version,
            Ui = new UiSettings
            {
                Culture = preferences.Culture,
                Theme = preferences.Theme,
                FontSize = Current.Ui.FontSize,
                RestoreLayout = Current.Ui.RestoreLayout,
                ShowResultsPanel = preferences.ShowResultsPanel,
                Extra = Current.Ui.Extra,
            },
            Execution = new ExecutionSettings
            {
                Isolation = preferences.ProcessIsolation ? "process" : "inproc",
                SoftCancelMs = preferences.SoftCancelMs,
                HardCancelMs = preferences.HardCancelMs,
                HostWarmCount = Current.Execution.HostWarmCount,
                Extra = Current.Execution.Extra,
            },
            Editor = Current.Editor,
            Results = Current.Results,
            Files = Current.Files,
            Ai = Current.Ai,
            Updates = Current.Updates,
            Plugins = Current.Plugins,
            Extra = Current.Extra,
        };
        _store.Save(Current);
    }
}
