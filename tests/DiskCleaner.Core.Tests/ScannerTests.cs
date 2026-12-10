using DiskCleaner.Core;

namespace DiskCleaner.Core.Tests;

public sealed class ScannerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dc-test-" + Guid.NewGuid().ToString("N"));

    public ScannerTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Videos", "Trip"));
        Directory.CreateDirectory(Path.Combine(_root, "Docs"));
        File.WriteAllBytes(Path.Combine(_root, "Videos", "Trip", "a.mp4"), new byte[5000]);
        File.WriteAllBytes(Path.Combine(_root, "Videos", "b.mkv"), new byte[3000]);
        File.WriteAllBytes(Path.Combine(_root, "Docs", "report.pdf"), new byte[700]);
        File.WriteAllBytes(Path.Combine(_root, "notes.txt"), new byte[300]);
        File.WriteAllBytes(Path.Combine(_root, "photo.JPG"), new byte[1000]);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Scan_builds_sorted_tree_with_sizes_and_categories()
    {
        var scanner = new DiskScanner();
        var root = scanner.Scan(_root);

        Assert.Equal(10_000, root.Size);
        Assert.Equal(5, root.FileCount);
        Assert.Equal(3, root.DirectoryCount);
        Assert.Equal(5, scanner.FilesScanned);
        Assert.Equal(10_000, scanner.BytesScanned);

        Assert.Equal(new[] { "Videos", "photo.JPG", "Docs", "notes.txt" }, root.Children.Select(c => c.Name));
        Assert.Equal(FileCategory.Video, root.Category);
        Assert.Equal(8000, root.CategorySizes![(int)FileCategory.Video]);
        Assert.Equal(1000, root.CategorySizes![(int)FileCategory.Images]);
        Assert.Equal(1000, root.CategorySizes![(int)FileCategory.Documents]);

        var trip = root.Children[0].Children.Single(c => c.Name == "Trip");
        Assert.Equal(Path.Combine(_root, "Videos", "Trip"), trip.FullPath);
    }

    [Fact]
    public void Detach_updates_sizes_up_the_tree()
    {
        var root = new DiskScanner().Scan(_root);
        var videos = root.Children[0];
        var trip = videos.Children.Single(c => c.Name == "Trip");

        trip.Detach();

        Assert.Equal(3000, videos.Size);
        Assert.Equal(5000, root.Size);
        Assert.Equal(3000, root.CategorySizes![(int)FileCategory.Video]);
        Assert.Equal(4, root.FileCount);
        Assert.Null(trip.Parent);
    }

    [Fact]
    public void SizeOf_and_LargestFiles_respect_category()
    {
        var root = new DiskScanner().Scan(_root);
        var videos = root.Children.Single(c => c.Name == "Videos");

        Assert.Equal(8000, videos.SizeOf(FileCategory.Video));
        Assert.Equal(0, videos.SizeOf(FileCategory.Documents));
        Assert.Equal(10_000, root.SizeOf(null));

        Assert.Equal(new[] { "a.mp4", "b.mkv" }, root.LargestFiles(FileCategory.Video, 10).Select(f => f.Name));
        Assert.Equal(new[] { "a.mp4", "b.mkv", "photo.JPG" }, root.LargestFiles(null, 3).Select(f => f.Name));
        Assert.Single(root.LargestFiles(FileCategory.Images, 10));
    }

    [Fact]
    public void Scan_can_be_cancelled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => new DiskScanner().Scan(_root, cancellationToken: cts.Token));
    }

    [Theory]
    [InlineData("movie.MKV", FileCategory.Video)]
    [InlineData("pagefile.sys", FileCategory.System)]
    [InlineData("setup.exe", FileCategory.Programs)]
    [InlineData("backup.7z", FileCategory.Archives)]
    [InlineData("README", FileCategory.Other)]
    public void Classify_by_extension(string name, FileCategory expected) =>
        Assert.Equal(expected, FileCategories.Classify(name));

    [Fact]
    public void Formats_sizes_in_russian()
    {
        Assert.Equal("512 Б", SizeFormatter.Format(512));
        Assert.Equal("1,5 КБ", SizeFormatter.Format(1536));
        Assert.Equal("12,3 ГБ", SizeFormatter.Format((long)(12.3 * 1024 * 1024 * 1024)));
        Assert.Equal("25 %", SizeFormatter.Percent(1, 4));
    }
}
