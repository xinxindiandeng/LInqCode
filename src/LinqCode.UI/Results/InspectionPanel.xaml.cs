using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using LinqCode.Abstractions.Inspection;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Results;

public partial class InspectionPanel : UserControl
{
    public static readonly DependencyProperty InspectionProperty = DependencyProperty.Register(
        nameof(Inspection),
        typeof(QueryInspection),
        typeof(InspectionPanel),
        new PropertyMetadata(null, OnInspectionChanged));

    public static readonly DependencyProperty NativeInspectionProperty = DependencyProperty.Register(
        nameof(NativeInspection),
        typeof(NativeInspectionResult),
        typeof(InspectionPanel),
        new PropertyMetadata(null, OnInspectionChanged));

    private readonly List<InspectionRow> _csharpRows = [];
    private readonly List<InspectionRow> _ilRows = [];
    private readonly List<InspectionRow> _nativeRows = [];
    private bool _syncing;
    private int _selectedMethod = -1;
    private int? _selectedIlOffset;

    public InspectionPanel()
    {
        InitializeComponent();
    }

    public QueryInspection? Inspection
    {
        get => (QueryInspection?)GetValue(InspectionProperty);
        set => SetValue(InspectionProperty, value);
    }

    public NativeInspectionResult? NativeInspection
    {
        get => (NativeInspectionResult?)GetValue(NativeInspectionProperty);
        set => SetValue(NativeInspectionProperty, value);
    }

    private static void OnInspectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((InspectionPanel)d).Rebuild();

    public void SetPanes(bool showCSharp, bool showNative)
    {
        CSharpColumn.Width = showCSharp ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        CSharpPane.Visibility = showCSharp ? Visibility.Visible : Visibility.Collapsed;
        CSharpSplitter.Visibility = showCSharp ? Visibility.Visible : Visibility.Collapsed;

        NativeColumn.Width = showNative ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        NativePane.Visibility = showNative ? Visibility.Visible : Visibility.Collapsed;
        NativeSplitter.Visibility = showNative ? Visibility.Visible : Visibility.Collapsed;
    }
}
