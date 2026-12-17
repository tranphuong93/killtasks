using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using KillTask.Core.Models;

namespace KillTask.Models;

public sealed class AppGroupItem : INotifyPropertyChanged
{
    private string _appName = string.Empty;
    private string _executablePath = string.Empty;
    private string _directoryPath = string.Empty;
    private string _companyName = string.Empty;
    private ImageSource? _icon;
    private bool _hasVisibleWindow;
    private ImportanceLevel _importance;
    private string _importanceBadge = string.Empty;
    private string _importanceReason = string.Empty;
    private bool _isExpanded;
    private int _processCount;

    public string GroupKey { get; init; } = string.Empty;

    public string AppName
    {
        get => _appName;
        set => SetField(ref _appName, value);
    }

    public string ExecutablePath
    {
        get => _executablePath;
        set => SetField(ref _executablePath, value);
    }

    public string DirectoryPath
    {
        get => _directoryPath;
        set => SetField(ref _directoryPath, value);
    }

    public string CompanyName
    {
        get => _companyName;
        set => SetField(ref _companyName, value);
    }

    public ImageSource? Icon
    {
        get => _icon;
        set => SetField(ref _icon, value);
    }

    public bool HasVisibleWindow
    {
        get => _hasVisibleWindow;
        set => SetField(ref _hasVisibleWindow, value);
    }

    public ImportanceLevel Importance
    {
        get => _importance;
        set => SetField(ref _importance, value);
    }

    public string ImportanceBadge
    {
        get => _importanceBadge;
        set => SetField(ref _importanceBadge, value);
    }

    public string ImportanceReason
    {
        get => _importanceReason;
        set => SetField(ref _importanceReason, value);
    }

    public int ProcessCount
    {
        get => _processCount;
        set => SetField(ref _processCount, value);
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetField(ref _isExpanded, value);
    }

    public ObservableCollection<ProcessItem> Processes { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
