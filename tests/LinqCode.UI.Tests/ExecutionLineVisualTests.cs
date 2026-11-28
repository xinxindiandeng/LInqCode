using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ICSharpCode.AvalonEdit;
using LinqCode.UI.Editor;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// 执行行高亮的离屏渲染验收：断的是「停在哪一行，像素上真的看得出来」。
/// </summary>
/// <remarks>
/// 【为什么必须看像素】单测只能断言 <c>ExecutionLine</c> 被赋过值。
/// 这层曾经是 <c>#33FFD866</c>（20% 淡黄）叠在白底上 —— 属性全对、代码没错，
/// 肉眼却等于没有高亮。这类问题只有拿到渲染结果才判得出来。
/// <para>
/// 【为什么不用 Application 取主题资源】测试进程里建 <see cref="Application"/> 会把
/// Dispatcher 钉在 STA 线程上，牵连其它视图模型测试（见 <c>QuickInfoVisualTests</c> 的说明）。
/// 这里把主题字典显式读进来，通过 <see cref="TextMarkerService"/> 的取色口注入。
/// </para>
/// </remarks>
public sealed class ExecutionLineVisualTests
{
    /// <summary>行首竖条：<c>ExecutionLineMarkerBrush</c> 的浅色主题值。</summary>
    private static readonly (byte R, byte G, byte B) BarColor = (0xC7, 0x77, 0x00);

    /// <summary>整行底色：<c>#4DFFC107</c> 叠在白底上的实测值。</summary>
    private static readonly (byte R, byte G, byte B) BandColor = (255, 236, 180);

    [Fact]
    public void ExecutionLineDrawsBandAndLeftBarOnlyOnThatRow()
    {
        var grid = RenderExecutionLine();

        // 竖条在 TextView 的左缘（绝对坐标要加上行号栏宽度），底色带在其右侧。
        var barRows = grid.FindRows(0, 80, BarColor);
        var bandRows = grid.FindRows(80, 400, BandColor);

        Assert.True(barRows.Count > 0, "行首竖条没有被画出来。" + grid.Describe());
        Assert.Equal(barRows, bandRows);

        // 连续一段才算一整行：少于 8 像素高说明只画到了行的边。
        Assert.True(barRows.Count >= 8, $"高亮只有 {barRows.Count} 像素高，行高异常。");

        // 高亮的上下邻居必须是普通底色，否则就是把整块编辑器都染了。
        Assert.DoesNotContain(barRows[0] - 1, barRows);
        Assert.DoesNotContain(barRows[^1] + 1, barRows);
    }

    /// <summary>查找命中：<c>SearchMatchBrush</c>（#332F6FEB 叠白底）与当前命中（#662F6FEB）的实测色。</summary>
    private static readonly (byte R, byte G, byte B) MatchColor = (213, 226, 251);

    private static readonly (byte R, byte G, byte B) CurrentMatchColor = (172, 197, 247);

    [Fact]
    public void SearchMatchDrawsBlocksOnlyOnMatchedLines()
    {
        var grid = RenderSearchMatches();

        // 第 1 行没有任何标记，必须保持纯白；第 2 行是普通命中，第 3 行是当前命中。
        var matchRows = grid.FindRows(0, 420, MatchColor);
        var currentRows = grid.FindRows(0, 420, CurrentMatchColor);

        Assert.True(matchRows.Count >= 8, "普通命中的色块没有画出来。" + grid.Describe());
        Assert.True(currentRows.Count >= 8, "当前命中的色块没有画出来。" + grid.Describe());

        // 两块的"行集合"必须不相交：同一行同时出现两种色说明"当前命中"没单独取色。
        // 注意不能比较末元素——文字抗锯齿的个别像素会落在远处，只影响边界不影响归属。
        Assert.Empty(matchRows.Intersect(currentRows));
        Assert.True(matchRows.Min() < currentRows.Min(), "两块色块的上下顺序反了。");
        Assert.True(matchRows.Min() > 8, "第一行不该被染色，说明整块编辑器都被铺上了底色。");
    }

