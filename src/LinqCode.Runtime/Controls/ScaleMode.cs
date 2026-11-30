namespace LINQPad.Controls;

/// <summary>
/// 图片的缩放策略（参考实现的 <c>ScaleMode</c>）：沿用系统默认、不缩放，或缩放到给定尺寸。
/// </summary>
/// <remarks>
/// 【为什么是 struct】参考实现里它是个值类型（<c>ValueType</c> 子类），可以当常量比较、可以赋默认值。
/// 做成不可变 struct 之后 <c>image.ScaleMode = ScaleMode.Unscaled</c> 与
/// <c>image.ScaleMode = ScaleMode.ResizeTo(320, null)</c> 两条写法都成立。
/// <para>
/// 【命名空间差异】参考实现把它放在**全局命名空间**（<c>ScaleMode</c> 不需要任何 using），
/// 这里放在 <c>LINQPad.Controls</c>。差别只在「脚本是否写了 <c>using LINQPad.Controls;</c>」——
/// 而用到它的 <c>Image</c> 本来就在这个命名空间里，实际不受影响；
/// 反过来把 <c>ScaleMode</c> 塞进全局命名空间，会跟使用方自己的同名类型撞车。
/// </para>
/// </remarks>
public readonly struct ScaleMode : IEquatable<ScaleMode>
{
    private readonly bool _unscaled;
    private readonly int? _width;
    private readonly int? _height;

    private ScaleMode(bool unscaled, int? width, int? height)
    {
        _unscaled = unscaled;
        _width = width;
        _height = height;
    }

    /// <summary>跟随结果区的默认缩放（等比缩到可用宽度）。</summary>
    public static ScaleMode SystemDefault => default;

    /// <summary>按图片自身像素尺寸显示，不做缩放。</summary>
    public static ScaleMode Unscaled => new(unscaled: true, width: null, height: null);

    /// <summary>缩放到给定尺寸；任一维传 <see langword="null"/> 表示该维不限。</summary>
    /// <param name="width">最大宽度（像素）。</param>
    /// <param name="height">最大高度（像素）。</param>
    public static ScaleMode ResizeTo(int? width, int? height) => new(unscaled: false, width, height);

    /// <summary>是否「不缩放」。</summary>
    public bool IsUnscaled => _unscaled;

    /// <summary>缩放后的最大宽度；未指定时为 <see langword="null"/>。</summary>
    public int? Width => _width;

    /// <summary>缩放后的最大高度；未指定时为 <see langword="null"/>。</summary>
    public int? Height => _height;

    /// <inheritdoc />
    public bool Equals(ScaleMode other) =>
        _unscaled == other._unscaled && _width == other._width && _height == other._height;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ScaleMode other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_unscaled, _width, _height);

    /// <summary>两个缩放策略是否相同。</summary>
    public static bool operator ==(ScaleMode left, ScaleMode right) => left.Equals(right);

    /// <summary>两个缩放策略是否不同。</summary>
    public static bool operator !=(ScaleMode left, ScaleMode right) => !left.Equals(right);

    /// <inheritdoc />
    public override string ToString() =>
        _unscaled
            ? "Unscaled"
            : _width is null && _height is null
                ? "SystemDefault"
                : $"ResizeTo({_width?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "*"}, "
                  + $"{_height?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "*"})";
}
