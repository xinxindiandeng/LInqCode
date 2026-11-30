using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using LinqCode.Abstractions.Schema;
using LinqCode.UI.Editor;
using LinqCode.UI.Localization;
using LinqCode.UI.Schema;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Shell;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        foreach (var binding in viewModel.Commands.CreateKeyBindings())
        {
            InputBindings.Add(binding);
        }

        // Shift+Alt+R：与 LINQPad 的「反射到 ILSpy」同键位；入口命令本身在无 ILSpy 时只提示。
        InputBindings.Add(new KeyBinding(
            viewModel.ReflectInILSpyCommand,
            new KeyGesture(Key.R, ModifierKeys.Shift | ModifierKeys.Alt)));

        viewModel.SchemaRefreshRequested += (_, _) => SchemaView.Refresh();
        SchemaView.CommandRequested += OnSchemaCommandRequested;
        ExplorerTree.ContextMenu = CreateExplorerContextMenu();
        ThemeManager.ApplyToWindow(this);

        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(Width, Math.Max(640, workArea.Width - 24));
        Height = Math.Min(Height, Math.Max(480, workArea.Height - 24));
    }
}
