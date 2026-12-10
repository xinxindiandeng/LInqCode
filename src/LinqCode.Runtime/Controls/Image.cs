using System.Globalization;
using System.Text;
using LinqCode.Core.Results;

namespace LINQPad.Controls;

/// <summary>图片控件（参考实现的 <c>Image</c>）：<c>&lt;img&gt;</c>，源可以是字节、本地路径或 URI。</summary>
/// <remarks>
/// 【本地图片内嵌成 data URI】与 <c>Util.Image</c> 同一条路：读字节 → 嗅探 MIME → base64 内嵌。
/// 不走临时文件，因为结果 HTML 可能被导出，临时路径一失效图就没了。
/// <para>
/// 【不接受远程地址】结果区 WebView 没有出网白名单，给它一个 <c>http:</c> 图片地址就等于
/// 让脚本能悄悄向任意主机发请求。本仓库的口径是「出网只允许 AI 与 NuGet」，
/// 所以这里直接拒绝，并提示改用本地文件。<c>Src</c> 属性是例外：它是「原样写进 src」的逃生口，
/// 由脚本作者自己负责。
/// </para>
/// <para>
/// 【体积】见 <see cref="ImagePayload.MaxBytes"/>：base64 会让载荷增大约 1/3，
/// 而同一份结果会同时存在于结果块、跨进程载荷与 WebView 文档里，超限直接抛异常而不是静默截断
/// —— 控件没有「降级成一行文字」的位置。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// new Image(@"C:\pics\shot.png", ScaleMode.ResizeTo(480, null)).Dump();
/// </code>
/// </example>
public class Image : Control
{
    private ScaleMode _scaleMode = ScaleMode.SystemDefault;

    /// <summary>空图片（通常随后设 <see cref="Src"/>）。</summary>
    public Image()
        : base("img") => ApplyScale();

    /// <summary>用图片字节构造。</summary>
    /// <param name="imageData">PNG / JPEG / GIF / BMP / WebP 的字节。</param>
    /// <param name="scaleMode">缩放策略。</param>
    public Image(byte[] imageData, ScaleMode scaleMode)
        : this()
    {
        ImageData = imageData;
        ScaleMode = scaleMode;
    }

    /// <summary>用本地路径或 <c>file:</c> URI 构造。</summary>
    /// <param name="pathOrUri">本地路径或 <c>file:</c> URI。</param>
    /// <param name="scaleMode">缩放策略。</param>
    public Image(string pathOrUri, ScaleMode scaleMode)
        : this()
    {
        ImageData = pathOrUri;
        ScaleMode = scaleMode;
    }

    /// <summary>用 <c>file:</c> URI 构造。</summary>
    /// <param name="uri">本地文件 URI。</param>
    /// <param name="scaleMode">缩放策略。</param>
    public Image(Uri uri, ScaleMode scaleMode)
        : this()
    {
        ImageData = uri;
        ScaleMode = scaleMode;
    }

    /// <summary>用任意受支持的图片源构造（字节 / 路径 / URI / data URI）。</summary>
    /// <param name="imageData">图片源。</param>
    /// <param name="scaleMode">缩放策略。</param>
    public Image(object imageData, ScaleMode scaleMode)
        : this()
    {
        ImageData = imageData;
        ScaleMode = scaleMode;
    }

    /// <summary>图片源：<c>byte[]</c> / 本地路径 / <see cref="Uri"/> / <c>data:</c> 字符串。</summary>
    public object? ImageData { get; set; }

    /// <summary>缩放策略。赋值后会立刻改写 <c>max-width</c> / <c>max-height</c>。</summary>
    public ScaleMode ScaleMode
    {
        get => _scaleMode;
        set
        {
            _scaleMode = value;
            ApplyScale();
        }
    }

    /// <summary>直接写进 <c>src</c> 的地址。</summary>
    /// <remarks>
    /// 逃生口：设了它就完全跳过 <see cref="ImageData"/> 的解析与校验，
    /// 写什么进 HTML 就是什么（包括远程地址）。不设时按 <see cref="ImageData"/> 解析。
    /// </remarks>
    public string Src { get; set; } = string.Empty;

