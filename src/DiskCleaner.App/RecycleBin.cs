using System.Runtime.InteropServices;

namespace DiskCleaner.App;

/// <summary>Корзина Windows: размер и очистка через Shell API.</summary>
internal static class RecycleBin
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ShQueryRbInfo
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    private const uint NoConfirmation = 0x1;
    private const uint NoProgressUi = 0x2;
    private const uint NoSound = 0x4;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? rootPath, ref ShQueryRbInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? rootPath, uint flags);

    /// <summary>Размер и число элементов во всех корзинах (на всех дисках).</summary>
    public static (long Bytes, long Items) Query()
    {
        var info = new ShQueryRbInfo { cbSize = Marshal.SizeOf<ShQueryRbInfo>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? (info.i64Size, info.i64NumItems) : (0, 0);
    }

    public static void Empty(IntPtr owner) => SHEmptyRecycleBin(owner, null, NoConfirmation | NoProgressUi | NoSound);
}
