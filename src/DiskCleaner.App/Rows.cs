using System.Windows;
using System.Windows.Media;
using DiskCleaner.App.Controls;
using DiskCleaner.Core;

namespace DiskCleaner.App;

/// <summary>Строка списка «Самое крупное».</summary>
public sealed class ItemRow
{
    /// <param name="size">Размер для показа (например, только файлы выбранного типа); по умолчанию — полный.</param>
    /// <param name="swatch">Цвет; по умолчанию — цвет типа элемента.</param>
    public ItemRow(FileNode node, long total, long? size = null, Brush? swatch = null, string? subtitle = null)
    {
        long bytes = size ?? node.Size;
        Node = node;
        Name = GoldenMapView.DisplayName(node);
        Size = SizeFormatter.Format(bytes);
        Percent = SizeFormatter.Percent(bytes, total);
        Swatch = swatch ?? Palette.SolidBrushOf(node);
        Subtitle = subtitle ?? "";
        double share = total > 0 ? Math.Clamp((double)bytes / total, 0, 1) : 0;
        Bar = new GridLength(share, GridUnitType.Star);
        BarRest = new GridLength(1 - share, GridUnitType.Star);
        Glyph = node.Kind switch
        {
            NodeKind.Directory => "",   // папка
            NodeKind.FreeSpace => "",   // диаграмма
            NodeKind.Unaccounted => "", // замок
            _ => "",                    // документ
        };
        Hint = GoldenMapView.Describe(node);
    }

    public FileNode Node { get; }
    public string Name { get; }
    public string Size { get; }
    public string Percent { get; }
    public Brush Swatch { get; }
    public GridLength Bar { get; }
    public GridLength BarRest { get; }
    public string Glyph { get; }
    public string Hint { get; }
    public string Subtitle { get; }
}

/// <summary>Строка блока «Состав по типам».</summary>
public sealed class CategoryRow
{
    private static readonly Brush ActiveBackground = Freeze(new SolidColorBrush(Color.FromRgb(0x2E, 0x2A, 0x1E)));

    /// <param name="category">Тип файлов; null — виртуальный пункт (свободно, скрыто системой).</param>
    public CategoryRow(string name, long size, long total, Brush swatch, FileCategory? category, FileNode? node, bool isActive)
    {
        Category = category;
        Node = node;
        Background = isActive ? ActiveBackground : Brushes.Transparent;
        Hint = category is null
            ? "Показать подробности"
            : isActive ? "Нажмите ещё раз, чтобы показать всё" : $"Показать на карте только: {name.ToLowerInvariant()}";
        Name = name;
        Bytes = size;
        Size = SizeFormatter.Format(size);
        Percent = SizeFormatter.Percent(size, total);
        Swatch = swatch;
    }

    private static T Freeze<T>(T f) where T : System.Windows.Freezable
    {
        f.Freeze();
        return f;
    }

    public FileCategory? Category { get; }
    public FileNode? Node { get; }
    public Brush Background { get; }
    public string Hint { get; }
    public string Name { get; }
    public long Bytes { get; }
    public string Size { get; }
    public string Percent { get; }
    public Brush Swatch { get; }
}

public sealed class DriveItem
{
    public DriveItem(string root, string title, string usage, double usedFraction)
    {
        Root = root;
        Title = title;
        Usage = usage;
        UsedBar = new GridLength(usedFraction, GridUnitType.Star);
        FreeBar = new GridLength(1 - usedFraction, GridUnitType.Star);
    }

    public string Root { get; }
    public string Title { get; }
    public string Usage { get; }
    public GridLength UsedBar { get; }
    public GridLength FreeBar { get; }
}

public sealed class Crumb
{
    public Crumb(FileNode node, bool isLast)
    {
        Node = node;
        Name = GoldenMapView.DisplayName(node);
        IsLast = isLast;
    }

    public FileNode Node { get; }
    public string Name { get; }
    public bool IsLast { get; }
    public Visibility SeparatorVisibility => IsLast ? Visibility.Collapsed : Visibility.Visible;
}
