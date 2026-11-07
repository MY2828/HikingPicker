using System.Windows.Input;
using Avalonia;
using Avalonia.Media;
using HikingPicker.Models;

namespace HikingPicker.Desktop.ViewModels;

/// <summary>详情面板里的一条可选登山路线。</summary>
public sealed class RouteOptionViewModel : ViewModelBase
{
    private readonly MainWindowViewModel _owner;
    private bool _isSelected;

    public RouteOptionViewModel(HikeRoute route, MainWindowViewModel owner)
    {
        Route = route;
        _owner = owner;
        SelectCommand = new RelayCommand(_ => _owner.SelectRoute(Route));
    }

    public HikeRoute Route { get; }
    public ICommand SelectCommand { get; }

    public string Name => Route.Name;
    public string Meta => Route.MetaText;
    public string Alt => Route.AltText;
    public string Badge => Route.BadgeText;
    public string Note => Route.Note;
    public string Kind => Route.Kind;
    public string DistanceText => $"{Route.DistanceKm:0.#} km";
    public string AscentText => $"↑ {Route.AscentM:0} m";
    public string HoursText => $"{Route.Hours:0.#} h";
    public string LevelText => Route.LevelText;

    public IBrush BadgeBrush => UiBrush.Get(Route.IsMeasured ? "#E4F0FB" : "#FFF0E2");
    public IBrush BadgeTextBrush => UiBrush.Get(Route.IsMeasured ? "#1668B8" : "#B25A16");

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!SetField(ref _isSelected, value)) return;
            OnPropertyChanged(nameof(Background));
            OnPropertyChanged(nameof(BorderBrush));
            OnPropertyChanged(nameof(BorderThickness));
        }
    }

    public IBrush Background => UiBrush.Get(_isSelected ? "#E5F6EE" : "#FFFFFF");
    public IBrush BorderBrush => UiBrush.Get(_isSelected ? "#12996B" : "#E2EAE5");
    public Thickness BorderThickness => new(_isSelected ? 2 : 1);
}

/// <summary>「我的记录」里的一条最近查看。</summary>
public sealed class RecentItemViewModel
{
    public RecentItemViewModel(string name, string detail, ICommand openCommand)
    {
        Name = name;
        Detail = detail;
        OpenCommand = openCommand;
    }

    public string Name { get; }
    public string Detail { get; }
    public ICommand OpenCommand { get; }
}
