using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia.Input;
using Avalonia.Interactivity;
using LinqCode.Arc.Shell;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// Arc 主窗口菜单面的契约测试：把 <c>MainWindow.axaml</c> 里的三处「字符串约定」
/// 逐个与代码核对，作为拆分 <c>MainWindow.axaml.cs</c> 的保护网。
/// </summary>
/// <remarks>
/// 【为什么必须在这一层测】AXAML 里的 <c>Click</c> / <c>InputGesture</c> / <c>{loc:Loc ...}</c>
/// 全是**字符串**，编译器只校验其中一部分：
/// <list type="bullet">
/// <item><c>Click="OnSaveClick"</c>：AXAML 编译器会解析成 <c>this.OnSaveClick</c>，方法不存在会编译失败——
/// 但方法存在、只是**搬到了别的 partial 文件却改坏了实现**时，编译依旧 0 警告；</item>
/// <item><c>InputGesture="Ctrl+]"</c>：**完全不校验语法**，要到运行期构造窗口时才由
/// <c>KeyGesture.Parse</c> 抛 <see cref="ArgumentException"/>——本仓库真的因此让主窗口启动即崩过一次
/// （见 <c>docs/代码审计报告-2026-11-27.md</c> 的 P0），而那只有 <c>--shot</c> 门禁看得见；</item>
/// <item><c>{loc:Loc Menu.X}</c>：键拼错时 <see cref="LinqCode.Arc.Localization.LocExtension"/> 会静默退化成
/// 把键名直接显示在菜单上，界面上是一行 <c>Menu.X</c>，没有任何异常。</item>
/// </list>
/// 这三类的共同点是「构建全绿、界面出错」，正是拆分代码时最容易踩的坑。
/// </remarks>
public sealed class ArcMenuContractTests
{
    /// <summary>
    /// 键名别名：AXAML 里写左边、Avalonia 解析成右边，两者是**同一个物理键**，不算错。
    /// </summary>
    /// <remarks>
    /// 只登记确认为同一键的别名，不放宽成「随便不同都行」——
    /// 这份表就是「键名到底落到哪个键」的唯一真值，加条目必须有依据。
    /// </remarks>
    private static readonly Dictionary<string, string> KeyAliases = new(StringComparer.Ordinal)
    {
        // WPF 的 Oem2 是 /? 键；Avalonia 给同一键起的名字是 OemQuestion。
        ["Oem2"] = nameof(Key.OemQuestion),
        // 同一个键的两个名字。
        ["Enter"] = nameof(Key.Return),
    };

    /// <summary>
    /// 允许重复的菜单手势。目前只有 <c>F5</c>：脚本菜单的「运行」与调试菜单的「继续」
    /// 共用一个键是沿用参考实现的习惯（没在调试时 F5 就是运行），WPF 端同样如此。
    /// 除白名单外任何重复都视为文案写错。
    /// </summary>
    private static readonly string[] SharedGestures = ["F5"];

    /// <summary>菜单把「启动/继续」都标 F5，属于刻意共用；这里连键带理由记下来，改的时候要一起改。</summary>
    private static readonly Dictionary<string, string> SharedGestureReasons = new(StringComparer.Ordinal)
    {
        ["F5"] = "Menu.Run.Execute 与 Menu.Debug.Continue 共用（未调试时 F5 即运行）",
    };

