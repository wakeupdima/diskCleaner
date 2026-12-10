using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DiskCleaner.App.Controls;
using DiskCleaner.Core;
using Microsoft.VisualBasic.FileIO;

namespace DiskCleaner.App;

public partial class MainWindow : Window
{
    private readonly Stack<FileNode> _history = new();
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private FileNode? _root;
    private FileNode? _current;
    private FileNode? _selected;
    private FileCategory? _filter;
    private DiskScanner? _scanner;
    private CancellationTokenSource? _scanCts;
    private string? _lastScanPath;

    public MainWindow()
    {
        InitializeComponent();
        LoadDrives();

        Map.CellClicked += OnMapCellClicked;
        Map.CellContextRequested += (_, e) => ShowContextMenu(e.Cell.Node, e.Cell);
        Map.HoverChanged += OnMapHover;
        _progressTimer.Tick += (_, _) => UpdateProgress();

        PreviewKeyDown += OnKeyDown;
        PreviewMouseUp += OnPreviewMouseUp;
        DragOver += OnDragOver;
        Drop += OnDrop;
        Loaded += OnLoaded;

        UpdatePanel();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Путь можно передать аргументом командной строки: DiskCleaner.exe D:\Photos
        var args = Environment.GetCommandLineArgs();
        if (args.Length > 1 && Directory.Exists(args[1]))
            await StartScanAsync(args[1]);
    }

    // ---------------------------------------------------------------- диски и сканирование

