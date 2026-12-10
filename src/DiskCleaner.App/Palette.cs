using System.Windows.Media;
using DiskCleaner.Core;

namespace DiskCleaner.App;

/// <summary>Цвета карты. Все кисти заморожены и безопасны для повторного использования.</summary>
public static class Palette
{
    public static readonly Color Background = Color.FromRgb(0x12, 0x13, 0x17);
    public static readonly Color Gold = Color.FromRgb(0xE9, 0xC4, 0x6A);
    public static readonly Color GoldLight = Color.FromRgb(0xFF, 0xEC, 0xBE);

    private static readonly Color[] CategoryColors =
    {
        Color.FromRgb(0xE2, 0x67, 0x5B), // Видео
        Color.FromRgb(0xF0, 0xA7, 0x3A), // Изображения
        Color.FromRgb(0xB9, 0x7F, 0xE0), // Музыка
        Color.FromRgb(0x4F, 0xA3, 0xE8), // Документы
        Color.FromRgb(0xC9, 0x8A, 0x5A), // Архивы
        Color.FromRgb(0x3F, 0xBF, 0xA6), // Программы
        Color.FromRgb(0x8B, 0xC3, 0x4A), // Код
        Color.FromRgb(0x7C, 0x85, 0x94), // Системное
        Color.FromRgb(0x5C, 0x65, 0x73), // Прочее
    };

    public static readonly Color FreeSpace = Color.FromRgb(0x1C, 0x20, 0x26);
    public static readonly Color Unaccounted = Color.FromRgb(0x3A, 0x3F, 0x48);
    public static readonly Color Aggregate = Color.FromRgb(0x4A, 0x50, 0x5C);

    private static readonly Brush[] SolidBrushes = CategoryColors.Select(c => Freeze(new SolidColorBrush(c))).ToArray();
    private static readonly Brush[] CellBrushes = CategoryColors.Select(c => Freeze(Gradient(c))).ToArray();
    private static readonly Brush[] FolderBrushes = CategoryColors.Select(c => Freeze(new SolidColorBrush(Mix(Background, c, 0.22)))).ToArray();

    public static readonly Brush BackgroundBrush = Freeze(new SolidColorBrush(Background));
    public static readonly Brush GoldBrush = Freeze(new SolidColorBrush(Gold));
    public static readonly Brush FreeSpaceBrush = Freeze(Hatch(FreeSpace, Color.FromRgb(0x26, 0x2B, 0x33)));
    public static readonly Brush UnaccountedBrush = Freeze(Hatch(Unaccounted, Color.FromRgb(0x44, 0x4A, 0x54)));
    public static readonly Brush AggregateBrush = Freeze(Gradient(Aggregate));
    private static readonly Brush UnaccountedSolid = Freeze(new SolidColorBrush(Unaccounted));
    private static readonly Brush AggregateSolid = Freeze(new SolidColorBrush(Aggregate));
    public static readonly Brush DarkText = Freeze(new SolidColorBrush(Color.FromRgb(0x14, 0x15, 0x18)));
    public static readonly Brush LightText = Freeze(new SolidColorBrush(Color.FromRgb(0xF5, 0xF3, 0xEE)));
    public static readonly Brush MutedText = Freeze(new SolidColorBrush(Color.FromArgb(0xB0, 0xF5, 0xF3, 0xEE)));

    public static Color ColorOf(FileCategory category) => CategoryColors[(int)category];
    public static Brush SolidBrushOf(FileCategory category) => SolidBrushes[(int)category];

    public static Color ColorOf(FileNode node) => node.Kind switch
    {
        NodeKind.FreeSpace => Gold,
        NodeKind.Unaccounted => Unaccounted,
        NodeKind.Aggregate => Aggregate,
        _ => ColorOf(node.Category),
    };

    public static Brush SolidBrushOf(FileNode node) => node.Kind switch
    {
        NodeKind.FreeSpace => GoldBrush,
        NodeKind.Unaccounted => UnaccountedSolid,
        NodeKind.Aggregate => AggregateSolid,
        _ => SolidBrushOf(node.Category),
    };

    /// <summary>Заливка ячейки. Раскрытая папка — тёмная подложка с оттенком основного типа.</summary>
    /// <param name="filter">Если задан фильтр по типу, всё раскрашивается в цвет этого типа.</param>
    public static Brush FillOf(FileNode node, bool expandedFolder, FileCategory? filter = null) => node.Kind switch
    {
        NodeKind.FreeSpace => FreeSpaceBrush,
        NodeKind.Unaccounted => UnaccountedBrush,
        NodeKind.Aggregate when filter is null => AggregateBrush,
        NodeKind.Directory when expandedFolder => FolderBrushes[(int)(filter ?? node.Category)],
        _ => CellBrushes[(int)(filter ?? node.Category)],
    };

    public static Brush TextOn(FileNode node, bool expandedFolder, FileCategory? filter = null)
    {
        if (expandedFolder || node.Kind is NodeKind.FreeSpace or NodeKind.Unaccounted)
            return LightText;
        var c = filter is { } f ? ColorOf(f) : ColorOf(node);
        double luminance = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
        return luminance > 0.58 ? DarkText : LightText;
    }

    public static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));

    private static Brush Gradient(Color c) => new LinearGradientBrush(
        Mix(c, Colors.White, 0.12), Mix(c, Colors.Black, 0.10), new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));

    private static Brush Hatch(Color background, Color line)
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(background), null, new RectangleGeometry(new System.Windows.Rect(0, 0, 10, 10))));
        group.Children.Add(new GeometryDrawing(null, new Pen(new SolidColorBrush(line), 2),
            Geometry.Parse("M -2,2 L 2,-2 M 0,10 L 10,0 M 8,12 L 12,8")));
        return new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new System.Windows.Rect(0, 0, 10, 10),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new System.Windows.Rect(0, 0, 10, 10),
            ViewboxUnits = BrushMappingMode.Absolute,
        };
    }

    private static T Freeze<T>(T freezable) where T : System.Windows.Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
