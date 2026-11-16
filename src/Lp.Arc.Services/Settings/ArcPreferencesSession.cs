namespace Lp.Arc.Services.Settings;

/// <summary>当前设置快照 + 落盘：界面只跟它打交道，不直接碰文件。</summary>
public sealed class ArcPreferencesSession(ArcSettingsStore store, ArcPreferences current)
{
    private readonly ArcSettingsStore _store = store;

    public ArcPreferences Current { get; private set; } = current.Normalize();

    public void Save(ArcPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        Current = preferences.Normalize();
        _store.Save(Current);
    }
}
