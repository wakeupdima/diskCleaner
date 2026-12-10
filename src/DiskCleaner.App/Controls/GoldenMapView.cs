using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DiskCleaner.Core;

namespace DiskCleaner.App.Controls;

/// <summary>Ячейка карты: элемент, его прямоугольник и место в иерархии отрисовки.</summary>
public sealed class MapCell
{
    public MapCell(FileNode node, Rect rect, int depth, MapCell? parent)
    {
        Node = node;
        Rect = rect;
        Depth = depth;
        Parent = parent;
    }

    public FileNode Node { get; }
    public Rect Rect { get; }
    public int Depth { get; }
    public MapCell? Parent { get; }

    /// <summary>Внутри ячейки нарисовано содержимое папки.</summary>
    public bool Expanded { get; set; }
    public bool HasHeader { get; set; }

    public MapCell Top
    {
        get
        {
            var c = this;
            while (c.Parent is not null)
                c = c.Parent;
            return c;
        }
    }
}

public sealed class MapCellEventArgs : EventArgs
{
    public MapCellEventArgs(MapCell cell) => Cell = cell;
    public MapCell Cell { get; }
}

/// <summary>
/// Карта содержимого папки: элементы раскладываются витками золотой спирали
/// (<see cref="GoldenLayout"/>), папки показывают своё содержимое так же внутри себя.
/// </summary>
public sealed class GoldenMapView : FrameworkElement
{
    private const int MaxDepth = 4;
    private const int MaxItemsPerFolder = 400;
    private const double MinExpandSide = 44;
    /// <summary>Минимальная площадь ячейки (px²); всё мельче объединяется в «Ещё N элементов».</summary>
    private const double MinCellAreaTop = 36;
    private const double MinCellAreaNested = 72;
    private const double FrameMargin = 14;

    private static readonly Typeface Regular = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface SemiBold = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Display = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private readonly List<MapCell> _cells = new();
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _translate = new(0, 0);
    private Rect _frame;
    private DrawingGroup? _map;
    private FileNode? _node;
    private FileNode? _selected;
    private MapCell? _hover;
    private MapCell? _pressed;
    private Point _mouse;
    private bool _showFreeSpace = true;
    private FileCategory? _filter;

    public GoldenMapView()
    {
        var group = new TransformGroup();
        group.Children.Add(_scale);
        group.Children.Add(_translate);
        RenderTransform = group;
        ClipToBounds = true;
        Focusable = true;
        Cursor = Cursors.Hand;
    }

    /// <summary>Щелчок левой кнопкой по ячейке (в аргументах — самая глубокая ячейка под курсором).</summary>
    public event EventHandler<MapCellEventArgs>? CellClicked;

    /// <summary>Щелчок правой кнопкой по ячейке.</summary>
    public event EventHandler<MapCellEventArgs>? CellContextRequested;

    /// <summary>Курсор перешёл на другой элемент (или ушёл с карты — тогда null).</summary>
    public event EventHandler<FileNode?>? HoverChanged;

    public FileNode? Node
    {
        get => _node;
        set
        {
            _node = value;
            _hover = null;
            Rebuild();
        }
    }

    public FileNode? SelectedNode
    {
        get => _selected;
        set
        {
            _selected = value;
            InvalidateVisual();
        }
    }

    /// <summary>Показывать только файлы этого типа (null — всё).</summary>
    public FileCategory? CategoryFilter
    {
        get => _filter;
        set
        {
            _filter = value;
            Rebuild();
        }
    }

    public bool ShowFreeSpace
    {
        get => _showFreeSpace;
        set
        {
            _showFreeSpace = value;
            Rebuild();
        }
    }

    /// <summary>Перестроить карту после изменения дерева (например, после удаления).</summary>
    public void Refresh() => Rebuild();

    /// <summary>Прямоугольник элемента верхнего уровня на карте.</summary>
    public Rect? FindTopLevelRect(FileNode node)
    {
        foreach (var c in _cells)
            if (c.Depth == 0 && ReferenceEquals(c.Node, node))
                return c.Rect;
        return null;
    }

