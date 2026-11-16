using System.Globalization;
using System.Windows;
using Lp.InstructionAssistant.Localization;
using Lp.InstructionAssistant.Startup;
using Lp.Localization;

namespace Lp.InstructionAssistant;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var preferences = ToolPreferences.Load();
        var dark = string.Equals(ToolPreferences.ResolveTheme(preferences.Theme), "dark", StringComparison.Ordinal);
        ApplyTheme(dark);
        AppLocalization.Current = Localizer.Create(ToolPreferences.ResolveCulture(preferences.Culture));

        var window = new InstructionAssistantWindow(AppLocalization.Current)
        {
            ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light,
        };
        MainWindow = window;
        window.Show();
    }

    private static void ApplyTheme(bool dark)
    {
        var dictionaries = Current.Resources.MergedDictionaries;
        for (var i = dictionaries.Count - 1; i >= 0; i--)
        {
            var source = dictionaries[i].Source?.OriginalString;
            if (source is not null
                && (source.Contains("Light.xaml", StringComparison.OrdinalIgnoreCase)
                    || source.Contains("Dark.xaml", StringComparison.OrdinalIgnoreCase)))
            {
                dictionaries.RemoveAt(i);
            }
        }

        dictionaries.Add(new ResourceDictionary
        {
            Source = new Uri(
                $"pack://application:,,,/Lp.InstructionAssistant;component/Themes/{(dark ? "Dark" : "Light")}.xaml",
                UriKind.Absolute),
        });
    }
}