    /// <summary>
    /// 每个 <c>InputGesture</c> 都必须能被 <see cref="KeyGesture.Parse"/> 解析。
    /// </summary>
    /// <remarks>
    /// 【这条是本轮 P0 的直接防线】Avalonia 的 <c>KeyGesture.Parse</c> 认的是 <see cref="Key"/> 的**枚举名**，
    /// 不是键盘上印的字符。所以 <c>Ctrl+]</c> 会抛
    /// <c>ArgumentException: Requested value ']' was not found</c>，
    /// 正确写法是 <c>Ctrl+OemCloseBrackets</c>（<c>[</c> → <c>OemOpenBrackets</c>、
    /// <c>-</c> → <c>OemMinus</c>、<c>.</c> → <c>OemPeriod</c>、<c>2</c> → <c>Oem2</c> 同理）。
    /// AXAML 编译期不校验这个字符串，而它在窗口构造期爆炸——`dotnet build` 0 警告、
    /// 一千多条单测全绿都拦不住，只有真正 new 出主窗口的 <c>--shot</c> 才会红。
    /// 放到这里就提前成一条普通单测。
    /// </remarks>
    [Fact]
    public void EveryMenuGestureParsesAsAKeyGesture()
    {
        var failures = new List<string>();

        foreach (var (value, line) in MenuGestures())
        {
            try
            {
                var gesture = KeyGesture.Parse(value);

                // 光「不抛异常」还不够：Avalonia 对少数键名有别名映射，解析成功却落到另一个枚举名上。
                // 这里只比**键**（修饰键顺序无关：Alt+Shift+D 与 Shift+Alt+D 是同一个手势），
                // 落在别名上的情况查 KeyAliases，登记过即通过。
                var written = value.Split('+')[^1];
                var resolved = gesture.Key.ToString();
                if (!string.Equals(written, resolved, StringComparison.Ordinal)
                    && !(KeyAliases.TryGetValue(written, out var alias) && string.Equals(alias, resolved, StringComparison.Ordinal)))
                {
                    failures.Add($"  MainWindow.axaml:{line}  InputGesture=\"{value}\" → 键被解析成 {resolved}，与写的 {written} 不是同一个键");
                }
            }
            catch (Exception ex)
            {
                // 把行号和原文一起报出来：AXAML 里 60 多处手势，只报值的话还得自己回去找。
                failures.Add($"  MainWindow.axaml:{line}  InputGesture=\"{value}\" → {ex.GetType().Name}: {ex.Message}");
            }
        }

        Assert.True(
            failures.Count == 0,
            "以下菜单手势无法被 Avalonia 解析（符号键必须写 Key 枚举名，如 Ctrl+OemCloseBrackets）："
            + Environment.NewLine
            + string.Join(Environment.NewLine, failures));
    }

