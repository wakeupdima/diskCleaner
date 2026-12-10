namespace DiskCleaner.Core;

/// <summary>Известные места временных файлов и кэша в Windows.</summary>
public static class CleanupTargets
{
    public static IReadOnlyList<CleanupTarget> ForWindows()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        string L(string p) => Path.Combine(local, p);
        string R(string p) => Path.Combine(roaming, p);
        string W(string p) => Path.Combine(windows, p);
        string P(string p) => Path.Combine(programData, p);

        // Кэш браузеров на Chromium: у каждого профиля (Default, Profile 1, …) свои папки кэша.
        var chromiumUserData = new[]
        {
            L(@"Google\Chrome\User Data"),
            L(@"Microsoft\Edge\User Data"),
            L(@"BraveSoftware\Brave-Browser\User Data"),
            L(@"Yandex\YandexBrowser\User Data"),
            L(@"Vivaldi\User Data"),
        };
        var chromiumCaches = new[] { "Cache", "Code Cache", "GPUCache", @"Service Worker\CacheStorage" };
        var browserPaths = chromiumUserData
            .SelectMany(ud => chromiumCaches.Select(c => Path.Combine(ud, "*", c)))
            .Concat(new[]
            {
                L(@"Opera Software\Opera Stable\Cache"),
                L(@"Opera Software\Opera Stable\Default\Cache"),
                L(@"Opera Software\Opera GX Stable\Cache"),
                L(@"Mozilla\Firefox\Profiles\*\cache2"),
            })
            .ToList();

        return new List<CleanupTarget>
        {
            new()
            {
                Id = "user-temp",
                Name = "Временные файлы",
                Description = "Папка TEMP вашей учётной записи: остатки установщиков, распаковок, обновлений. Файлы моложе суток не трогаются.",
                Paths = new[] { Path.GetTempPath() },
                MinAge = TimeSpan.FromDays(1),
            },
            new()
            {
                Id = "windows-temp",
                Name = "Временные файлы Windows",
                Description = @"C:\Windows\Temp. Файлы моложе суток не трогаются.",
                Paths = new[] { W("Temp") },
                MinAge = TimeSpan.FromDays(1),
                RequiresAdmin = true,
            },
            new()
            {
                Id = "browsers",
                Name = "Кэш браузеров",
                Description = "Chrome, Edge, Яндекс, Opera, Brave, Vivaldi, Firefox. Пароли, история и вкладки не затрагиваются. Лучше закрыть браузеры перед очисткой.",
                Paths = browserPaths,
            },
            new()
            {
                Id = "apps",
                Name = "Кэш приложений",
                Description = "Discord, Telegram (медиа), Spotify, Steam (веб-кэш), Microsoft Teams. Всё скачается заново при необходимости.",
                Paths = new[]
                {
                    R(@"discord\Cache"), R(@"discord\Code Cache"), R(@"discord\GPUCache"),
                    R(@"Telegram Desktop\tdata\user_data\cache"), R(@"Telegram Desktop\tdata\user_data\media_cache"),
                    L(@"Spotify\Data"),
                    L(@"Steam\htmlcache"),
                    R(@"Microsoft\Teams\Cache"), R(@"Microsoft\Teams\Service Worker\CacheStorage"),
                },
            },
            new()
            {
                Id = "shaders",
                Name = "Кэш шейдеров видеокарты",
                Description = "DirectX, NVIDIA, AMD. Игры пересоберут его при следующем запуске (первый запуск может быть чуть дольше).",
                Paths = new[]
                {
                    L("D3DSCache"),
                    L(@"NVIDIA\DXCache"), L(@"NVIDIA\GLCache"), L(@"NVIDIA Corporation\NV_Cache"),
                    L(@"AMD\DxCache"), L(@"AMD\DxcCache"), L(@"AMD\GLCache"), L(@"AMD\VkCache"),
                },
            },
            new()
            {
                Id = "thumbnails",
                Name = "Эскизы Проводника",
                Description = "Кэш миниатюр картинок и видео. Проводник создаст его заново; часть файлов может быть занята.",
                Paths = new[] { L(@"Microsoft\Windows\Explorer") },
                FilePattern = "thumbcache_*.db",
                Recursive = false,
            },
            new()
            {
                Id = "crash",
                Name = "Отчёты об ошибках и дампы памяти",
                Description = "Аварийные дампы программ и отчёты Windows об ошибках.",
                Paths = new[]
                {
                    L("CrashDumps"),
                    L(@"Microsoft\Windows\WER\ReportArchive"), L(@"Microsoft\Windows\WER\ReportQueue"),
                    P(@"Microsoft\Windows\WER\ReportArchive"), P(@"Microsoft\Windows\WER\ReportQueue"),
                    W("Minidump"), W("LiveKernelReports"),
                },
                RequiresAdmin = true,
            },
            new()
            {
                Id = "windows-update",
                Name = "Загрузки Центра обновления",
                Description = "Уже установленные пакеты обновлений Windows. Безопасно, если сейчас не идёт установка обновлений.",
                Paths = new[] { W(@"SoftwareDistribution\Download") },
                RequiresAdmin = true,
            },
            new()
            {
                Id = "delivery-optimization",
                Name = "Оптимизация доставки",
                Description = "Кэш, которым Windows делится обновлениями с другими компьютерами.",
                Paths = new[] { W(@"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache") },
                RequiresAdmin = true,
            },
            new()
            {
                Id = "dev",
                Name = "Кэш разработчика",
                Description = "npm, Yarn, pip, NuGet. Пакеты скачаются заново при следующей сборке.",
                Paths = new[]
                {
                    L("npm-cache"), R("npm-cache"), L(@"Yarn\Cache"), L(@"pip\Cache"),
                    L(@"NuGet\v3-cache"), L(@"NuGet\plugins-cache"),
                },
                CheckedByDefault = false,
            },
        };
    }
}
