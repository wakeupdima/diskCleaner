namespace DiskCleaner.Core;

/// <summary>
/// Обходит папку параллельно и строит дерево <see cref="FileNode"/> с размерами.
/// Счётчики прогресса можно читать из другого потока во время сканирования.
/// </summary>
public sealed class DiskScanner
{
    private const int ParallelDepth = 3;

    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        // По умолчанию пропускаются скрытые и системные файлы, а они часто занимают много места.
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    private long _filesScanned;
    private long _directoriesScanned;
    private long _bytesScanned;
    private volatile string _currentPath = "";

    public long FilesScanned => Interlocked.Read(ref _filesScanned);
    public long DirectoriesScanned => Interlocked.Read(ref _directoriesScanned);
    public long BytesScanned => Interlocked.Read(ref _bytesScanned);
    public string CurrentPath => _currentPath;

    public Task<FileNode> ScanAsync(string rootPath, bool addDriveSummary = true, CancellationToken cancellationToken = default) =>
        Task.Run(() => Scan(rootPath, addDriveSummary, cancellationToken), cancellationToken);

    /// <param name="addDriveSummary">
    /// Если сканируется корень диска — добавить виртуальные узлы «Свободно» и «Скрыто системой».
    /// </param>
    public FileNode Scan(string rootPath, bool addDriveSummary = true, CancellationToken cancellationToken = default)
    {
        rootPath = Path.GetFullPath(rootPath);
        if (!Directory.Exists(rootPath))
            throw new DirectoryNotFoundException(rootPath);

        _filesScanned = _directoriesScanned = _bytesScanned = 0;
        var root = new FileNode(rootPath, NodeKind.Directory);
        ScanDirectory(root, rootPath, 0, cancellationToken);

        if (addDriveSummary && IsDriveRoot(rootPath))
            AddDriveSummary(root, rootPath);

        return root;
    }

    private void ScanDirectory(FileNode node, string path, int depth, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _currentPath = path;

        var subdirs = new List<(FileNode Node, string Path)>();
        long files = 0, bytes = 0;
        try
        {
            foreach (var info in new DirectoryInfo(path).EnumerateFileSystemInfos("*", Options))
            {
                if (info is DirectoryInfo)
                {
                    // Точки соединения и символические ссылки ведут в уже посчитанные места
                    // (или образуют циклы) — их не обходим.
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;
                    var child = new FileNode(info.Name, NodeKind.Directory);
                    node.AddChild(child);
                    subdirs.Add((child, info.FullName));
                }
                else if (info is FileInfo file)
                {
                    long length;
                    try { length = file.Length; }
                    catch (IOException) { length = 0; }
                    node.AddChild(FileNode.CreateFile(file.Name, length));
                    files++;
                    bytes += length;
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            node.HasInaccessibleItems = true;
        }

        Interlocked.Add(ref _filesScanned, files);
        Interlocked.Add(ref _bytesScanned, bytes);
        Interlocked.Increment(ref _directoriesScanned);

        if (depth < ParallelDepth && subdirs.Count > 1)
        {
            Parallel.ForEach(
                subdirs,
                new ParallelOptions { CancellationToken = ct },
                d => ScanDirectory(d.Node, d.Path, depth + 1, ct));
        }
        else
        {
            foreach (var d in subdirs)
                ScanDirectory(d.Node, d.Path, depth + 1, ct);
        }

        node.RecomputeFromChildren();
        foreach (var d in subdirs)
            node.HasInaccessibleItems |= d.Node.HasInaccessibleItems;
    }

    public static bool IsDriveRoot(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        return root is not null && string.Equals(
            full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
    }

    private static void AddDriveSummary(FileNode root, string rootPath)
    {
        DriveInfo drive;
        try
        {
            drive = new DriveInfo(rootPath);
            if (!drive.IsReady)
                return;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return;
        }

        long used = drive.TotalSize - drive.TotalFreeSpace;
        long hidden = used - root.Size;

        if (hidden > 0)
            root.AddChild(FileNode.CreateVirtual("Скрыто системой", NodeKind.Unaccounted, hidden));
        if (drive.TotalFreeSpace > 0)
            root.AddChild(FileNode.CreateVirtual("Свободно", NodeKind.FreeSpace, drive.TotalFreeSpace));

        // Виртуальные узлы входят в размер, но не в состав по типам и счётчики файлов.
        root.RecomputeFromChildren();
    }
}
