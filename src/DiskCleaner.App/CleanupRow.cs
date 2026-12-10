using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using DiskCleaner.Core;

namespace DiskCleaner.App;

/// <summary>Строка окна очистки. Target == null — это корзина.</summary>
public sealed class CleanupRow : INotifyPropertyChanged
{
    private bool _isChecked;
    private long _bytes;
    private string _sizeText = "считаю…";

    public CleanupRow(CleanupTarget? target, string name, string description, bool isChecked, bool needsAdmin)
    {
        Target = target;
        Name = name;
        Description = description;
        _isChecked = isChecked;
        AdminVisibility = needsAdmin ? Visibility.Visible : Visibility.Collapsed;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public CleanupTarget? Target { get; }
    public bool IsRecycleBin => Target is null;
    public string Name { get; }
    public string Description { get; }
    public Visibility AdminVisibility { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set { _isChecked = value; OnChanged(); }
    }

    public long Bytes
    {
        get => _bytes;
        set { _bytes = value; OnChanged(); }
    }

    public string SizeText
    {
        get => _sizeText;
        set { _sizeText = value; OnChanged(); }
    }

    private void OnChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