    private static PixelGrid RenderSearchMatches()
    {
        PixelGrid? result = null;
        RunOnSta(() =>
        {
            var theme = LoadTheme("LightTheme");
            var editor = new TextEditor
            {
                Width = 420,
                Height = 160,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
                Text = string.Join('\n', Enumerable.Range(1, 8).Select(index => $"var value{index} = {index};")),
            };

            var service = new TextMarkerService(editor, key => theme[key] as Brush);

            // 标记要在布局之前建好：离屏渲染不会为「布局后新加的标记」重跑一遍绘制。
            var normal = editor.Document.GetLineByNumber(2);
            service.Create(normal.Offset, normal.Length, TextMarkerType.SearchMatch);
            var current = editor.Document.GetLineByNumber(3);
            service.Create(current.Offset, current.Length, TextMarkerType.SearchMatchCurrent);

            var host = new System.Windows.Controls.Grid { Width = 420, Height = 160, Background = Brushes.White };
            host.Children.Add(editor);
            host.Measure(new Size(420, 160));
            host.Arrange(new Rect(0, 0, 420, 160));
            host.UpdateLayout();

            var bitmap = new RenderTargetBitmap(420, 160, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(host);
            bitmap.Freeze();
            Save(bitmap, "search-match-wpf.png");
            result = PixelGrid.From(bitmap);
        });

        Assert.NotNull(result);
        return result!;
    }

    private static PixelGrid RenderExecutionLine()
    {
        PixelGrid? result = null;
        RunOnSta(() =>
        {
            var theme = LoadTheme("LightTheme");
            var editor = new TextEditor
            {
                Width = 420,
                Height = 160,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
                Text = string.Join('\n', Enumerable.Range(1, 8).Select(index => $"var value{index} = {index};")),
            };

            var service = new TextMarkerService(editor, key => theme[key] as Brush);

            // 标记要在布局之前建好：离屏渲染不会为「布局后新加的标记」重跑一遍绘制。
            var line = editor.Document.GetLineByNumber(3);
            service.Create(line.Offset, line.Length, TextMarkerType.ExecutionLine);

            // 显式限定：LinqCode.UI 里有同名的 Grid 命名空间，直接写 Grid 会被解析成命名空间。
            var host = new System.Windows.Controls.Grid { Width = 420, Height = 160, Background = Brushes.White };
            host.Children.Add(editor);
            host.Measure(new Size(420, 160));
            host.Arrange(new Rect(0, 0, 420, 160));
            host.UpdateLayout();

            var bitmap = new RenderTargetBitmap(420, 160, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(host);
            bitmap.Freeze();
            Save(bitmap, "exec-line-wpf.png");
            result = PixelGrid.From(bitmap);
        });

        Assert.NotNull(result);
        return result!;
    }

    /// <summary>把渲染结果落盘，作为「高亮到底长什么样」的可查证据。</summary>
    private static void Save(BitmapSource bitmap, string fileName)
    {
        try
        {
            var directory = System.IO.Path.Combine(RepositoryRoot(), "artifacts", "screens");
            System.IO.Directory.CreateDirectory(directory);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = System.IO.File.Create(System.IO.Path.Combine(directory, fileName));
            encoder.Save(stream);
        }
        catch (System.IO.IOException)
        {
            // 证据文件落盘失败不该让验收测试变红：断言看的是内存里的位图。
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string RepositoryRoot()
    {
        var directory = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !System.IO.File.Exists(System.IO.Path.Combine(directory.FullName, "LinqCode.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? AppContext.BaseDirectory;
    }

    private static ResourceDictionary LoadTheme(string theme)
    {
        Application.ResourceAssembly ??= typeof(QuickInfoPopup).Assembly;
        return new ResourceDictionary
        {
            Source = new Uri($"/LinqCode.UI;component/Themes/{theme}.xaml", UriKind.Relative),
        };
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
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
            throw new InvalidOperationException("离屏渲染失败：" + failure.Message, failure);
        }
    }

    /// <summary>渲染结果的像素快照：只保留「某列上哪些行是这个颜色」这一种查询。</summary>
    private sealed class PixelGrid
    {
        private readonly int _width;
        private readonly int _height;
        private readonly byte[] _pixels;

        private PixelGrid(int width, int height, byte[] pixels)
        {
            _width = width;
            _height = height;
            _pixels = pixels;
        }

        public static PixelGrid From(BitmapSource bitmap)
        {
            var stride = bitmap.PixelWidth * 4;
            var pixels = new byte[stride * bitmap.PixelHeight];
            bitmap.CopyPixels(pixels, stride, 0);
            return new PixelGrid(bitmap.PixelWidth, bitmap.PixelHeight, pixels);
        }

        /// <summary>失败时用：把前 8 行、x=0..2 的像素打出来，判断「没画」还是「画在别处」。</summary>
        public string Describe()
        {
            var builder = new System.Text.StringBuilder();
            for (var y = 0; y < Math.Min(8, _height); y++)
            {
                builder.Append($"\n y={y}: ");
                for (var x = 0; x < 3; x++)
                {
                    var offset = (y * _width + x) * 4;
                    builder.Append($"({_pixels[offset + 2]},{_pixels[offset + 1]},{_pixels[offset]}) ");
                }
            }

            return builder.ToString();
        }

        /// <summary>在 [x0, x1) 区间里找某颜色出现的行；返回行号（每行最多记一次）。</summary>
        public List<int> FindRows(int x0, int x1, (byte R, byte G, byte B) color)
        {
            var rows = new List<int>();
            for (var y = 0; y < _height; y++)
            {
                for (var x = x0; x < Math.Min(x1, _width); x++)
                {
                    var offset = (y * _width + x) * 4;
                    if (Math.Abs(_pixels[offset + 2] - color.R) <= 8
                        && Math.Abs(_pixels[offset + 1] - color.G) <= 8
                        && Math.Abs(_pixels[offset] - color.B) <= 8)
                    {
                        rows.Add(y);
                        break;
                    }
                }
            }

            return rows;
        }
    }
}
