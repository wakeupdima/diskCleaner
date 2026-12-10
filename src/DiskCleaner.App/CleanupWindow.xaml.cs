using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Windows;
using System.Windows.Interop;
using DiskCleaner.Core;

namespace DiskCleaner.App;

public partial class CleanupWindow : Window
{
    private static readonly string[] BrowserProcesses =
        { "chrome", "msedge", "firefox", "browser", "opera", "brave", "vivaldi" };

    private readonly List<CleanupRow> _rows = new();
    private bool _busy;

    public CleanupWindow()
    {
        InitializeComponent();

        bool admin = IsElevated();
        AdminBanner.Visibility = admin ? Visibility.Collapsed : Visibility.Visible;

        foreach (var target in CleanupTargets.ForWindows())
            _rows.Add(new CleanupRow(target, target.Name, target.Description, target.CheckedByDefault, target.RequiresAdmin && !admin));
        _rows.Add(new CleanupRow(null, "Корзина",
            "Всё, что сейчас лежит в корзине на всех дисках, в том числе удалённое из DiskCleaner. Восстановить будет нельзя.",
            isChecked: false, needsAdmin: false));
        Rows.ItemsSource = _rows;

        Loaded += async (_, _) => await MeasureAllAsync();
        Closing += (_, e) => e.Cancel = _busy;
    }

    /// <summary>Сколько всего освобождено за время работы окна.</summary>
    public long FreedBytes { get; private set; }

    public static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private async Task MeasureAllAsync()
    {
        foreach (var row in _rows)
            row.SizeText = "считаю…";
        UpdateTotal();

        await Task.WhenAll(_rows.Select(async row =>
        {
            try
            {
                long bytes = row.Target is { } target
                    ? (await Task.Run(() => CacheCleaner.Measure(target))).Bytes
                    : await Task.Run(() => RecycleBin.Query().Bytes);
                row.Bytes = bytes;
                row.SizeText = bytes > 0 ? SizeFormatter.Format(bytes) : "пусто";
            }
            catch (Exception)
            {
                row.Bytes = 0;
                row.SizeText = "нет доступа";
            }
            UpdateTotal();
        }));
    }

    private void OnRowToggled(object sender, RoutedEventArgs e) => UpdateTotal();

    private void UpdateTotal()
    {
        long total = _rows.Where(r => r.IsChecked).Sum(r => r.Bytes);
        CleanText.Text = total > 0 ? $"Очистить {SizeFormatter.Format(total)}" : "Очистить";
        CleanButton.IsEnabled = !_busy && _rows.Any(r => r.IsChecked && r.Bytes > 0);
    }

    private async void OnClean(object sender, RoutedEventArgs e)
    {
        var selected = _rows.Where(r => r.IsChecked && r.Bytes > 0).ToList();
        if (selected.Count == 0)
            return;

        long total = selected.Sum(r => r.Bytes);
        string message = $"Удалить насовсем {SizeFormatter.Format(total)}?\n\n" +
                         string.Join("\n", selected.Select(r => $"•  {r.Name} — {r.SizeText}"));
        if (selected.Any(r => r.Target?.Id == "browsers"))
        {
            var running = BrowserProcesses.Where(p => Process.GetProcessesByName(p).Length > 0).ToList();
            if (running.Count > 0)
                message += "\n\nСейчас открыты браузеры — часть их кэша будет пропущена. Лучше закрыть их и очистить ещё раз.";
        }
        if (MessageBox.Show(this, message, "Очистка", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        long freed = 0, skipped = 0;
        try
        {
            foreach (var row in selected)
            {
                StatusText.Text = $"Очищаю: {row.Name}…";
                row.SizeText = "очищаю…";
                if (row.Target is { } target)
                {
                    var stats = await Task.Run(() => CacheCleaner.Clean(target));
                    freed += stats.Bytes;
                    skipped += stats.Skipped;
                }
                else
                {
                    var before = row.Bytes;
                    RecycleBin.Empty(new WindowInteropHelper(this).Handle);
                    freed += Math.Max(0, before - RecycleBin.Query().Bytes);
                }
            }
        }
        finally
        {
            FreedBytes += freed;
            SetBusy(false);
        }

        StatusText.Text = skipped > 0
            ? $"Освобождено {SizeFormatter.Format(freed)}. Пропущено файлов: {skipped:N0} — они заняты программами или нужны права администратора."
            : $"Готово! Освобождено {SizeFormatter.Format(freed)}.";
        await MeasureAllAsync();
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Hidden;
        Rows.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
        UpdateTotal();
    }

    private void OnRestartAsAdmin(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
        }
        catch (Win32Exception)
        {
            // Пользователь отказался в окне UAC — остаёмся как есть.
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
