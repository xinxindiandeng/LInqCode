using LinqCode.Abstractions.Storage;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 路径越界判定的边界测试。
/// </summary>
/// <remarks>
/// <see cref="PathSafety.IsUnderRoot"/> 原来在记忆 / 会话 / 技能三个存储里各有一份逐字相同的拷贝，
/// 收敛后由这里统一守口径。判错的方向有两种，都致命：
/// 放行越界路径 = 安全漏洞；拒绝正常路径 = 功能坏掉。所以边界逐条钉住。
/// </remarks>
public sealed class PathSafetyTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "linqcode-pathsafety-" + Guid.NewGuid().ToString("N"));

    public PathSafetyTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void AcceptsDirectChildAndDeeperDescendant()
    {
        var root = Path.Combine(_dir, "sandbox");

        Assert.True(PathSafety.IsUnderRoot(root, Path.Combine(root, "a.txt")));
        Assert.True(PathSafety.IsUnderRoot(root, Path.Combine(root, "sub", "deep", "b.txt")));
    }

    [Fact]
    public void AcceptsRootWithTrailingSeparator()
    {
        var root = Path.Combine(_dir, "sandbox");

        // 调用方传进来的 root 常带尾分隔符（Path.Combine + 拼接的结果），不能被判成越界。
        Assert.True(PathSafety.IsUnderRoot(root + Path.DirectorySeparatorChar, Path.Combine(root, "a.txt")));
    }

    /// <summary>
    /// 前缀比较必须带分隔符：<c>.../data</c> 与 <c>.../data-other</c> 有公共前缀，但不是父子关系。
    /// 原实现补了分隔符所以是对的，这条用例防以后有人「简化」成裸 StartsWith。
    /// </summary>
    [Fact]
    public void RejectsSiblingWhoseNameSharesThePrefix()
    {
        var root = Path.Combine(_dir, "data");
        var sibling = Path.Combine(_dir, "data-other", "a.txt");

        Assert.False(PathSafety.IsUnderRoot(root, sibling));
    }

    [Fact]
    public void RejectsParentTraversal()
    {
        var root = Path.Combine(_dir, "sandbox");

        // GetFullPath 会把 .. 词法规整掉，规整后落在 root 之外，前缀自然不匹配。
        Assert.False(PathSafety.IsUnderRoot(root, Path.Combine(root, "..", "outside.txt")));
        Assert.False(PathSafety.IsUnderRoot(root, Path.Combine(root, "sub", "..", "..", "outside.txt")));
    }

    [Fact]
    public void AcceptsTraversalThatStaysInside()
    {
        var root = Path.Combine(_dir, "sandbox");

        // 「先 .. 再回来」不构成越界，拒掉它会让合法的相对引用失效。
        Assert.True(PathSafety.IsUnderRoot(root, Path.Combine(root, "sub", "..", "a.txt")));
    }

    /// <summary>root 自身不算「在 root 之下」。三个调用点传的都是拼出来的文件/子目录，不受影响。</summary>
    [Fact]
    public void RejectsRootItself()
    {
        var root = Path.Combine(_dir, "sandbox");

        Assert.False(PathSafety.IsUnderRoot(root, root));
        Assert.False(PathSafety.IsUnderRoot(root, root + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void RejectsBlankInputs()
    {
        var root = Path.Combine(_dir, "sandbox");

        Assert.False(PathSafety.IsUnderRoot(string.Empty, Path.Combine(root, "a.txt")));
        Assert.False(PathSafety.IsUnderRoot("   ", Path.Combine(root, "a.txt")));
        Assert.False(PathSafety.IsUnderRoot(root, string.Empty));
        Assert.False(PathSafety.IsUnderRoot(root, "   "));
    }

    /// <summary>
    /// 非法路径要判 false，而不是把 <see cref="Path.GetFullPath(string)"/> 的异常抛出去。
    /// 调用点全是 <c>if (!IsUnderRoot(..)) throw</c> 的形状，抛异常等于把安全判定变成崩溃点。
    /// </summary>
    [Fact]
    public void RejectsPathWithNulCharacterWithoutThrowing()
    {
        var root = Path.Combine(_dir, "sandbox");

        Assert.False(PathSafety.IsUnderRoot(root, "bad\0path.txt"));
    }

    /// <summary>
    /// 大小写敏感性跟随文件系统。
    /// </summary>
    /// <remarks>
    /// 原实现硬编码 <see cref="StringComparison.OrdinalIgnoreCase"/>，在 Linux 上会把
    /// <c>/root/SECRET</c> 判成 <c>/root/secret</c> 的子路径——等于把越界判定反过来用。
    /// 这条用例的方向性断言在两个平台上都成立：Windows/macOS 必须接受，Linux 必须拒绝。
    /// </remarks>
    [Fact]
    public void CaseSensitivityFollowsTheFileSystem()
    {
        var root = Path.Combine(_dir, "case-root");
        var differentCase = Path.Combine(_dir, "CASE-ROOT", "a.txt");

        var expected = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
        Assert.Equal(expected, PathSafety.IsUnderRoot(root, differentCase));
    }
}
