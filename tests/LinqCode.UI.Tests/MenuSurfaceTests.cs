using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Input;
using System.Windows.Threading;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Commands;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Editor;
using LinqCode.UI.Shell;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// WPF 菜单面的契约测试：菜单声明（<c>MenuBar.xaml</c>）、命令表（<see cref="CommandRegistry"/>）
/// 与视图模型三者的对账，外加「菜单动作表里的每个动作在真实编辑器上不炸」的行为验收。
/// </summary>
/// <remarks>
/// 【为什么要做成一整套对账】WPF 菜单把动作名放在 <c>Tag</c> 字符串里（<c>Tag="ToggleComment"</c>），
/// 由 <c>MenuBar.SyncEditorActions</c> 字典或 <c>InvokeEditorActionAsync</c> 的 switch 分派。
/// 这条链上任何一个环节断了——Tag 打错一个字母、动作方法改名、字典漏一项——
/// <c>dotnet build</c> 都 **0 警告通过**，界面上表现为「点菜单没反应」，
/// 而唯一能看见的 <c>--shot</c> 门禁只截图、不会替用户点每一项。
/// 所以这里用反射把「声明里的名字」逐个对到「代码里的成员」，再拿真实控件跑一遍纯内存动作。
/// </remarks>
public sealed class MenuSurfaceTests
{
    /// <summary>
    /// 菜单里允许重复的手势文案。只有 <c>F5</c>：脚本菜单「运行」与调试菜单「继续」共用一个键
    /// （未在调试时 F5 就是运行），Arc 端同样是这个约定。
    /// </summary>
    private static readonly string[] SharedGestureTexts = ["F5"];

    /// <summary>
    /// 两端菜单刻意保留的差异：WPF 有插件命令子菜单（Arc 走自己的插件入口），
    /// Arc 多了「取消全部脚本」「资源管理器/结果区开关」两个入口。
    /// 除这几项外，两端的菜单键集合必须一致——差异清单写死在这里，恢复成一致时这条会提醒删掉。
    /// </summary>
    private static readonly string[] OnlyInWpf = ["Menu.Plugins.Commands"];

    private static readonly string[] OnlyInArc =
    [
        // Arc 的「最近打开」与插件菜单在列表为空时用一行禁用项占位，WPF 直接隐藏整个子菜单。
        "Menu.File.NoRecent",
        "Menu.Run.CancelAll",
        "Menu.Tools.NoPlugins",
        // Arc 的实体键名与 WPF 不同：WPF 叫 Menu.View.ExplorerMenu / 结果区没有独立开关项。
        "Menu.View.Explorer",
        "Menu.View.Results",
    ];

    /// <summary>
    /// 菜单里每个 <c>Click="OnXxx"</c> 都要在 <see cref="MenuBar"/> 上找得到事件处理方法。
    /// </summary>
    /// <remarks>
    /// 【拆分菜单代码时的护栏】把 <c>MenuBar.xaml.cs</c> 的处理器按主题搬到多个 partial 文件后，
    /// 若漏搬、改名或误删，XAML 编译期会报错——这条测试的价值在于给「手工迁移」一个可反复执行的判据，
    /// 并且顺带校验签名（把无参方法挂到 <c>Click</c> 上编译期不报错，运行期才抛）。
    /// </remarks>
    [Fact]
    public void EveryMenuClickHandlerExistsOnMenuBar()
    {
        var handlers = Regex.Matches(Source("MenuBar.xaml").Text, "Click=\"([A-Za-z_][A-Za-z0-9_]*)\"")
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(handlers);

        var missing = new List<string>();
        foreach (var handler in handlers)
        {
            var method = typeof(MenuBar).GetMethod(
                handler,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (method is null)
            {
                missing.Add($"{handler}（方法不存在）");
                continue;
            }

            var parameters = method.GetParameters();
            var signatureOk = parameters.Length == 2
                && parameters[0].ParameterType == typeof(object)
                && typeof(System.Windows.RoutedEventArgs).IsAssignableFrom(parameters[1].ParameterType);
            if (!signatureOk)
            {
                missing.Add($"{handler}（签名不是 (object, RoutedEventArgs)）");
            }
        }

        Assert.True(
            missing.Count == 0,
            "MenuBar.xaml 引用了不存在的点击处理器：" + Environment.NewLine + "  " + string.Join(Environment.NewLine + "  ", missing));
    }

    /// <summary>
    /// <see cref="CommandIds"/> 里的每个常量都必须真的注册进了命令表。
    /// </summary>
    /// <remarks>
    /// 【这类遗漏的典型成因】新增一个功能时先往 <c>CommandIds</c> 加常量、加视图模型属性，
    /// 却忘了在 <c>RegisterCommands()</c> 里补一行。结果是命令面板搜不到、快捷键没绑、
    /// 菜单绑定到一个有实现但不在表里的命令——功能看着能用，命令表却是残缺的。
    /// 用反射枚举常量，新加一条常量就自动进入检查范围，不需要维护第二份清单。
    /// </remarks>
    [Fact]
    public void EveryCommandIdConstantIsRegistered()
    {
        using var viewModel = CreateViewModel();
        var registered = viewModel.Commands.GetVisible().Select(descriptor => descriptor.Id).ToHashSet(StringComparer.Ordinal);

        var ids = typeof(CommandIds)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (Id: (string)field.GetRawConstantValue()!, field.Name))
            .ToArray();

        Assert.True(ids.Length > 50, $"只反射到 {ids.Length} 个命令常量，检查范围可能已失效");
        var missing = ids.Where(entry => !registered.Contains(entry.Id))
            .Select(entry => $"{entry.Name} = \"{entry.Id}\"")
            .ToArray();

        Assert.True(missing.Length == 0, "以下命令常量没有注册进命令表：" + Environment.NewLine + "  " + string.Join(Environment.NewLine + "  ", missing));
    }

