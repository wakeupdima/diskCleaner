namespace DiskCleaner.Core;

/// <summary>Что можно почистить: набор папок с временными файлами или кэшем.</summary>
public sealed class CleanupTarget
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }

    /// <summary>
    /// Папки, содержимое которых удаляется. В сегментах пути допускаются * и ?
    /// (например, <c>...\User Data\*\Cache</c> — кэш всех профилей браузера).
    /// </summary>
    public required IReadOnlyList<string> Paths { get; init; }

    /// <summary>Маска файлов. По умолчанию — все файлы.</summary>
    public string FilePattern { get; init; } = "*";

    /// <summary>Заходить ли во вложенные папки.</summary>
    public bool Recursive { get; init; } = true;

    /// <summary>Файлы новее этого возраста не трогаем (ими может пользоваться запущенная программа).</summary>
    public TimeSpan MinAge { get; init; } = TimeSpan.Zero;

    /// <summary>Для полной очистки нужны права администратора.</summary>
    public bool RequiresAdmin { get; init; }

    public bool CheckedByDefault { get; init; } = true;
}

/// <param name="Bytes">Размер найденных (при замере) или удалённых (при очистке) файлов.</param>
/// <param name="Files">Количество таких файлов.</param>
/// <param name="Skipped">Файлы, которые не удалось удалить: заняты программой или нет доступа.</param>
public readonly record struct CleanupStats(long Bytes, long Files, long Skipped)
{
    public static CleanupStats operator +(CleanupStats a, CleanupStats b) =>
        new(a.Bytes + b.Bytes, a.Files + b.Files, a.Skipped + b.Skipped);
}

/// <summary>
/// Замер и очистка папок с временными файлами. Удаляет только содержимое папок (сами папки остаются),
/// не переходит по символическим ссылкам и точкам соединения, пропускает занятые файлы.
/// Файлы удаляются насовсем, минуя корзину.
/// </summary>
public static class CacheCleaner
{
    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    /// <summary>Существующие папки цели (с раскрытыми масками), без повторов и опасных путей.</summary>
    public static IReadOnlyList<string> ResolveRoots(CleanupTarget target)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pattern in target.Paths)
        {
            if (string.IsNullOrWhiteSpace(pattern))
                continue;
            foreach (var dir in ExpandPattern(pattern))
            {
                var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
                if (IsSafeRoot(full) && seen.Add(full))
                    result.Add(full);
            }
        }
        // Если одна папка лежит внутри другой — оставляем только внешнюю, чтобы не считать дважды.
        return result
            .Where(r => !result.Any(o => !ReferenceEquals(o, r) && IsInside(r, o)))
            .ToList();
    }

    public static CleanupStats Measure(CleanupTarget target, CancellationToken cancellationToken = default)
    {
        var stats = new CleanupStats();
        var threshold = DateTime.UtcNow - target.MinAge;
        foreach (var root in ResolveRoots(target))
            stats += Walk(root, target, threshold, delete: false, cancellationToken);
        return stats;
    }

    public static CleanupStats Clean(CleanupTarget target, CancellationToken cancellationToken = default)
    {
        var stats = new CleanupStats();
        var threshold = DateTime.UtcNow - target.MinAge;
        foreach (var root in ResolveRoots(target))
            stats += Walk(root, target, threshold, delete: true, cancellationToken);
        return stats;
    }

    private static CleanupStats Walk(string dir, CleanupTarget target, DateTime threshold, bool delete, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        long bytes = 0, files = 0, skipped = 0;
        List<DirectoryInfo> subdirs = new();

        try
        {
            var info = new DirectoryInfo(dir);
            foreach (var file in info.EnumerateFiles(target.FilePattern, Options))
            {
                if (file.LastWriteTimeUtc > threshold)
                    continue;
                long length;
                try { length = file.Length; }
                catch (IOException) { continue; }

                if (!delete)
                {
                    bytes += length;
                    files++;
                    continue;
                }
                try
                {
                    if ((file.Attributes & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint)) == FileAttributes.ReadOnly)
                        file.Attributes &= ~FileAttributes.ReadOnly;
                    file.Delete();
                    bytes += length;
                    files++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    skipped++;
                }
            }

            if (target.Recursive)
            {
                foreach (var sub in info.EnumerateDirectories("*", Options))
                {
                    // Ссылки на другие папки не обходим: они могут вести куда угодно.
                    if ((sub.Attributes & FileAttributes.ReparsePoint) != 0 || sub.LinkTarget is not null)
                        continue;
                    subdirs.Add(sub);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new CleanupStats(bytes, files, skipped + (delete ? 1 : 0));
        }

        var stats = new CleanupStats(bytes, files, skipped);
        foreach (var sub in subdirs)
        {
            stats += Walk(sub.FullName, target, threshold, delete, ct);
            if (delete)
                TryRemoveEmpty(sub);
        }
        return stats;
    }

    private static void TryRemoveEmpty(DirectoryInfo dir)
    {
        try
        {
            if (!dir.EnumerateFileSystemInfos("*", Options).Any())
                dir.Delete(recursive: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Папка занята или не пуста — оставляем.
        }
    }

    /// <summary>Раскрывает * и ? в сегментах пути; возвращает только существующие папки.</summary>
    public static IEnumerable<string> ExpandPattern(string pattern)
    {
        var full = Path.GetFullPath(pattern);
        var root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root))
            return Array.Empty<string>();

        var segments = full[root.Length..].Split(
            new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
            StringSplitOptions.RemoveEmptyEntries);

        IEnumerable<string> current = new[] { root };
        foreach (var segment in segments)
        {
            if (segment.IndexOfAny(new[] { '*', '?' }) >= 0)
            {
                current = current.SelectMany(dir =>
                {
                    try
                    {
                        return Directory.Exists(dir)
                            ? new DirectoryInfo(dir).EnumerateDirectories(segment, Options)
                                .Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0)
                                .Select(d => d.FullName)
                                .ToList()
                            : new List<string>();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        return new List<string>();
                    }
                }).ToList();
            }
            else
            {
                current = current.Select(dir => Path.Combine(dir, segment)).ToList();
            }
        }
        return current.Where(Directory.Exists).ToList();
    }

    /// <summary>Защита от ошибок в путях: не чистим корень диска и папки первого уровня (C:\Windows, C:\Users).</summary>
    public static bool IsSafeRoot(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrEmpty(root))
            return false;
        int depth = fullPath[root.Length..]
            .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries)
            .Length;
        if (depth < 2)
            return false;

        string[] forbidden =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
        };
        return !forbidden.Any(f => !string.IsNullOrEmpty(f) && string.Equals(
            Path.TrimEndingDirectorySeparator(f), fullPath, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsInside(string path, string folder) =>
        path.Length > folder.Length
        && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
        && (path[folder.Length] == Path.DirectorySeparatorChar || path[folder.Length] == Path.AltDirectorySeparatorChar);
}
