using System.Collections;
using System.Data;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Grid;

public partial class GridView : UserControl
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source),
        typeof(IEnumerable),
        typeof(GridView),
        new PropertyMetadata(null, OnSourceChanged));

    public static readonly DependencyProperty PageSizeProperty = DependencyProperty.Register(
        nameof(PageSize),
        typeof(int),
        typeof(GridView),
        new PropertyMetadata(500, OnPageSizeChanged));

    public static readonly DependencyProperty HasMoreProperty = DependencyProperty.Register(
        nameof(HasMore),
        typeof(bool),
        typeof(GridView),
        new PropertyMetadata(false, OnHasMoreChanged));

    private readonly Dictionary<(Type Type, string Name), PropertyInfo> _propertyCache = [];
    private IReadOnlyList<object?> _pageItems = [];
    private IEnumerable? _dataSourceSource;
    private int _loadVersion;
    private int _pageOffset;
    private int? _totalCount;

    public GridView()
    {
        InitializeComponent();
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => CopySelection()));
        Loaded += (_, _) =>
        {
            if (Source is not null && DataGrid.ItemsSource is null)
            {
                _ = LoadAsync();
            }
        };
    }

    public IEnumerable? Source
    {
        get => (IEnumerable?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public int PageSize
    {
        get => (int)GetValue(PageSizeProperty);
        set => SetValue(PageSizeProperty, value);
    }

    /// <summary>
    /// 源结果被行数上限截断（后面还有没传过来的行）。为真时行数文案写成 <c>10000+</c>：
    /// 只报 <c>10000</c> 会让用户把截断的表当成完整表。
    /// </summary>
    public bool HasMore
    {
        get => (bool)GetValue(HasMoreProperty);
        set => SetValue(HasMoreProperty, value);
    }

    public GridDataSource? DataSource { get; private set; }

    private static string Loc(string key) => LocalizationHub.Current?[key] ?? key;

    private static string Format(string key, params object[] args) =>
        LocalizationHub.Current?.Format(key, args)
        ?? string.Format(CultureInfo.InvariantCulture, key, args);
}