    /// <summary>
    /// 命令表里声明了全局快捷键的命令，菜单上必须把这个键显示出来。
    /// </summary>
    /// <remarks>
    /// 【判据只取一个方向】菜单还可以显示编辑器内部手势（如 <c>Ctrl+Shift+Enter</c> 执行选中），
    /// 那些不走命令表，所以「菜单文案 → 命令表」是查不干净的；
    /// 但「命令表有键 → 菜单必须提示」是硬要求：按键能触发、菜单却不告诉用户，
    /// 等于把功能藏起来。缺的多半是加命令时忘了补 <c>InputGestureText</c>。
    /// </remarks>
    [Fact]
    public void GlobalShortcutsAreShownInTheMenu()
    {
        using var viewModel = CreateViewModel();
        var menu = Source("MenuBar.xaml").Text;

        var missing = new List<string>();
        foreach (var descriptor in viewModel.Commands.GetGlobalShortcuts())
        {
            if (descriptor.Shortcut is not { } shortcut)
            {
                continue;
            }

            // 菜单里写的是「修饰键 + Key 枚举名」的朴素形状（Ctrl+S / Ctrl+OemPlus / Alt+Left），
            // 自己格式化而不是用 KeyConverter：后者只吃单个 Key，喂 KeyGesture 会直接抛
            // InvalidCastException（顺带说明菜单文案本来就是手写的，不存在自动一致）。
            var text = FormatGesture(shortcut);
            if (!menu.Contains($"InputGestureText=\"{text}\"", StringComparison.Ordinal))
            {
                missing.Add($"{descriptor.Id}（{descriptor.LabelKey}）→ {text} 未出现在菜单里");
            }
        }

        Assert.True(missing.Count == 0, "菜单上没有提示这些已绑定的快捷键：" + Environment.NewLine + "  " + string.Join(Environment.NewLine + "  ", missing));
    }

    /// <summary>把快捷键格式化成菜单里的写法：修饰键按 Ctrl→Alt→Shift 顺序，键名用 <see cref="Key"/> 枚举名。</summary>
    private static string FormatGesture(KeyGesture gesture)
    {
        var parts = new List<string>(4);
        if ((gesture.Modifiers & ModifierKeys.Control) != 0)
        {
            parts.Add("Ctrl");
        }

        if ((gesture.Modifiers & ModifierKeys.Alt) != 0)
        {
            parts.Add("Alt");
        }

        if ((gesture.Modifiers & ModifierKeys.Shift) != 0)
        {
            parts.Add("Shift");
        }

        if ((gesture.Modifiers & ModifierKeys.Windows) != 0)
        {
            parts.Add("Windows");
        }

        parts.Add(gesture.Key.ToString());
        return string.Join("+", parts);
    }

