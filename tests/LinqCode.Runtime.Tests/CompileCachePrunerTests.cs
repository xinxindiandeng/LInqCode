using LinqCode.Runtime.Compilation;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class CompileCachePrunerTests
{
    [Fact]
    public void PruneRemovesStaleEntriesAndKeepsRecentOnes()
    {
        var root = CreateRoot();
        try
        {
            var newest = CreateEntry(root, "newest", DateTime.UtcNow);
            var recent = CreateEntry(root, "recent", DateTime.UtcNow.AddHours(-1));
            var stale = CreateEntry(root, "stale", DateTime.UtcNow.AddDays(-40));

            var deleted = CompileCachePruner.Prune(
                root,
                TimeSpan.FromDays(30),
                maxBytes: 1_000_000,
                keepRecent: 1);

            Assert.Equal(1, deleted);
            Assert.True(Directory.Exists(newest));
            Assert.True(Directory.Exists(recent));
            Assert.False(Directory.Exists(stale));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void PruneDropsOldestEntriesWhenCapacityExceeded()
    {
        var root = CreateRoot();
        try
        {
            var newest = CreateEntry(root, "newest", DateTime.UtcNow);
            var older = CreateEntry(root, "older", DateTime.UtcNow.AddMinutes(-1));

            var deleted = CompileCachePruner.Prune(
                root,
                TimeSpan.FromDays(30),
                maxBytes: 150,
                keepRecent: 1);

            Assert.Equal(1, deleted);
            Assert.True(Directory.Exists(newest));
            Assert.False(Directory.Exists(older));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "lp-prune", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static string CreateEntry(string root, string name, DateTime lastWrite)
    {
        var directory = Path.Combine(root, name);
        Directory.CreateDirectory(directory);
        var assembly = Path.Combine(directory, "query.dll");
        File.WriteAllBytes(assembly, new byte[100]);
        File.SetLastWriteTimeUtc(assembly, lastWrite);
        return directory;
    }
}