    /// <summary>显示宽度（像素）；<c>0</c> 表示不写宽度属性。</summary>
    public int Width { get; set; }

    /// <summary>显示高度（像素）；<c>0</c> 表示不写高度属性。</summary>
    public int Height { get; set; }

    /// <inheritdoc />
    protected override void RenderElement(StringBuilder builder)
    {
        builder.Append("<img");
        RenderAttributesWithCommon(builder);
        builder.Append(" />");
    }

    /// <inheritdoc />
    protected override void RenderAttributes(StringBuilder builder, HashSet<string> written)
    {
        var src = Src.Length > 0 ? Src : Resolve(ImageData);
        if (src.Length > 0)
        {
            AppendIfNew(builder, written, "src", src);
        }

        if (Width > 0)
        {
            AppendIfNew(builder, written, "width", Width.ToString(CultureInfo.InvariantCulture));
        }

        if (Height > 0)
        {
            AppendIfNew(builder, written, "height", Height.ToString(CultureInfo.InvariantCulture));
        }

        AppendIfNew(builder, written, "alt", "image");
    }

    /// <summary>把图片源解析成可放进 <c>src</c> 的字符串。</summary>
    private static string Resolve(object? data) => data switch
    {
        null => string.Empty,
        byte[] bytes => ToDataUri(bytes),
        Uri uri => FromUri(uri),
        string text => FromString(text),
        _ => throw new ArgumentException(
            $"不支持的图片源类型 {data.GetType().Name}；可用 byte[] / 本地路径 / Uri。",
            nameof(data)),
    };

    private static string FromUri(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsFile)
        {
            throw new ArgumentException(
                $"只支持本地文件（file: URI），收到 {uri.Scheme}: 地址；结果区不加载远程图片。",
                nameof(uri));
        }

        return ToDataUri(ReadFile(uri.LocalPath));
    }

    private static string FromString(string pathOrUri)
    {
        if (pathOrUri.Length == 0)
        {
            return string.Empty;
        }

        // 已经是内嵌载荷，原样用。
        if (pathOrUri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return pathOrUri;
        }

        if (Uri.TryCreate(pathOrUri, UriKind.Absolute, out var uri) && !uri.IsFile)
        {
            throw new ArgumentException(
                $"只支持本地文件，收到 {uri.Scheme}: 地址；结果区不加载远程图片。",
                nameof(pathOrUri));
        }

        if (File.Exists(pathOrUri))
        {
            return ToDataUri(ReadFile(pathOrUri));
        }

        throw new FileNotFoundException(
            "找不到图片文件；只支持本地路径、file: URI 或 data: 内嵌载荷。",
            pathOrUri);
    }

    private static byte[] ReadFile(string path)
    {
        var length = new FileInfo(path).Length;
        if (length > ImagePayload.MaxBytes)
        {
            throw new ArgumentException(ImagePayload.DescribeLimit(length), nameof(path));
        }

        return File.ReadAllBytes(path);
    }

    private static string ToDataUri(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length == 0)
        {
            throw new ArgumentException("图片数据为空。", nameof(bytes));
        }

        if (bytes.Length > ImagePayload.MaxBytes)
        {
            throw new ArgumentException(ImagePayload.DescribeLimit(bytes.Length), nameof(bytes));
        }

        var mime = Util.SniffImageMime(bytes)
            ?? throw new ArgumentException("无法识别的图片格式（支持 PNG / JPEG / GIF / BMP / WebP）。", nameof(bytes));

        return "data:" + mime + ";base64," + Convert.ToBase64String(bytes);
    }

    private void ApplyScale()
    {
        if (_scaleMode.IsUnscaled)
        {
            Styles["max-width"] = null;
            Styles["max-height"] = null;
            return;
        }

        var width = _scaleMode.Width;
        var height = _scaleMode.Height;
        Styles["max-width"] = width is > 0
            ? width.Value.ToString(CultureInfo.InvariantCulture) + "px"
            : "100%";
        Styles["max-height"] = height is > 0
            ? height.Value.ToString(CultureInfo.InvariantCulture) + "px"
            : null;
    }
}
