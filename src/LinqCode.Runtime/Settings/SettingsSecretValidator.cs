using LinqCode.Diagnostics.Redaction;

namespace LinqCode.Runtime.Settings;

/// <summary>settings.json 中的密钥只允许 secret:// 引用；其他疑似明文一律脱敏并告警。</summary>
public static class SettingsSecretValidator
{
    public static AppSettings Sanitize(AppSettings settings, ICollection<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var ai = settings.Ai;
        var keyRef = ai.KeyRef;
        var endpoint = ai.Endpoint;
        var model = ai.Model;
        var changed = false;

        if (!string.IsNullOrWhiteSpace(keyRef) && !keyRef.StartsWith("secret://", StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add("ai.keyRef 不是 secret:// 引用，已清除明文。");
            keyRef = string.Empty;
            changed = true;
        }

        if (Redactor.ContainsSecret(endpoint))
        {
            warnings.Add("ai.endpoint 含疑似密钥，已脱敏。");
            endpoint = Redactor.Redact(endpoint);
            changed = true;
        }

        if (Redactor.ContainsSecret(model))
        {
            warnings.Add("ai.model 含疑似密钥，已脱敏。");
            model = Redactor.Redact(model);
            changed = true;
        }

        if (!changed)
        {
            return settings;
        }

        return new AppSettings
        {
            Version = settings.Version,
            Ui = settings.Ui,
            Editor = settings.Editor,
            Execution = settings.Execution,
            Results = settings.Results,
            Files = settings.Files,
            Ai = new AiSettings
            {
                Enabled = ai.Enabled,
                Provider = ai.Provider,
                Endpoint = endpoint,
                Model = model,
                KeyRef = keyRef,
                Extra = ai.Extra,
            },
            Updates = settings.Updates,
            Plugins = settings.Plugins,
            Extra = settings.Extra,
        };
    }
}
