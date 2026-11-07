using System.Windows.Input;
using Avalonia;
using Avalonia.Media;
using HikingPicker.Models;

namespace HikingPicker.Desktop.ViewModels;

/// <summary>一张卡片，把 Model 转成可直接绑定的展示属性，并维护悬停/选中态。</summary>
public sealed class HikeCardViewModel : ViewModelBase
{
    private readonly MainWindowViewModel _owner;
    private bool _isHovered;
    private bool _isSelected;

    public HikeCardViewModel(HikeSpot spot, MainWindowViewModel owner)
    {
        Spot = spot;
        _owner = owner;
        ToggleStarCommand = new RelayCommand(_ => _owner.ToggleStar(Spot.Name));
        ViewDetailCommand = new RelayCommand(_ => _owner.SelectSpot(Spot));
        ViewMapCommand = new RelayCommand(_ => _owner.ViewOnMap(Spot));
        ViewPhotosCommand = new RelayCommand(_ =>
        {
            _owner.SelectSpot(Spot);
            _owner.OpenPhotosCommand.Execute(null);
        });
    }

    public HikeSpot Spot { get; }
    public ICommand ToggleStarCommand { get; }
    public ICommand ViewDetailCommand { get; }
    public ICommand ViewMapCommand { get; }
    public ICommand ViewPhotosCommand { get; }

    public string Name => Spot.Name;
    public string CityText => string.IsNullOrWhiteSpace(Spot.City) ? Spot.Province : Spot.City;
    public string FlagText => Spot.SourceBadgeText;
    public string Description => Spot.Description;
    public string Tags => string.Join("   ", Spot.Tags);
    public string NavText => "导航 / 入口：" + Spot.NavPoint;

    /// <summary>组合筛选维度在卡片上的可读回显；热度如实标成离线估算，不冒充实时流量。</summary>
    public string InsightText
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Spot.GradeText)) parts.Add(Spot.GradeText);
            parts.Add("适宜 " + Spot.SeasonText);
            parts.Add(Spot.PopularityText + "（离线估算）");
            parts.Add(Spot.Terrain);
            if (Spot.HasMeasuredRoute) parts.Add("含实测 GPS");
            return string.Join("   ·   ", parts);
        }
    }
    public string MetaText => $"{Spot.LevelText}   ·   {Spot.ElevationText}   ·   {Spot.DistanceText}   ·   {Spot.LocationText}" +
                             (Spot.HasRoutes ? $"   ·   {Spot.Routes.Count} 条路线" : string.Empty);
    public bool HasTrack => Spot.HasTrack;
    public bool HasCoordinate => Spot.HasCoordinate;
    public string TrackButtonText => Spot.HasRoutes ? $"查看 {Spot.Routes.Count} 条路线" : "在地图定位";

    public IBrush CityBadgeBrush => UiBrush.Get(Spot.Source == "国家林草局" ? "#FAEEDA" :
        Spot.Source == "开放数据" ? "#EEEDFE" :
        Spot.Source == "自建导入" ? "#FBEAF0" :
        Spot.City == "中山" ? "#E1F5EE" : "#E6F1FB");

    public IBrush CityTextBrush => UiBrush.Get(Spot.Source == "国家林草局" ? "#854F0B" :
        Spot.Source == "开放数据" ? "#534AB7" :
        Spot.Source == "自建导入" ? "#993556" :
        Spot.City == "中山" ? "#0F6E56" : "#185FA5");

    public IBrush FlagBadgeBrush => UiBrush.Get(Spot.Source == "国家林草局" ? "#FAEEDA" :
        Spot.Source == "开放数据" ? "#EEEDFE" : "#F1EFE8");
    public IBrush FlagTextBrush => UiBrush.Get(Spot.Source == "国家林草局" ? "#B87517" :
        Spot.Source == "开放数据" ? "#534AB7" : "#5F5E5A");

    public string StarGlyph => _owner.IsStarred(Spot.Name) ? "★" : "☆";
    public IBrush StarBrush => UiBrush.Get(_owner.IsStarred(Spot.Name) ? "#B87517" : "#8A9791");

    /// <summary>鼠标划过时用亮色高亮，选中态再深一档。</summary>
    public IBrush CardBackground => UiBrush.Get(
        _isSelected ? "#DCF3E9" :
        _isHovered ? "#EDFBF4" :
        _owner.IsPicked(Spot.Name) ? "#FFF7E8" : "#FFFFFF");

    public IBrush CardBorder => UiBrush.Get(
        _isSelected ? "#0F6E56" :
        _isHovered ? "#1D9E75" :
        _owner.IsPicked(Spot.Name) ? "#B87517" : "#E4E8E6");

    public Thickness CardThickness => new(_isSelected || _isHovered || _owner.IsPicked(Spot.Name) ? 2 : 1);

    /// <summary>交给主 VM 统一调度，保证同一时刻只有一张卡片处于悬停高亮。</summary>
    public void SetHovered(bool value) => _owner.SetHoveredCard(this, value);

    internal void ApplyHovered(bool value)
    {
        if (_isHovered == value) return;
        _isHovered = value;
        Refresh();
    }

    public void SetSelected(bool value)
    {
        if (_isSelected == value) return;
        _isSelected = value;
        Refresh();
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(StarGlyph));
        OnPropertyChanged(nameof(StarBrush));
        OnPropertyChanged(nameof(CardBackground));
        OnPropertyChanged(nameof(CardBorder));
        OnPropertyChanged(nameof(CardThickness));
        OnPropertyChanged(nameof(HasTrack));
        OnPropertyChanged(nameof(TrackButtonText));
    }
}