    /// <summary>
    /// 除白名单外，菜单不能把同一个手势文案标在两个不同的菜单项上。
    /// </summary>
    /// <remarks>
    /// 【为什么值得测】菜单手势是纯字符串，写错不会报错。两处标同一个键时，
    /// 用户按下去只会触发其中一个（真实绑定由命令表的 <c>KeyBinding</c> 决定），
    /// 另一项就成了「写着快捷键却按不动」。
    /// </remarks>
    [Fact]
    public void MenuGestureTextsAreUniqueApartFromDocumentedPairs()
    {
        var gestures = Regex.Matches(Source("MenuBar.xaml").Text, "InputGestureText=\"([^\"]+)\"")
            .Select(match => match.Groups[1].Value)
            .ToArray();
        Assert.NotEmpty(gestures);

        var duplicates = gestures
            .GroupBy(text => text, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Where(group => !SharedGestureTexts.Contains(group.Key, StringComparer.Ordinal))
            .Select(group => $"\"{group.Key}\" 出现 {group.Count()} 次")
            .ToArray();

        Assert.True(duplicates.Length == 0, "菜单里有未登记的重复手势：" + Environment.NewLine + "  " + string.Join(Environment.NewLine + "  ", duplicates));
    }

    /// <summary>
    /// WPF 与 Arc 的菜单键集合必须只差登记在案的几项。
    /// </summary>
    /// <remarks>
    /// 【这是两端一致性最省力的一条判据】两份菜单是分别手写的 AXAML/XAML，没有共享定义，
    /// 「一边加了菜单项、另一边忘了」只能靠人眼发现。抽 <c>Menu.*</c> 键做集合对账后，
    /// 新增差异会立刻红，且失败信息直接说清是哪一边多了一项。
    /// 顺带还能发现「拆分/搬迁菜单块时整段丢失」——那种情况会一次性少掉好几个键。
    /// </remarks>
    [Fact]
    public void MenuSurfaceStaysInSyncWithArc()
    {
        var wpf = MenuKeys(Source("MenuBar.xaml").Text, @"\{loc:Loc\s+Key=(Menu\.[A-Za-z0-9_.]+)\}");
        var arc = MenuKeys(Source("MainWindow.axaml").Text, @"\{loc:Loc\s+(?:Key=)?(Menu\.[A-Za-z0-9_.]+)\}");

        Assert.True(wpf.Count > 100 && arc.Count > 100, $"抽出 WPF {wpf.Count} / Arc {arc.Count} 个菜单键，数量异常");

        var wpfOnly = wpf.Except(arc).OrderBy(key => key, StringComparer.Ordinal).ToArray();
        var arcOnly = arc.Except(wpf).OrderBy(key => key, StringComparer.Ordinal).ToArray();

        Assert.True(
            wpfOnly.SequenceEqual(OnlyInWpf),
            "WPF 独有菜单项与登记不符：实际 [" + string.Join(", ", wpfOnly) + "]，登记 [" + string.Join(", ", OnlyInWpf) + "]");
        Assert.True(
            arcOnly.SequenceEqual(OnlyInArc),
            "Arc 独有菜单项与登记不符：实际 [" + string.Join(", ", arcOnly) + "]，登记 [" + string.Join(", ", OnlyInArc) + "]");
    }

    /// <summary>
    /// 菜单动作表里的纯内存动作，在真实 <see cref="CodeEditor"/> 上逐个执行不得抛异常。
    /// </summary>
    /// <remarks>
    /// 【为什么只挑一部分】动作表里混着三类：纯内存编辑（本测试）、
    /// 会弹对话框的（查找/替换/转到行——无窗口环境下没有父窗口，测不出有意义的结果）、
    /// 会碰剪贴板或启动异步格式化的（STA 线程没有消息循环，容易假红）。
    /// 剩下的这批覆盖了注释、行操作、书签、多光标、折叠——正好是拆分编辑器代码时最容易搬错位置的区域。
    /// 断言只要求「不抛」，因为这里验的是分派链有没有断，不是每条命令的业务语义。
    /// </remarks>
    [Fact]
    public void InMemoryMenuActionsDoNotThrowOnARealEditor()
    {
        // 不碰剪贴板、不弹窗、不跑 Roslyn 的那一批；写在这里也等于给动作表分了个类。
        string[] actions =
        [
            "Undo", "Redo", "SelectAll",
            "ToggleComment", "Comment", "Uncomment",
            "DuplicateLine", "MoveLineUp", "MoveLineDown",
            "ToggleBreakpoint", "GoToMatchingBracket",
            "ToggleBookmark", "NextBookmark", "PreviousBookmark", "ClearBookmarks",
            "SetBookmark1", "GoToBookmark1",
            "AddNextOccurrence", "AddAllOccurrences", "MoveLastCursor", "RemoveLastCursor",
            "ToggleFold", "FoldTopLevel", "ToggleAllFolds", "FoldToDefinitions",
        ];

        var table = EditorActionTable();
        var missing = actions.Where(action => !table.ContainsKey(action)).ToArray();
        Assert.True(missing.Length == 0, "动作表里没有这些动作：" + string.Join("、", missing));

        RunOnSta(() =>
        {
            var editor = new CodeEditor();
            editor.Text = "// 注释\nvar value = 1;\nif (value > 0)\n{\n    Console.WriteLine(value);\n}\n";

            var failures = new List<string>();
            foreach (var action in actions)
            {
                try
                {
                    table[action](editor);
                }
                catch (Exception ex)
                {
                    // 一个动作炸了不该遮住后面的：全跑完再一次性报出来。
                    failures.Add($"{action} → {ex.GetType().Name}: {ex.Message}");
                }
            }

            Assert.True(failures.Count == 0, "菜单动作在真实编辑器上抛异常：" + Environment.NewLine + "  " + string.Join(Environment.NewLine + "  ", failures));
        });
    }

    /// <summary>取 <c>MenuBar</c> 的私有同步动作表；它是 Tag 分派的唯一落点。</summary>
    private static Dictionary<string, Action<CodeEditor>> EditorActionTable()
    {
        var field = typeof(MenuBar).GetField("SyncEditorActions", BindingFlags.NonPublic | BindingFlags.Static);
        return Assert.IsType<Dictionary<string, Action<CodeEditor>>>(field?.GetValue(null));
    }

    /// <summary>
    /// 按正则抽「菜单项标题」的本地化键；两份文件写法略有不同（WPF 用具名 <c>Key=</c>，Arc 两种都有）。
    /// </summary>
    /// <remarks>
    /// 以 <c>.Tip</c> 结尾的键是同一菜单项上的悬停提示，不是第二个菜单项，必须排除——
    /// 否则两端提示文案的增减会被误判成「菜单项不一致」。
    /// </remarks>
    private static HashSet<string> MenuKeys(string text, string pattern) =>
        Regex.Matches(text, pattern)
            .Select(match => match.Groups[1].Value)
            .Where(key => !key.EndsWith(".Tip", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>读界面源文件；测试跑在 artifacts 下，向上找含 <c>LinqCode.sln</c> 的仓库根。</summary>
    private static (string Text, string Path) Source(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LinqCode.sln")))
        {
            directory = directory.Parent;
        }

        var root = directory?.FullName ?? throw new InvalidOperationException("未找到仓库根目录（缺 LinqCode.sln）");
        // 两个前端的菜单文件同名不同目录：MainWindow.axaml 属于 Arc，其余归 WPF。
        var path = fileName.EndsWith(".axaml", StringComparison.Ordinal)
            ? Path.Combine(root, "src", "LinqCode.Arc", "Shell", fileName)
            : Path.Combine(root, "src", "LinqCode.UI", "Shell", fileName);
        return (File.ReadAllText(path), path);
    }

    /// <summary>构造一份只满足主窗口依赖的最小视图模型；与导航测试里的样板一致。</summary>
    private static MainViewModel CreateViewModel()
    {
        var samples = Path.Combine(Path.GetTempPath(), "lp-menu-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(samples);
        return new MainViewModel(new ShellServices
        {
            Core = new ShellCoreServices
            {
                Compiler = new ThrowingCompiler(),
                SessionFactory = new ThrowingSessionFactory(),
                FileService = new EmptyFileService(),
                Dialogs = new NullDialogService(),
                Localizer = Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans")),
                Reporter = new NullReporter(),
                ExecutionOptions = new ExecutionOptions(),
                SamplesDirectory = samples,
            },
        });
    }

    /// <summary>控件必须在 STA 线程上构造；跑完把 Dispatcher 队列排空再退出，避免跨线程残留。</summary>
    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            throw new InvalidOperationException("菜单动作验收失败：" + failure.Message, failure);
        }
    }

    private sealed class ThrowingCompiler : IQueryCompiler
    {
        public Task<CompileResult> CompileAsync(QueryDocument document, CompileOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class ThrowingSessionFactory : IQuerySessionFactory
    {
        public IQuerySession Create(ExecutionOptions options) => throw new NotSupportedException();
    }

    private sealed class EmptyFileService : IQueryFileService
    {
        public QueryFileContent Open(string path) => throw new NotSupportedException();

        public void Save(string path, QueryDocument document) => throw new NotSupportedException();

        public IReadOnlyList<string> LoadRecentFiles() => [];

        public void AddRecentFile(string path)
        {
        }
    }

    private sealed class NullDialogService : IFileDialogService
    {
        public string? PickOpenFile(string title, string filter) => null;

        public string? PickSaveFile(string title, string filter, string? suggestedFileName) => null;
    }

    private sealed class NullReporter : IErrorReporter
    {
        public string? LastReportId => null;

        public string Report(Exception exception, string source) => "test";

        public void Flush()
        {
        }
    }
}
