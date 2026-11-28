using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Services;
using LinqCode.Core.Charts;
using LinqCode.Core.Help;
using LinqCode.Core.Queries;
using LinqCode.Arc.Services.Results;
using LinqCode.Arc.Services.Settings;
using TKCode.Arc;

namespace LinqCode.Arc.Verification;

internal static partial class ShotRunner
{

    /// <summary>
    /// 「引用与属性」对话框截图。同时充当门禁：存在性判定反了会让整列都标红，
    /// 这种错误在缩略图上看不出来，必须有断言。
    /// </summary>
    private static void CaptureReferencesDialog(string path, Action<string> note)
    {
        ArcTheme.Apply(theme => theme.Appearance(ArcAppearance.Light));
        if (Application.Current is { } application)
        {
            application.RequestedThemeVariant = ThemeVariant.Light;
        }

        var header = new QueryHeader();
        // 一条真实存在的引用（宿主自己的程序集，任何机器上都在）+ 一条故意写错的。
        header.References.Add(typeof(ChartSpec).Assembly.Location);
        header.References.Add("libs/Missing.Plugin.dll");
        header.Namespaces.Add("Newtonsoft.Json");
        header.Namespaces.Add("System.Text.Json");
        header.RemoveNamespaces.Add("System.Xml");

        var dialog = new ReferencesDialog(header, AppContext.BaseDirectory);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var rows = dialog.Editor.References;
        var existing = rows.Count(row => row.Exists);
        if (existing != 1 || rows.Count != 2)
        {
            throw new InvalidOperationException(
                $"引用存在性判定异常：共 {rows.Count} 条，其中判为存在 {existing} 条（期望 2 条、1 条存在）。");
        }

        var size = new Size(880, 560);
        dialog.Measure(size);
        dialog.Arrange(new Rect(size));
        dialog.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var frame = dialog.CaptureRenderedFrame()
            ?? throw new InvalidOperationException("引用对话框离屏渲染没有返回帧。");
        frame.Save(path, PngBitmapEncoderOptions.Default);
        note($"references: {frame.PixelSize}, refs={rows.Count}, namespaces={dialog.Editor.Namespaces.Count}");

        dialog.Close();
        Dispatcher.UIThread.RunJobs();
    }