    private void LoadDrives()
    {
        var items = new List<DriveItem>();
        int selectedIndex = 0;
        string systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || d.DriveType is DriveType.CDRom or DriveType.NoRootDirectory or DriveType.Unknown)
                    continue;
                long used = d.TotalSize - d.TotalFreeSpace;
                string label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? DriveTypeName(d.DriveType) : d.VolumeLabel;
                string title = $"{d.Name.TrimEnd('\\')}  {label}";
                string usage = $"{SizeFormatter.Format(used)} из {SizeFormatter.Format(d.TotalSize)}";
                if (string.Equals(d.Name, systemRoot, StringComparison.OrdinalIgnoreCase))
                    selectedIndex = items.Count;
                items.Add(new DriveItem(d.Name, title, usage, d.TotalSize > 0 ? (double)used / d.TotalSize : 0));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Диск недоступен — просто не показываем.
            }
        }
        DriveBox.ItemsSource = items;
        if (items.Count > 0)
            DriveBox.SelectedIndex = selectedIndex;
    }

    private static string DriveTypeName(DriveType type) => type switch
    {
        DriveType.Fixed => "Локальный диск",
        DriveType.Removable => "Съёмный диск",
        DriveType.Network => "Сетевой диск",
        DriveType.Ram => "RAM-диск",
        _ => "Диск",
    };

    private async void OnScanClicked(object sender, RoutedEventArgs e)
    {
        if (_scanCts is not null)
        {
            _scanCts.Cancel();
            return;
        }
        if (DriveBox.SelectedItem is DriveItem drive)
            await StartScanAsync(drive.Root);
    }

    private async void OnChooseFolder(object sender, RoutedEventArgs e)
    {
        if (_scanCts is not null)
            return;
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Какую папку показать на карте?" };
        if (dialog.ShowDialog(this) == true)
            await StartScanAsync(dialog.FolderName);
    }

    private async void OnOpenCleanup(object sender, RoutedEventArgs e)
    {
        var window = new CleanupWindow { Owner = this };
        window.ShowDialog();
        if (window.FreedBytes <= 0)
            return;

        LoadDrives();
        // Карта устарела — пересканируем то же место, если сейчас ничего не сканируется.
        if (_lastScanPath is not null && _scanCts is null)
            await StartScanAsync(_lastScanPath);
        StatusText.Text = $"Очистка освободила {SizeFormatter.Format(window.FreedBytes)}.";
    }

    private async Task StartScanAsync(string path)
    {
        if (_scanCts is not null)
            return;

        _scanCts = new CancellationTokenSource();
        _scanner = new DiskScanner();
        _lastScanPath = path;
        SetScanningUi(true);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            var root = await _scanner.ScanAsync(path, addDriveSummary: true, _scanCts.Token);
            stopwatch.Stop();

            _root = root;
            _history.Clear();
            Navigate(root, NavigationKind.Reset);

            StatsText.Text = $"{root.FileCount:N0} файлов · {root.DirectoryCount:N0} папок · {stopwatch.Elapsed.TotalSeconds:0.0} с";
            StatusText.Text = root.HasInaccessibleItems
                ? "Часть папок недоступна без прав администратора — они попали в «Скрыто системой». Для полного обхода запустите программу от имени администратора."
                : "Готово. Щелчок по папке — войти в неё, правая кнопка — действия, Backspace — назад.";
        }
        catch (Exception ex) when (IsCancellation(ex))
        {
            StatusText.Text = "Сканирование остановлено.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Не удалось просканировать «{path}».\n\n{ex.Message}", "DiskCleaner", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _scanCts.Dispose();
            _scanCts = null;
            SetScanningUi(false);
        }
    }

    private static bool IsCancellation(Exception ex) => ex switch
    {
        OperationCanceledException => true,
        AggregateException agg => agg.Flatten().InnerExceptions.All(i => i is OperationCanceledException),
        _ => false,
    };

    private void SetScanningUi(bool scanning)
    {
        ProgressPanel.Visibility = scanning ? Visibility.Visible : Visibility.Collapsed;
        ScanText.Text = scanning ? "Остановить" : "Сканировать";
        ScanIcon.Text = scanning ? "\uE71A" : "\uE721";
        FolderButton.IsEnabled = !scanning;
        CleanupButton.IsEnabled = !scanning;
        DriveBox.IsEnabled = !scanning;
        if (scanning)
        {
            ProgressText.Text = "Начинаю…";
            ProgressPath.Text = "";
            _progressTimer.Start();
        }
        else
        {
            _progressTimer.Stop();
        }
    }

    private void UpdateProgress()
    {
        if (_scanner is null)
            return;
        ProgressText.Text = $"{_scanner.FilesScanned:N0} файлов · {SizeFormatter.Format(_scanner.BytesScanned)}";
        ProgressPath.Text = _scanner.CurrentPath;
    }

    // ---------------------------------------------------------------- навигация

    private enum NavigationKind
    {
        Reset,
        Forward,
        Back,
    }

    private void Navigate(FileNode node, NavigationKind kind, Rect? zoomFrom = null)
    {
        var previous = _current;
        if (kind == NavigationKind.Forward && previous is not null && !ReferenceEquals(previous, node))
            _history.Push(previous);

        _current = node;
        _selected = null;
        Map.SelectedNode = null;
        Map.Node = node;

        if (zoomFrom is { } from)
        {
            Map.AnimateZoomIn(from);
        }
        else if (previous is not null && kind != NavigationKind.Reset && IsAncestor(node, previous))
        {
            // Возвращаемся наверх: ячейка, из которой вышли, «отъезжает» на своё место.
            var child = previous;
            while (child.Parent is not null && !ReferenceEquals(child.Parent, node))
                child = child.Parent;
            if (Map.FindTopLevelRect(child) is { } rect)
                Map.AnimateZoomOut(rect);
        }

        UpdateBreadcrumbs();
        UpdatePanel();
        BackButton.IsEnabled = _history.Count > 0;
        UpButton.IsEnabled = node.Parent is not null;
    }

    private static bool IsAncestor(FileNode ancestor, FileNode node) =>
        node.Ancestors().Any(a => ReferenceEquals(a, ancestor));

    private void GoBack()
    {
        if (_history.Count > 0)
            Navigate(_history.Pop(), NavigationKind.Back);
        else
            GoUp();
    }

    private void GoUp()
    {
        if (_current?.Parent is { } parent)
            Navigate(parent, NavigationKind.Forward);
    }

    private void OnBack(object sender, RoutedEventArgs e) => GoBack();

    private void OnUp(object sender, RoutedEventArgs e) => GoUp();

    private void OnCrumbClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: FileNode node } && !ReferenceEquals(node, _current))
            Navigate(node, NavigationKind.Forward);
    }

    private void UpdateBreadcrumbs()
    {
        if (_current is null)
        {
            Breadcrumbs.ItemsSource = null;
            return;
        }
        var chain = _current.Ancestors().Reverse().Append(_current).ToList();
        Breadcrumbs.ItemsSource = chain.Select((n, i) => new Crumb(n, i == chain.Count - 1)).ToList();
    }

    private void OnMapCellClicked(object? sender, MapCellEventArgs e)
    {
        var top = e.Cell.Top;
        if (top.Node.IsDirectory && top.Node.Children.Count > 0)
            Navigate(top.Node, NavigationKind.Forward, top.Rect);
        else
            Select(top.Node);
    }

    private void OnMapHover(object? sender, FileNode? node)
    {
        if (node is null)
            return;
        string where = node.IsVirtual ? GoldenMapView.Describe(node) : node.FullPath;
        StatusText.Text = $"{where}  —  {SizeFormatter.Format(node.Size)}";
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox)
            return;
        switch (e.Key)
        {
            case Key.Back:
                GoBack();
                e.Handled = true;
                break;
            case Key.Escape:
                if (_selected is null && _filter is not null)
                    SetFilter(null);
                else
                    Select(null);
                e.Handled = true;
                break;
            case Key.Delete when _selected is not null:
                DeleteToRecycleBin(_selected);
                e.Handled = true;
                break;
            case Key.F5 when _lastScanPath is not null && _scanCts is null:
                _ = StartScanAsync(_lastScanPath);
                e.Handled = true;
                break;
        }
    }

    private void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1)
        {
            GoBack();
            e.Handled = true;
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths && Directory.Exists(paths[0]))
            await StartScanAsync(paths[0]);
    }

    private void OnViewOptionChanged(object sender, RoutedEventArgs e)
    {
        if (Map is null)
            return;
        Map.ShowFreeSpace = FreeSpaceCheck.IsChecked == true;
    }

    // ---------------------------------------------------------------- боковая панель

    private void Select(FileNode? node)
    {
        _selected = node;
        Map.SelectedNode = node;
        UpdateSelectionCard();
    }

    private void UpdatePanel()
    {
        UpdateSelectionCard();
        UpdateCategories();
        UpdateTopList();
        UpdateFilterChip();
    }

    private void UpdateSelectionCard()
    {
        var node = _selected ?? _current;
        if (node is null)
        {
            SelKind.Text = "Ничего не выбрано";
            SelName.Text = "Карта пуста";
            SelSize.Text = "—";
            SelShare.Text = "";
            SelPath.Text = "Выберите диск сверху и нажмите «Сканировать» — или перетащите папку в окно.";
            SelSwatch.Background = Palette.GoldBrush;
            OpenButton.IsEnabled = RevealButton.IsEnabled = DeleteButton.IsEnabled = false;
            return;
        }

        SelSwatch.Background = Palette.SolidBrushOf(node);
        SelKind.Text = ReferenceEquals(node, _current) ? "Текущая папка" : GoldenMapView.Describe(node);
        SelName.Text = GoldenMapView.DisplayName(node);
        SelSize.Text = SizeFormatter.Format(node.Size);
        SelShare.Text = _root is not null && !ReferenceEquals(node, _root)
            ? $"{SizeFormatter.Percent(node.Size, _root.Size)} от {GoldenMapView.DisplayName(_root)}"
            : node.IsDirectory ? $"{node.FileCount:N0} файлов" : "";
        SelPath.Text = node.IsVirtual ? GoldenMapView.Describe(node) : node.FullPath;

        bool real = !node.IsVirtual;
        OpenButton.IsEnabled = real;
        RevealButton.IsEnabled = real;
        DeleteButton.IsEnabled = CanDelete(node);
    }

    private void UpdateCategories()
    {
        CategoryBar.Children.Clear();
        CategoryBar.ColumnDefinitions.Clear();
        if (_current is null)
        {
            CategoryList.ItemsSource = null;
            return;
        }

        long total = _current.Size;
        var rows = new List<CategoryRow>();
        if (_current.CategorySizes is { } sizes)
        {
            foreach (var c in FileCategories.All)
                if (sizes[(int)c] > 0)
                    rows.Add(new CategoryRow(FileCategories.DisplayName(c), sizes[(int)c], total, Palette.SolidBrushOf(c), c, null, _filter == c));
        }
        foreach (var v in _current.Children.Where(n => n.Kind is NodeKind.Unaccounted or NodeKind.FreeSpace))
            rows.Add(new CategoryRow(v.Name, v.Size, total, Palette.SolidBrushOf(v), null, v, false));
        rows.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));

        foreach (var row in rows)
        {
            if (total <= 0 || row.Bytes * 400 < total)
                continue; // слишком тонкий сегмент
            CategoryBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(row.Bytes, GridUnitType.Star) });
            var segment = new Border { Background = row.Swatch, Margin = new Thickness(0, 0, 2, 0) };
            Grid.SetColumn(segment, CategoryBar.ColumnDefinitions.Count - 1);
            CategoryBar.Children.Add(segment);
        }
        CategoryBar.Clip = new RectangleGeometry(new Rect(0, 0, 10000, 10), 5, 5);

        CategoriesTitle.Text = $"ЧЕМ ЗАНЯТО · {GoldenMapView.DisplayName(_current).ToUpperInvariant()}";
        CategoryList.ItemsSource = rows;
    }

    private void UpdateTopList()
    {
        if (_current is null)
        {
            TopList.ItemsSource = null;
            FilesSection.Visibility = Visibility.Collapsed;
            return;
        }

        var current = _current;
        var filter = _filter;
        long total = current.SizeOf(filter);
        Brush? swatch = filter is { } fc ? Palette.SolidBrushOf(fc) : null;

        TopTitle.Text = filter is { } f
            ? $"ГДЕ БОЛЬШЕ ВСЕГО · {FileCategories.DisplayName(f).ToUpperInvariant()}"
            : "САМОЕ КРУПНОЕ ЗДЕСЬ";
        TopList.ItemsSource = current.Children
            .Where(n => n.SizeOf(filter) > 0)
            .OrderByDescending(n => n.SizeOf(filter))
            .Take(50)
            .Select(n => new ItemRow(n, total, n.SizeOf(filter), n.IsVirtual ? null : swatch))
            .ToList();

        // Самые большие файлы на любой глубине: с фильтром — только выбранного типа.
        var files = current.LargestFiles(filter, filter is null ? 30 : 100);
        FilesSection.Visibility = files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        FilesTitle.Text = filter is { } ff
            ? $"ВСЕ КРУПНЫЕ ФАЙЛЫ · {FileCategories.DisplayName(ff).ToUpperInvariant()}"
            : "КРУПНЕЙШИЕ ФАЙЛЫ";
        FilesList.ItemsSource = files
            .Select(file => new ItemRow(file, total, subtitle: file.Parent?.FullPath))
            .ToList();
    }

    private void OnCategoryClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: CategoryRow row })
            return;
        if (row.Category is { } category)
            SetFilter(_filter == category ? null : category);
        else if (row.Node is { } node)
            Select(node);
    }

    private void OnClearFilter(object sender, RoutedEventArgs e) => SetFilter(null);

    private void SetFilter(FileCategory? category)
    {
        _filter = category;
        Map.CategoryFilter = category;
        Select(null);
        UpdatePanel();
    }

    private void UpdateFilterChip()
    {
        if (_filter is { } c)
        {
            FilterSwatch.Background = Palette.SolidBrushOf(c);
            long size = _current?.SizeOf(c) ?? 0;
            FilterText.Text = $"Только: {FileCategories.DisplayName(c)} — {SizeFormatter.Format(size)}";
            FilterChip.Visibility = Visibility.Visible;
        }
        else
        {
            FilterChip.Visibility = Visibility.Collapsed;
        }
    }

    private void OnFileRowClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: FileNode file })
            return;
        // Переходим в папку файла, чтобы он был виден на карте, и выделяем его.
        if (file.Parent is { } folder && !ReferenceEquals(folder, _current))
            Navigate(folder, NavigationKind.Forward);
        Select(file);
    }

    private void OnRowClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: FileNode node })
            return;
        if (node.IsDirectory && node.Children.Count > 0)
            Navigate(node, NavigationKind.Forward, Map.FindTopLevelRect(node));
        else
            Select(node);
    }

    private void OnRowRightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: FileNode node })
        {
            ShowContextMenu(node, null);
            e.Handled = true;
        }
    }

    // ---------------------------------------------------------------- действия

    private void ShowContextMenu(FileNode node, MapCell? cell)
    {
        var menu = new ContextMenu();
        MenuItem Item(string header, string glyph, Action action, bool enabled = true)
        {
            var item = new MenuItem
            {
                Header = header,
                IsEnabled = enabled,
                Icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") },
            };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }

        var title = new MenuItem { Header = $"{GoldenMapView.DisplayName(node)} — {SizeFormatter.Format(node.Size)}", IsEnabled = false };
        menu.Items.Add(title);
        menu.Items.Add(new Separator());

        if (node.IsDirectory && node.Children.Count > 0 && !ReferenceEquals(node, _current))
            Item("Показать на карте", "\uE8A7", () => Navigate(node, NavigationKind.Forward, cell?.Rect ?? Map.FindTopLevelRect(node)));
        Item("Подробнее", "\uE946", () => Select(node));
        if (!node.IsVirtual)
        {
            Item("Открыть", "\uE8E5", () => Open(node));
            Item("Показать в проводнике", "\uEC50", () => Reveal(node));
            Item("Копировать путь", "\uE8C8", () => Clipboard.SetText(node.FullPath));
            menu.Items.Add(new Separator());
            Item("Удалить в корзину", "\uE74D", () => DeleteToRecycleBin(node), CanDelete(node));
        }

        menu.PlacementTarget = this;
        menu.IsOpen = true;
    }

    private void OnOpenSelected(object sender, RoutedEventArgs e)
    {
        if ((_selected ?? _current) is { IsVirtual: false } node)
            Open(node);
    }

    private void OnRevealSelected(object sender, RoutedEventArgs e)
    {
        if ((_selected ?? _current) is { IsVirtual: false } node)
            Reveal(node);
    }

    private void OnDeleteSelected(object sender, RoutedEventArgs e)
    {
        if ((_selected ?? _current) is { } node)
            DeleteToRecycleBin(node);
    }

    private void Open(FileNode node)
    {
        try
        {
            Process.Start(new ProcessStartInfo(node.FullPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Не удалось открыть", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static void Reveal(FileNode node)
    {
        var args = node.IsDirectory && node.Parent is null
            ? $"\"{node.FullPath}\""
            : $"/select,\"{node.FullPath}\"";
        Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
    }

    private static bool CanDelete(FileNode node) =>
        !node.IsVirtual && node.Parent is not null && !DiskScanner.IsDriveRoot(node.FullPath);

    private static bool IsSystemPath(string path)
    {
        string[] roots =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        };
        return roots.Any(r => !string.IsNullOrEmpty(r) && path.StartsWith(r, StringComparison.OrdinalIgnoreCase));
    }

    private void DeleteToRecycleBin(FileNode node)
    {
        if (!CanDelete(node))
            return;

        string path = node.FullPath;
        string what = node.IsDirectory ? $"папку «{node.Name}» ({node.FileCount:N0} файлов)" : $"файл «{node.Name}»";
        string message = $"Переместить в корзину {what}?\n\n{path}\n\nРазмер: {SizeFormatter.Format(node.Size)}";
        var icon = MessageBoxImage.Question;
        if (IsSystemPath(path))
        {
            message += "\n\n⚠ Это системная папка или папка программ. Удаление может нарушить работу Windows или приложений.";
            icon = MessageBoxImage.Warning;
        }
        if (MessageBox.Show(this, message, "Удаление", MessageBoxButton.YesNo, icon, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        try
        {
            if (node.IsDirectory)
                FileSystem.DeleteDirectory(path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
            else
                FileSystem.DeleteFile(path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Не удалось удалить", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (File.Exists(path) || Directory.Exists(path))
        {
            StatusText.Text = "Удалено не всё — нажмите F5, чтобы пересканировать.";
            return;
        }

        // Если удалили текущую папку (или её предка) — поднимаемся к родителю.
        var parent = node.Parent!;
        bool currentRemoved = _current is not null && (ReferenceEquals(_current, node) || IsAncestor(node, _current));
        var remaining = _history.Where(h => !ReferenceEquals(h, node) && !IsAncestor(node, h)).Reverse().ToList();
        _history.Clear();
        foreach (var h in remaining)
            _history.Push(h);

        node.Detach();
        StatusText.Text = $"«{node.Name}» перемещено в корзину ({SizeFormatter.Format(node.Size)}). Место освободится после очистки корзины.";

        if (currentRemoved)
        {
            Navigate(parent, NavigationKind.Reset);
            BackButton.IsEnabled = _history.Count > 0;
        }
        else
        {
            Select(null);
            Map.Refresh();
            UpdateBreadcrumbs();
            UpdatePanel();
        }
    }
}
