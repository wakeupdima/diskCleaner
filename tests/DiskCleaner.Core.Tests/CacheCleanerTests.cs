using DiskCleaner.Core;

namespace DiskCleaner.Core.Tests;

public sealed class CacheCleanerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dc-clean-" + Guid.NewGuid().ToString("N"));
    private readonly string _cache;
    private readonly string _outside;

    public CacheCleanerTests()
    {
        _cache = Path.Combine(_root, "App", "Cache");
        _outside = Path.Combine(_root, "Important");
        Directory.CreateDirectory(Path.Combine(_cache, "sub", "deeper"));
        Directory.CreateDirectory(_outside);
        Write(Path.Combine(_cache, "a.tmp"), 1000, daysOld: 10);
        Write(Path.Combine(_cache, "sub", "b.tmp"), 500, daysOld: 10);
        Write(Path.Combine(_cache, "sub", "deeper", "c.tmp"), 250, daysOld: 10);
        Write(Path.Combine(_cache, "fresh.tmp"), 4000, daysOld: 0);
        Write(Path.Combine(_outside, "keep.docx"), 100, daysOld: 10);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static void Write(string path, int size, int daysOld)
    {
        File.WriteAllBytes(path, new byte[size]);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-daysOld).AddMinutes(-1));
    }

    private CleanupTarget Target(TimeSpan minAge = default, params string[] paths) => new()
    {
        Id = "test",
        Name = "test",
        Description = "",
        Paths = paths.Length > 0 ? paths : new[] { _cache },
        MinAge = minAge,
    };

    [Fact]
    public void Measure_counts_files_and_does_not_delete()
    {
        var stats = CacheCleaner.Measure(Target());
        Assert.Equal(5750, stats.Bytes);
        Assert.Equal(4, stats.Files);
        Assert.True(File.Exists(Path.Combine(_cache, "a.tmp")));
    }

    [Fact]
    public void Clean_removes_contents_but_keeps_root_folder()
    {
        var stats = CacheCleaner.Clean(Target());
        Assert.Equal(5750, stats.Bytes);
        Assert.Equal(4, stats.Files);
        Assert.True(Directory.Exists(_cache));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_cache));
        Assert.True(File.Exists(Path.Combine(_outside, "keep.docx")));
    }

    [Fact]
    public void Fresh_files_are_kept_when_min_age_is_set()
    {
        var stats = CacheCleaner.Clean(Target(TimeSpan.FromDays(1)));
        Assert.Equal(1750, stats.Bytes);
        Assert.True(File.Exists(Path.Combine(_cache, "fresh.tmp")));
        Assert.Equal(4000, CacheCleaner.Measure(Target()).Bytes);
    }

    [Fact]
    public void Does_not_follow_links_out_of_the_cache()
    {
        Directory.CreateSymbolicLink(Path.Combine(_cache, "link"), _outside);
        CacheCleaner.Clean(Target());
        Assert.True(File.Exists(Path.Combine(_outside, "keep.docx")));
    }

    [Fact]
    public void Wildcards_expand_to_every_profile()
    {
        foreach (var profile in new[] { "Default", "Profile 1" })
        {
            var dir = Path.Combine(_root, "Browser", "User Data", profile, "Cache");
            Directory.CreateDirectory(dir);
            Write(Path.Combine(dir, "data_1"), 300, daysOld: 3);
        }
        Directory.CreateDirectory(Path.Combine(_root, "Browser", "User Data", "Empty"));

        var target = Target(default, Path.Combine(_root, "Browser", "User Data", "*", "Cache"));
        Assert.Equal(2, CacheCleaner.ResolveRoots(target).Count);
        Assert.Equal(600, CacheCleaner.Measure(target).Bytes);
    }

    [Fact]
    public void Nested_and_duplicate_roots_are_counted_once()
    {
        var target = Target(default, _cache, Path.Combine(_cache, "sub"), _cache + Path.DirectorySeparatorChar);
        Assert.Single(CacheCleaner.ResolveRoots(target));
        Assert.Equal(5750, CacheCleaner.Measure(target).Bytes);
    }

    [Fact]
    public void Refuses_dangerous_roots()
    {
        Assert.False(CacheCleaner.IsSafeRoot(Path.GetPathRoot(_root)!));
        Assert.False(CacheCleaner.IsSafeRoot(Path.Combine(Path.GetPathRoot(_root)!, "Windows")));
        Assert.False(CacheCleaner.IsSafeRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
        Assert.True(CacheCleaner.IsSafeRoot(_cache));
    }

    [Fact]
    public void Missing_folders_are_ignored()
    {
        var stats = CacheCleaner.Clean(Target(default, Path.Combine(_root, "nope")));
        Assert.Equal(new CleanupStats(0, 0, 0), stats);
    }

    [Fact]
    public void Windows_targets_are_well_formed()
    {
        var targets = CleanupTargets.ForWindows();
        Assert.Equal(targets.Count, targets.Select(t => t.Id).Distinct().Count());
        Assert.All(targets, t => Assert.NotEmpty(t.Paths));
    }
}
