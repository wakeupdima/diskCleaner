using System.Windows;
using System.Windows.Media;
using DiskCleaner.App.Controls;
using DiskCleaner.Core;

namespace DiskCleaner.App;

/// <summary>Строка списка «Самое крупное».</summary>
public sealed class ItemRow
{
    public ItemRow(FileNode node, long total)
    {
        Node = node;
        Name = GoldenMapView.DisplayName(node);
        Size = SizeFormatter.Format(node.Size);
        Percent = SizeFormatter.Percent(node.Size, total);
        Swatch = Palette.SolidBrushOf(node);
        double share = total > 0 ? Math.Clamp((double)node.Size / total, 0, 1) : 0;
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
}

/// <summary>Строка блока «Состав по типам».</summary>
public sealed class CategoryRow
{
    public CategoryRow(string name, long size, long total, Brush swatch)
    {
        Name = name;
        Bytes = size;
        Size = SizeFormatter.Format(size);
        Percent = SizeFormatter.Percent(size, total);
        Swatch = swatch;
    }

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
