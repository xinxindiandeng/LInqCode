using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Database;
using LinqCode.Arc.Localization;
using LinqCode.Localization;

namespace LinqCode.Arc.Dialogs;

public partial class TableDataWindow : Window
{
    // 本地化占位：给 XAML 里的静态绑定提供查表入口。
    private sealed class LocalizedText
    {
        public string this[string key] => Loc?[key] ?? key;

        public string Format(string key, params object[] args) =>
            Loc?.Format(key, args) ?? key;
    }
}