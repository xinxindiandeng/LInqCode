using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using LinqCode.Arc.Rendering;
using LinqCode.Core.Charts;

namespace LinqCode.Arc.Controls;

public sealed partial class ChartView : Control
{
    // 文案：本地化查表。
    private static string Loc(string key, string fallback)
    {
        var hub = Localization.ArcLocalizationHub.Current;
        return hub?[key] ?? fallback;
    }
}