    /// <summary>
    /// 菜单手势除白名单外不得重复：重复说明两个不同的动作标了同一个键，
    /// 用户按下去只会命中其中一个（Arc 里 <c>InputGesture</c> 只用于显示，
    /// 但显示错的键等于把用户往错的动作上引）。
    /// </summary>
    [Fact]
    public void RepeatedMenuGesturesAreOnlyTheDocumentedOnes()
    {
        var duplicates = MenuGestures()
            .GroupBy(entry => entry.Value, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Where(group => !SharedGestures.Contains(group.Key, StringComparer.Ordinal))
            .Select(group => $"  \"{group.Key}\" 出现在第 {string.Join("、", group.Select(entry => entry.Line))} 行")
            .ToArray();

        Assert.True(duplicates.Length == 0, "菜单里存在未登记的重复手势：" + Environment.NewLine + string.Join(Environment.NewLine, duplicates));

        // 白名单本身也要保活：如果哪天 F5 只剩一处，这条白名单就该删掉，否则它会悄悄放行新的重复。
        foreach (var gesture in SharedGestures)
        {
            var count = MenuGestures().Count(entry => string.Equals(entry.Value, gesture, StringComparison.Ordinal));
            Assert.True(
                count > 1,
                $"白名单手势 \"{gesture}\" 现在只剩 {count} 处，不再共用，请从 SharedGestures 里删除"
                + (SharedGestureReasons.TryGetValue(gesture, out var reason) ? $"（原登记理由：{reason}）" : string.Empty));
        }
    }

    /// <summary>
    /// 每个 <c>Click="OnXxx"</c> 都要在 <see cref="MainWindow"/> 上找得到对应方法。
    /// </summary>
    /// <remarks>
    /// 【拆分时的具体作用】把菜单处理器成批搬到 <c>MainWindow.Menus.cs</c> 之后，
    /// 若某处漏搬或改名，AXAML 编译期会失败——但若「搬过去的同时把 XAML 里的 Click 也改了名」，
    /// 编译器就无从发现逻辑丢了（点菜单变成空方法）。这条反射测试盯的是**声明面**：
    /// AXAML 引用的每个处理器名都必须是真实存在的事件处理方法。
    /// 签名也一并校验，避免把无参方法挂到 <c>Click</c> 上（那种在运行期才抛
    /// <c>InvalidOperationException</c>，同样只有 <c>--shot</c> 会看见）。
    /// </remarks>
    [Fact]
    public void EveryMenuClickHandlerExistsOnMainWindow()
    {
        var handlers = Regex.Matches(Source("MainWindow.axaml"), "Click=\"([A-Za-z_][A-Za-z0-9_]*)\"")
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(handlers);

        var missing = new List<string>();
        foreach (var handler in handlers)
        {
            // 事件处理器可以是 private / internal / public，都能被 XAML 编译器绑定。
            var method = typeof(MainWindow).GetMethod(
                handler,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (method is null)
            {
                missing.Add($"{handler}（方法不存在）");
                continue;
            }

            // 不写死第二个参数的确切类型：RoutedEventArgs 与事件的 RoutedEventArgs 泛型实例都合法，
            // 只要求「两个参数，第二个能接住 RoutedEventArgs」，这与编译器生成的委托转换一致。
            var parameters = method.GetParameters();
            var signatureOk = parameters.Length == 2
                && parameters[0].ParameterType == typeof(object)
                && typeof(RoutedEventArgs).IsAssignableFrom(parameters[1].ParameterType);
            if (!signatureOk)
            {
                missing.Add($"{handler}（签名不是 (object, RoutedEventArgs)）");
            }
        }

        Assert.True(
            missing.Count == 0,
            "MainWindow.axaml 引用了不存在的点击处理器：" + Environment.NewLine + "  " + string.Join(Environment.NewLine + "  ", missing));
    }

    /// <summary>
    /// 菜单里出现的每个本地化键都必须能在资源文件里查到。
    /// </summary>
    /// <remarks>
    /// 键写错时 <c>LocExtension</c> 会退化成原样显示键名——菜单上出现一行 <c>Menu.View.Explorer</c>
    /// 而不是「资源管理器」，看起来像界面没做完。拆分/搬迁菜单块时最容易顺手打错一个字母。
    /// </remarks>
    [Fact]
    public void EveryMenuLabelKeyResolvesToAResource()
    {
        var keys = MenuLabelKeys();
        Assert.True(keys.Count > 100, $"只抽到 {keys.Count} 个菜单键，正则可能已与 AXAML 写法脱节");

        var resources = ResourceKeys();
        var missing = keys.Where(key => !resources.Contains(key)).OrderBy(key => key, StringComparer.Ordinal).ToArray();

        Assert.True(missing.Length == 0, "菜单引用了资源里没有的键：" + string.Join("、", missing));
    }

    /// <summary>AXAML 里所有菜单本地化键：兼容位置参数 <c>{loc:Loc Menu.X}</c> 与具名参数 <c>{loc:Loc Key=Menu.X}</c> 两种写法。</summary>
    private static List<string> MenuLabelKeys()
    {
        var text = Source("MainWindow.axaml");
        return Regex.Matches(text, @"\{loc:Loc\s+(?:Key=)?(Menu\.[A-Za-z0-9_.]+)\}")
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>抽所有 <c>InputGesture</c> 的值与所在行号；行号用于让失败信息直接指向 AXAML。</summary>
    private static List<(string Value, int Line)> MenuGestures()
    {
        var lines = Source("MainWindow.axaml").Split('\n');
        var result = new List<(string Value, int Line)>();
        for (var index = 0; index < lines.Length; index++)
        {
            foreach (Match match in Regex.Matches(lines[index], "InputGesture=\"([^\"]+)\""))
            {
                // 行号按编辑器习惯从 1 开始。
                result.Add((match.Groups[1].Value, index + 1));
            }
        }

        // 抽不到任何手势说明正则已经和新写法脱节，直接判红而不是让上面几条「空集恒真」地通过。
        Assert.NotEmpty(result);
        return result;
    }

    /// <summary>资源文件的键集合；重名键在 resx 里不合法，所以用 HashSet 足够。</summary>
    private static HashSet<string> ResourceKeys()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(ResourceText(), "<data\\s+name=\"([^\"]+)\""))
        {
            set.Add(match.Groups[1].Value);
        }

        return set;
    }

    /// <summary>读中性资源文件：Arc 的键以它为准，各语言只是翻译；键缺失在中性文件里就已暴露。</summary>
    private static string ResourceText() => File.ReadAllText(
        Path.Combine(RepositoryRoot(), "src", "LinqCode.Localization", "Resources", "Strings.resx"));

    /// <summary>读 Arc 界面源文件：测试运行在 artifacts 下，向上找含 LinqCode.sln 的仓库根。</summary>
    private static string Source(string fileName) => File.ReadAllText(
        Path.Combine(RepositoryRoot(), "src", "LinqCode.Arc", "Shell", fileName));

    /// <summary>定位仓库根：从测试输出目录一路向上，第一个含 <c>LinqCode.sln</c> 的目录。</summary>
    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LinqCode.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("未找到仓库根目录（缺 LinqCode.sln）");
    }
}