    /// <summary>Новое содержимое «вырастает» из прямоугольника <paramref name="from"/>.</summary>
    public void AnimateZoomIn(Rect from)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0 || from.Width <= 0 || from.Height <= 0)
            return;
        Animate(from.Width / ActualWidth, from.Height / ActualHeight, from.X, from.Y);
    }

    /// <summary>Содержимое отдаляется: прямоугольник <paramref name="to"/> сначала занимает всю карту.</summary>
    public void AnimateZoomOut(Rect to)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0 || to.Width <= 0 || to.Height <= 0)
            return;
        double sx = ActualWidth / to.Width, sy = ActualHeight / to.Height;
        Animate(sx, sy, -to.X * sx, -to.Y * sy);
    }

    private void Animate(double sx, double sy, double tx, double ty)
    {
        var duration = TimeSpan.FromMilliseconds(320);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        DoubleAnimation A(double from, double to) => new(from, to, duration) { EasingFunction = ease };
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, A(sx, 1));
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, A(sy, 1));
        _translate.BeginAnimation(TranslateTransform.XProperty, A(tx, 0));
        _translate.BeginAnimation(TranslateTransform.YProperty, A(ty, 0));
        BeginAnimation(OpacityProperty, A(0.35, 1));
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Rebuild();
    }

    // ---------------------------------------------------------------- раскладка

    private void Rebuild()
    {
        _cells.Clear();
        _map = null;
        _hover = null;

        if (_node is not null && ActualWidth > 2 * FrameMargin && ActualHeight > 2 * FrameMargin)
        {
            var bounds = new LayoutRect(FrameMargin, FrameMargin, ActualWidth - 2 * FrameMargin, ActualHeight - 2 * FrameMargin);
            var frame = GoldenLayout.FitGoldenRect(bounds);
            _frame = ToRect(frame);
            LayoutChildren(_node, frame, 0, null);
            _map = RenderMap();
        }
        InvalidateVisual();
    }

    private void LayoutChildren(FileNode folder, LayoutRect rect, int depth, MapCell? parentCell)
    {
        var items = VisibleChildren(folder, rect.Area, depth);
        if (items.Count == 0)
            return;

        var weights = new double[items.Count];
        for (int i = 0; i < items.Count; i++)
            weights[i] = W(items[i]);

        var layout = GoldenLayout.Compute(weights, rect, minTurnSide: depth == 0 ? 18 : 10);
        foreach (var lc in layout.Cells)
        {
            var r = ToRect(lc.Rect);
            if (r.Width < 0.5 || r.Height < 0.5)
                continue;
            var cell = new MapCell(items[lc.Index], r, depth, parentCell);
            _cells.Add(cell);

            if (cell.Node.IsDirectory && cell.Node.Children.Count > 0 && depth < MaxDepth
                && r.Width >= MinExpandSide && r.Height >= MinExpandSide)
            {
                double header = depth <= 1 && r.Width >= 90 && r.Height >= 72 ? 20 : 0;
                double pad = depth == 0 ? 4 : 3;
                var inner = lc.Rect.Deflate(pad, pad + header, pad, pad);
                if (inner.Width >= 8 && inner.Height >= 8)
                {
                    cell.Expanded = true;
                    cell.HasHeader = header > 0;
                    LayoutChildren(cell.Node, inner, depth + 1, cell);
                }
            }
        }
    }

    /// <summary>Видимые элементы папки; слишком мелкие для отрисовки объединяются в одну группу.</summary>
    private List<FileNode> VisibleChildren(FileNode folder, double area, int depth)
    {
        long total = 0;
        foreach (var c in folder.Children)
            if (IsShown(c, depth))
                total += W(c);

        var list = new List<FileNode>();
        if (total <= 0 || area <= 0)
            return list;

        double minBytes = total * (depth == 0 ? MinCellAreaTop : MinCellAreaNested) / area;
        long restSize = 0;
        int restCount = 0;
        FileNode? single = null;
        foreach (var c in folder.Children)
        {
            if (!IsShown(c, depth))
                continue;
            if (list.Count < MaxItemsPerFolder && W(c) >= minBytes)
            {
                list.Add(c);
            }
            else
            {
                restSize += W(c);
                restCount++;
                single = c;
            }
        }

        if (restCount == 1)
            list.Add(single!);
        else if (restCount > 1)
            list.Add(FileNode.CreateAggregate(folder, restCount, restSize));

        list.Sort((a, b) => W(b).CompareTo(W(a)));
        return list;
    }

    /// <summary>Размер элемента на карте с учётом фильтра по типу.</summary>
    private long W(FileNode n) => n.Kind == NodeKind.Aggregate ? n.Size : n.SizeOf(_filter);

    private bool IsShown(FileNode n, int depth) =>
        W(n) > 0 && (n.Kind != NodeKind.FreeSpace || (_showFreeSpace && depth == 0));

    private static Rect ToRect(LayoutRect r) => new(r.X, r.Y, Math.Max(0, r.Width), Math.Max(0, r.Height));

    // ---------------------------------------------------------------- отрисовка

    private double PixelsPerDip => VisualTreeHelper.GetDpi(this).PixelsPerDip;

    private DrawingGroup RenderMap()
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            // Мягкое свечение вокруг золотой рамки.
            var glow = new Pen(new SolidColorBrush(Color.FromArgb(0x22, Palette.Gold.R, Palette.Gold.G, Palette.Gold.B)), 6);
            dc.DrawRoundedRectangle(null, glow, Inflate(_frame, 3), 10, 10);

            foreach (var cell in _cells)
                DrawCell(dc, cell);
        }
        group.Freeze();
        return group;
    }

    private void DrawCell(DrawingContext dc, MapCell cell)
    {
        var node = cell.Node;
        double gap = cell.Depth == 0 ? 1.5 : 1;
        var r = Inflate(cell.Rect, -gap);
        if (r.Width < 0.5 || r.Height < 0.5)
            return;

        double radius = Math.Min(cell.Depth == 0 ? 7 : 4, Math.Min(r.Width, r.Height) / 4);
        Pen? border = null;
        if (cell.Expanded)
        {
            var c = Palette.ColorOf(node);
            border = new Pen(new SolidColorBrush(Color.FromArgb(0x70, c.R, c.G, c.B)), 1);
            border.Freeze();
        }
        else if (node.Kind == NodeKind.FreeSpace)
        {
            border = new Pen(new SolidColorBrush(Color.FromArgb(0x90, Palette.Gold.R, Palette.Gold.G, Palette.Gold.B)), 1.2)
            {
                DashStyle = new DashStyle(new double[] { 4, 3 }, 0),
            };
            border.Freeze();
        }
        dc.DrawRoundedRectangle(Palette.FillOf(node, cell.Expanded, _filter), border, r, radius, radius);

        var text = Palette.TextOn(node, cell.Expanded, _filter);
        if (cell.Expanded)
        {
            if (cell.HasHeader)
                DrawHeader(dc, cell, r, text);
            return;
        }

        // Подписи листовых ячеек: имя и размер, если помещаются.
        double nameSize = cell.Depth == 0 ? 14 : 12;
        if (r.Width < 48 || r.Height < 22)
            return;
        if (r.Width < 90 || r.Height < 40)
            nameSize = 11;
        double x = r.X + 7, y = r.Y + 5, w = r.Width - 12;

        bool large = cell.Depth == 0 && r.Width >= 160 && r.Height >= 110;
        if (large)
        {
            // Крупный элемент: подпись по центру, крупным шрифтом.
            var size = Text(SizeFormatter.Format(W(node)), Display, Math.Min(34, r.Height / 4.5), text, w);
            var name = Text(DisplayName(node), SemiBold, 15, text, w);
            double total = size.Height + name.Height;
            double ty = r.Y + (r.Height - total) / 2;
            dc.DrawText(size, new Point(r.X + (r.Width - size.Width) / 2, ty));
            dc.DrawText(name, new Point(r.X + (r.Width - name.Width) / 2, ty + size.Height));
            return;
        }

        var nameText = Text(DisplayName(node), SemiBold, nameSize, text, w);
        dc.DrawText(nameText, new Point(x, y));
        if (r.Height >= nameText.Height + 24)
        {
            var sizeText = Text(SizeFormatter.Format(W(node)), Regular, nameSize - 1, text, w);
            sizeText.SetForegroundBrush(Faded(text));
            dc.DrawText(sizeText, new Point(x, y + nameText.Height));
        }
    }

    private void DrawHeader(DrawingContext dc, MapCell cell, Rect r, Brush text)
    {
        double fontSize = cell.Depth == 0 ? 12.5 : 11;
        var size = Text(SizeFormatter.Format(W(cell.Node)), Regular, fontSize, Palette.MutedText, r.Width / 2);
        var name = Text(DisplayName(cell.Node), SemiBold, fontSize, text, Math.Max(1, r.Width - size.Width - 22));
        double y = r.Y + 3;
        dc.DrawText(name, new Point(r.X + 7, y));
        if (r.Width - name.Width - size.Width > 24)
            dc.DrawText(size, new Point(r.Right - size.Width - 7, y));
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Palette.BackgroundBrush, null, new Rect(RenderSize));
        if (_map is null)
        {
            DrawEmptyState(dc);
            return;
        }
        if (_cells.Count == 0 && _filter is { } empty)
        {
            var msg = Text($"Здесь нет файлов типа «{FileCategories.DisplayName(empty)}»", Display, 18, Palette.MutedText, ActualWidth - 40);
            dc.DrawText(msg, new Point((ActualWidth - msg.Width) / 2, (ActualHeight - msg.Height) / 2));
            return;
        }

        dc.DrawDrawing(_map);

        if (_selected is not null)
        {
            foreach (var c in _cells)
            {
                if (ReferenceEquals(c.Node, _selected))
                {
                    var pen = new Pen(Palette.GoldBrush, 2.5);
                    dc.DrawRoundedRectangle(null, pen, Inflate(c.Rect, -1), 5, 5);
                    break;
                }
            }
        }

        if (_hover is not null)
        {
            if (_hover.Depth > 0)
                dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(0x90, 255, 255, 255)), 1.5), Inflate(_hover.Top.Rect, -1), 6, 6);
            dc.DrawRoundedRectangle(
                new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)),
                new Pen(Brushes.White, 2), Inflate(_hover.Rect, -1), 4, 4);
            DrawTooltip(dc, _hover);
        }
    }

    private void DrawTooltip(DrawingContext dc, MapCell cell)
    {
        var node = cell.Node;
        double maxW = 340;
        var title = Text(DisplayName(node), SemiBold, 13.5, Palette.LightText, maxW);
        long whole = _node is null ? 0 : W(_node);
        string share = whole > 0
            ? SizeFormatter.Percent(W(node), whole) + (_filter is { } f ? $" всех «{FileCategories.DisplayName(f)}» здесь" : " от текущей папки")
            : "";
        var size = Text($"{SizeFormatter.Format(W(node))}  ·  {share}", Regular, 12.5, Palette.LightText, maxW);
        var kind = Text(Describe(node), Regular, 12, Palette.MutedText, maxW);

        double w = Math.Max(title.Width, Math.Max(size.Width, kind.Width)) + 24 + 14;
        double h = title.Height + size.Height + kind.Height + 18;
        double x = _mouse.X + 18, y = _mouse.Y + 20;
        if (x + w > ActualWidth - 4) x = _mouse.X - w - 12;
        if (y + h > ActualHeight - 4) y = _mouse.Y - h - 12;
        x = Math.Max(4, x);
        y = Math.Max(4, y);

        var box = new Rect(x, y, w, h);
        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(0xF2, 0x1B, 0x1D, 0x23)),
            new Pen(new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), 1), box, 8, 8);
        dc.DrawRoundedRectangle(_filter is { } fc && !node.IsVirtual ? Palette.SolidBrushOf(fc) : Palette.SolidBrushOf(node), null, new Rect(x + 12, y + 13, 10, 10), 3, 3);
        dc.DrawText(title, new Point(x + 28, y + 8));
        dc.DrawText(size, new Point(x + 28, y + 8 + title.Height));
        dc.DrawText(kind, new Point(x + 28, y + 10 + title.Height + size.Height));
    }

    private void DrawEmptyState(DrawingContext dc)
    {
        if (ActualWidth < 100 || ActualHeight < 100)
            return;
        // Декоративный золотой прямоугольник из квадратов Фибоначчи.
        var bounds = new LayoutRect(ActualWidth * 0.2, ActualHeight * 0.14, ActualWidth * 0.6, ActualHeight * 0.56);
        var frame = GoldenLayout.FitGoldenRect(bounds);
        var weights = Enumerable.Range(0, 10).Select(i => Math.Pow(GoldenLayout.InversePhi, 2 * i)).ToArray();
        var layout = GoldenLayout.Compute(weights, frame);
        var line = new Pen(new SolidColorBrush(Color.FromArgb(0x40, Palette.Gold.R, Palette.Gold.G, Palette.Gold.B)), 1);
        foreach (var cell in layout.Cells)
            dc.DrawRectangle(null, line, ToRect(cell.Rect));

        var title = Text("Выберите диск или папку и нажмите «Сканировать»", Display, 20, Palette.LightText, ActualWidth - 40);
        var hint = Text("Каждый блок — около 61,8 % оставшегося места: сразу видно, что занимает диск.",
            Regular, 13.5, Palette.MutedText, ActualWidth - 40);
        double ty = frame.Bottom + 28;
        dc.DrawText(title, new Point((ActualWidth - title.Width) / 2, ty));
        dc.DrawText(hint, new Point((ActualWidth - hint.Width) / 2, ty + title.Height + 6));
    }

    private FormattedText Text(string s, Typeface typeface, double size, Brush brush, double maxWidth)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, Math.Max(1, size), brush, PixelsPerDip)
        {
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        if (maxWidth > 1)
            ft.MaxTextWidth = maxWidth;
        return ft;
    }

    private static Brush Faded(Brush brush)
    {
        if (brush is SolidColorBrush s)
        {
            var b = new SolidColorBrush(Color.FromArgb(0xB8, s.Color.R, s.Color.G, s.Color.B));
            b.Freeze();
            return b;
        }
        return brush;
    }

    private static Rect Inflate(Rect r, double d)
    {
        double w = r.Width + 2 * d, h = r.Height + 2 * d;
        if (w < 0 || h < 0)
            return new Rect(r.X + r.Width / 2, r.Y + r.Height / 2, 0, 0);
        return new Rect(r.X - d, r.Y - d, w, h);
    }

    public static string DisplayName(FileNode node) =>
        node.Parent is null ? node.Name.TrimEnd('\\', '/') is { Length: > 0 } n ? n : node.Name : node.Name;

    public static string Describe(FileNode node) => node.Kind switch
    {
        NodeKind.Directory => $"Папка · {node.FileCount:N0} файлов · больше всего: {FileCategories.DisplayName(node.Category).ToLowerInvariant()}",
        NodeKind.File => FileCategories.DisplayName(node.Category),
        NodeKind.FreeSpace => "Свободное место на диске",
        NodeKind.Unaccounted => "Занято, но недоступно для обхода: системные файлы, корзина, теневые копии, нет прав",
        NodeKind.Aggregate => "Мелкие файлы и папки, слишком маленькие для карты",
        _ => "",
    };

    // ---------------------------------------------------------------- мышь

    private MapCell? HitTest(Point p)
    {
        for (int i = _cells.Count - 1; i >= 0; i--)
            if (_cells[i].Rect.Contains(p))
                return _cells[i];
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _mouse = e.GetPosition(this);
        var hit = HitTest(_mouse);
        if (!ReferenceEquals(hit, _hover))
        {
            _hover = hit;
            HoverChanged?.Invoke(this, hit?.Node);
        }
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        _pressed = null;
        HoverChanged?.Invoke(this, null);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        _pressed = HitTest(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var hit = HitTest(e.GetPosition(this));
        if (hit is not null && ReferenceEquals(hit, _pressed))
            CellClicked?.Invoke(this, new MapCellEventArgs(hit));
        _pressed = null;
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        var hit = HitTest(e.GetPosition(this));
        if (hit is not null)
        {
            CellContextRequested?.Invoke(this, new MapCellEventArgs(hit));
            e.Handled = true;
        }
    }
}