    /// <summary>
    /// 设置弹窗离屏截图：一张默认分类页，一张搜索命中页。
    /// 顺带把「本前端实际显示了多少页/多少项」写进日志——目录加了条目却没接绑定器，这里会立刻看出来。
    /// </summary>
    private static void CaptureSettingsDialog(string directory, Action<string> note)
    {
        ArcTheme.Apply(theme => theme.Appearance(ArcAppearance.Light));
        if (Application.Current is { } application)
        {
            application.RequestedThemeVariant = ThemeVariant.Light;
        }

        var dialog = new SettingsDialog(new ArcPreferences
        {
            Culture = "zh-Hans",
            ProcessIsolation = true,
            ShowResultsPanel = true,
            MaxRows = 10000,
            MaxDepth = 20,
            MaxStringLength = 1_000_000,
        });

        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var size = new Size(820, 600);
        dialog.Width = size.Width;
        dialog.Height = size.Height;
        dialog.Measure(size);
        dialog.Arrange(new Rect(size));
        dialog.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var frame = dialog.CaptureRenderedFrame()
            ?? throw new InvalidOperationException("设置弹窗离屏渲染没有返回帧。");
        frame.Save(Path.Combine(directory, "arc-settings-general.png"), PngBitmapEncoderOptions.Default);
        note($"settings: {frame.PixelSize}, pages={dialog.PageCount}, items={dialog.ItemCount}");

        dialog.SetSearch("字号");
        Dispatcher.UIThread.RunJobs();
        dialog.Measure(size);
        dialog.Arrange(new Rect(size));
        dialog.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var searchFrame = dialog.CaptureRenderedFrame()
            ?? throw new InvalidOperationException("设置弹窗搜索态没有返回帧。");
        searchFrame.Save(Path.Combine(directory, "arc-settings-search.png"), PngBitmapEncoderOptions.Default);
        note($"settings search: query=字号, pages={dialog.PageCount}, items={dialog.ItemCount}");

        // 缩进两项：搜「制表符」应当仍能搜到这两条，页数仍是 1。
        // 这里刻意抛异常而不是只记日志——绑定器漏挂一项时，界面照常打开、只是少一条，光看截图看不出来。
        // 断言「这两条在」而不是「一共 2 条」：目录里另有 editor.showWhitespace 的关键词也含「制表符」，
        // 按条数断言会把「新增了一条正常设置」误判成回归（曾经就这样把 --shot 钉死过一次）。
        dialog.SetSearch("制表符");
        Dispatcher.UIThread.RunJobs();
        dialog.Measure(size);
        dialog.Arrange(new Rect(size));
        dialog.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var indentFrame = dialog.CaptureRenderedFrame()
            ?? throw new InvalidOperationException("设置弹窗缩进项没有返回帧。");
        indentFrame.Save(Path.Combine(directory, "arc-settings-editor.png"), PngBitmapEncoderOptions.Default);
        note($"settings indent: query=制表符, pages={dialog.PageCount}, items={dialog.ItemCount}, keys={string.Join(',', dialog.VisibleKeys)}");
        if (dialog.PageCount != 1
            || !dialog.VisibleKeys.Contains("editor.tabSize", StringComparer.Ordinal)
            || !dialog.VisibleKeys.Contains("editor.useSpaces", StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                $"缩进项搜索不对（期望 1 页且含 editor.tabSize / editor.useSpaces，"
                + $"实际 {dialog.PageCount} 页：{string.Join(',', dialog.VisibleKeys)}）："
                + "多半是绑定器没声明 editor.tabSize / editor.useSpaces。");
        }

        dialog.Close();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// 帮助中心离屏截图：默认停在第 8 个「隐私」主题，正文必须非空；搜索「隐私」必须命中该主题。
    /// </summary>
    /// <remarks>
    /// 断言「主题条数 == 内核目录条数」而不是写死 9：目录新增主题时不该把门禁钉死。
    /// 正文非空是本地化漏键的最低防线——键漏了窗口照开，正文会是一串 <c>Help.Topic.*</c>。
    /// </remarks>
    private static void CaptureHelpDialog(string path, Action<string> note)
    {
        ArcTheme.Apply(theme => theme.Appearance(ArcAppearance.Light));
        if (Application.Current is { } application)
        {
            application.RequestedThemeVariant = ThemeVariant.Light;
        }

        var dialog = new HelpDialog("privacy");
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var search = dialog.FindControl<TextBox>("SearchBox")
            ?? throw new InvalidOperationException("帮助中心缺少搜索框（SearchBox）。");
        var topics = dialog.FindControl<ListBox>("TopicList")
            ?? throw new InvalidOperationException("帮助中心缺少主题列表（TopicList）。");
        var body = dialog.FindControl<TextBox>("BodyBox")
            ?? throw new InvalidOperationException("帮助中心缺少正文框（BodyBox）。");

        if (topics.ItemCount != HelpCatalog.Topics.Count || string.IsNullOrWhiteSpace(body.Text))
        {
            throw new InvalidOperationException(
                $"帮助中心状态异常：主题 {topics.ItemCount} 条（期望 {HelpCatalog.Topics.Count}），"
                + $"正文为空={string.IsNullOrWhiteSpace(body.Text)}。");
        }

        search.Text = "隐私";
        Dispatcher.UIThread.RunJobs();
        var hits = (topics.ItemsSource as IEnumerable<HelpEntry>)?.Select(entry => entry.Id).ToArray() ?? [];
        if (!hits.Contains("privacy", StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"帮助搜索「隐私」没有命中隐私主题：{string.Join(',', hits)}");
        }

        var size = new Size(dialog.Width, dialog.Height);
        dialog.Measure(size);
        dialog.Arrange(new Rect(size));
        dialog.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var frame = dialog.CaptureRenderedFrame()
            ?? throw new InvalidOperationException("帮助中心离屏渲染没有返回帧。");
        frame.Save(path, PngBitmapEncoderOptions.Default);
        note($"help: {frame.PixelSize}, topics={HelpCatalog.Topics.Count}→{hits.Length}, search=隐私→{hits.Length}");

        dialog.Close();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// 反馈对话框离屏截图：填入描述后预览区必须出现脱敏报告，且带 Arc 前端标记。
    /// </summary>
    private static void CaptureFeedbackDialog(string path, Action<string> note)
    {
        ArcTheme.Apply(theme => theme.Appearance(ArcAppearance.Light));
        if (Application.Current is { } application)
        {
            application.RequestedThemeVariant = ThemeVariant.Light;
        }

        var dialog = new FeedbackDialog();
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        var description = dialog.FindControl<TextBox>("DescriptionBox")
            ?? throw new InvalidOperationException("反馈对话框缺少描述框（DescriptionBox）。");
        var preview = dialog.FindControl<TextBox>("PreviewBox")
            ?? throw new InvalidOperationException("反馈对话框缺少预览框（PreviewBox）。");

        description.Text = "shot: 反馈面板自检";
        Dispatcher.UIThread.RunJobs();

        var report = preview.Text ?? string.Empty;
        if (!report.Contains("Frontend : Avalonia", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"反馈报告没有生成或前端标记缺失：{(report.Length > 120 ? report[..120] : report)}");
        }

        var size = new Size(dialog.Width, dialog.Height);
        dialog.Measure(size);
        dialog.Arrange(new Rect(size));
        dialog.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var frame = dialog.CaptureRenderedFrame()
            ?? throw new InvalidOperationException("反馈对话框离屏渲染没有返回帧。");
        frame.Save(path, PngBitmapEncoderOptions.Default);
        note($"feedback: {frame.PixelSize}, chars={report.Length}");

        dialog.Close();
        Dispatcher.UIThread.RunJobs();
    }
}
