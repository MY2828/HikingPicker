using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using HikingPicker.BLL;
using HikingPicker.DAL;
using HikingPicker.Desktop.Services;
using HikingPicker.Desktop.Views;
using HikingPicker.Models;

namespace HikingPicker.Desktop.ViewModels;

public sealed class MainWindowViewModel : ViewModelBase
{
    private readonly IHikeRepository _repository;
    private readonly IClipboardService _clipboard;
    private readonly IFileDialogService _dialog;
    private readonly OnlineHikeService _online;
    private readonly UserSession _session;
    private readonly Window _owner;
    private readonly IPhotoLibrary _photos;
    private CancellationTokenSource? _coverCts;

    private HikeService _service;
    private List<HikeSpot> _current = new();
    private string? _pickedName;
    private HikeCardViewModel? _selectedCard;
    private HikeCardViewModel? _hoveredCard;
    private HikeSpot? _selectedSpot;
    private HikeRoute? _selectedRoute;
    private LoginViewModel _login;
    private bool _isLoginVisible;
    private bool _isUserMenuOpen;
    private bool _restoring;

    private string _selectedProvince = "全部省份";
    private string _selectedCity = "全部城市";
    private string _selectedLevel = "全部强度";
    private string _selectedSort = "默认（强度 → 耗时）";
    private string _selectedSeason = "全部季节";
    private string _selectedPopularity = "全部热度";
    private string _selectedTerrain = "全部地形";
    private string _selectedTrackSource = "全部轨迹";
    private string _keyword = string.Empty;
    private string _statusText = string.Empty;
    private string[] _cityOptions = { "全部城市" };
    private IReadOnlyList<HikeSpot> _mapSpots = Array.Empty<HikeSpot>();
    private int _resultCount;
    private bool _hasNoResult;
    private int _starCount;
    private int _mainTabIndex;
    private int _sideTabIndex;
    private Bitmap? _coverImage;
    private string _coverBadgeText = string.Empty;
    private string _coverSourceText = string.Empty;
    private string _photoStatusText = string.Empty;
    private bool _hasCover;
    private bool _isLoadingPhoto;

    // 全库 455 条线路，卡片控件一次性全建会拖慢启动与输入。列表按页渲染，
    // 筛选结果 _current 仍是全量（地图点位、随机挑、导出都基于它）。
    private const int PageSize = 60;
    private int _pageIndex = 1;

    public MainWindowViewModel(
        IHikeRepository repository,
        HikeService service,
        IClipboardService clipboard,
        IFileDialogService dialog,
        OnlineHikeService online,
        UserSession session,
        Window owner,
        IPhotoLibrary? photoLibrary = null)
    {
        _repository = repository;
        _service = service;
        _clipboard = clipboard;
        _dialog = dialog;
        _online = online;
        _session = session;
        _owner = owner;
        _photos = photoLibrary ?? new PhotoLibrary();

        _online.StateChanged += () =>
        {
            OnPropertyChanged(nameof(OnlineStatusText));
            OnPropertyChanged(nameof(IsOnline));
        };

        ProvinceOptions = service.ProvinceOptions.ToArray();

        LuckyCommand = new RelayCommand(Lucky);
        PrevPageCommand = new RelayCommand(_ => GoPage(-1));
        NextPageCommand = new RelayCommand(_ => GoPage(1));
        ResetCommand = new RelayCommand(Reset);
        CopyCommand = new RelayCommand(_ => CopyList());
        ClearStarsCommand = new RelayCommand(ClearStars);
        RefreshOnlineCommand = new RelayCommand(_ => StartOnlineRefresh());
        ImportCommand = new RelayCommand(_ => Import());
        ExportCommand = new RelayCommand(p => Export(p as string));
        SelectCommand = new RelayCommand(p => { if (p is HikeSpot s) SelectSpot(s); });
        ViewOnMapCommand = new RelayCommand(p => { if (p is HikeSpot s) ViewOnMap(s); });
        OpenLargeMapCommand = new RelayCommand(_ => OpenLargeMap());
        ShowDetailCommand = new RelayCommand(_ => SideTabIndex = 0);
        ShowCandidatesCommand = new RelayCommand(_ => SideTabIndex = 1);
        ShowMyRecordsCommand = new RelayCommand(_ => { SideTabIndex = 2; IsUserMenuOpen = false; });
        ToggleSelectedStarCommand = new RelayCommand(_ => ToggleSelectedStar());
        ExportSelectedGpxCommand = new RelayCommand(_ => ExportSelectedGpx());
        SelectRouteCommand = new RelayCommand(p => { if (p is HikeRoute r) SelectRoute(r); });
        ViewRouteOnMapCommand = new RelayCommand(_ => ViewRouteOnMap());
        SelectRecentCommand = new RelayCommand(p =>
        {
            if (p is RecentItemViewModel item)
            {
                var spot = _service.Find(item.Name);
                if (spot is not null) { SelectSpot(spot); SideTabIndex = 0; }
            }
        });
        RestorePreferenceCommand = new RelayCommand(_ =>
        {
            RestorePreference();
            IsUserMenuOpen = false;
            StatusText = "已恢复上次保存的筛选与选择";
        });
        SwitchUserCommand = new RelayCommand(_ => ShowLogin());
        LogoutCommand = new RelayCommand(_ => ShowLogin(true));
        ToggleUserMenuCommand = new RelayCommand(_ => IsUserMenuOpen = !IsUserMenuOpen);
        SavePreferenceCommand = new RelayCommand(_ => { SavePreference(); StatusText = "当前筛选与选择已保存到本机"; IsUserMenuOpen = false; });
        OpenPhotosCommand = new RelayCommand(_ =>
        {
            if (SelectedSpot is not null) PhotoGalleryRequested?.Invoke(SelectedSpot);
        });

        _login = CreateLoginViewModel();
        _isLoginVisible = true;

        RebuildTags();
        RebuildCityOptions();
        ApplyQuery();
        RebuildCandidates();
        RebuildRecentItems();
        StatusText = $"共收录 {TotalCount} 条线路，当前筛出 {_current.Count} 条 · 请先登录或选择游客模式";
    }

    public ObservableCollection<HikeCardViewModel> Results { get; } = new();
    public ObservableCollection<CandidateViewModel> Candidates { get; } = new();
    public ObservableCollection<TagOption> TagOptions { get; } = new();
    public ObservableCollection<RouteOptionViewModel> RouteOptions { get; } = new();
    public ObservableCollection<RecentItemViewModel> RecentItems { get; } = new();

    /// <summary>地图控件请求聚焦点位；参数为 null 时表示只刷新视图。</summary>
    public event Action<HikeSpot?>? FocusMapRequested;

    /// <summary>切到地图页签后请求按当前路线自动适配视野。</summary>
    public event Action? RouteFitRequested;

    public string[] ProvinceOptions { get; }

    public string[] CityOptions
    {
        get => _cityOptions;
        private set => SetField(ref _cityOptions, value);
    }

    public string[] LevelOptions { get; } =
    {
        "全部强度", "散步（1h 内）", "轻松（1.5–2.5h）", "进阶（3–5h）", "硬核（5h+）"
    };

    public string[] SortOptions { get; } =
    {
        "默认（强度 → 耗时）", "耗时从短到长", "海拔从高到低", "按名称", "参考热度从高到低"
    };

    /// <summary>季节 / 参考热度 / 地形 / 轨迹来源：四个新增的组合筛选维度。</summary>
    public string[] SeasonOptions => HikeInsights.SeasonOptions;
    public string[] PopularityOptions => HikeInsights.PopularityOptions;
    public string[] TerrainOptions => HikeInsights.TerrainOptions;
    public string[] TrackSourceOptions => HikeInsights.TrackSourceOptions;

    public int TotalCount => _service.All.Count;
    public int ProvinceCount => _service.All.Where(s => !string.IsNullOrWhiteSpace(s.Province))
        .Select(s => s.Province).Distinct(StringComparer.Ordinal).Count();
    public int OfficialCount => _service.All.Count(s => s.IsOfficialTrail);
    public int ScenicCount => _service.All.Count(s => s.IsScenicRoute);
    public int CountyCount => _service.All.Count(s => !string.IsNullOrWhiteSpace(s.Grade));
    public int MeasuredCount => _service.All.Count(s => s.HasMeasuredRoute);
    public int OnlineCount => _service.All.Count(s => s.Source == "开放数据");
    public int RouteTotalCount => _service.All.Sum(s => s.Routes.Count);
    public bool IsOnline => _online.IsOnline;
    public string OnlineStatusText => _online.StatusText;

    // ---------- 登录与用户态 ----------

    public LoginViewModel Login
    {
        get => _login;
        private set => SetField(ref _login, value);
    }

    public bool IsLoginVisible
    {
        get => _isLoginVisible;
        private set
        {
            if (!SetField(ref _isLoginVisible, value)) return;
            OnPropertyChanged(nameof(IsShellInteractive));
        }
    }

    public bool IsShellInteractive => !IsLoginVisible;

    public bool IsUserMenuOpen
    {
        get => _isUserMenuOpen;
        set => SetField(ref _isUserMenuOpen, value);
    }

    public string UserDisplayName => _session.IsLoggedIn ? _session.DisplayName : "未登录";

    public string UserInitial => string.IsNullOrEmpty(UserDisplayName) ? "·" : UserDisplayName[..1];

    public bool IsGuestMode => _session.IsGuest;

    public string UserBadgeText => _session.IsGuest ? "游客模式" : "本地账户";

    public string PreferenceSummaryText => _session.Pref.FilterSummary;

    public int RecentCount => RecentItems.Count;
    public bool HasNoRecentItems => RecentItems.Count == 0;
    public int SavedRouteChoiceCount => _session.Pref.RouteChoices.Count;

    /// <summary>启动参数 --guest 时直接以游客身份进入主界面。</summary>
    public void AutoLoginGuest()
    {
        _session.LoginAsGuest();
        OnSignedIn();
    }

    private LoginViewModel CreateLoginViewModel()
    {
        var vm = new LoginViewModel(_session);
        vm.SignedIn += OnSignedIn;
        return vm;
    }

    private void OnSignedIn()
    {
        SavePreference();
        _service = new HikeService(_repository, new UserScopedStarStore(_session));
        IsLoginVisible = false;
        IsUserMenuOpen = false;
        RestorePreference();
        OnPropertyChanged(nameof(UserDisplayName));
        OnPropertyChanged(nameof(UserInitial));
        OnPropertyChanged(nameof(UserBadgeText));
        OnPropertyChanged(nameof(IsGuestMode));
        RefreshStats();
        StatusText = $"欢迎回来，{_session.DisplayName}　·　已恢复上次的筛选、候选与路线选择";
    }

    private void ShowLogin(bool logout = false)
    {
        SavePreference();
        if (logout) _session.Logout();
        IsUserMenuOpen = false;
        Login = CreateLoginViewModel();
        IsLoginVisible = true;
        StatusText = "已退出到登录界面，登录后可恢复上次的记录";
    }

    /// <summary>把当前筛选与标签写回当前用户；未登录时不落盘。</summary>
    public void SavePreference()
    {
        if (!_session.IsLoggedIn || _restoring) return;
        _session.Pref.Province = SelectedProvince;
        _session.Pref.City = SelectedCity;
        _session.Pref.Level = SelectedLevel;
        _session.Pref.Sort = SelectedSort;
        _session.Pref.Season = SelectedSeason;
        _session.Pref.Popularity = SelectedPopularity;
        _session.Pref.Terrain = SelectedTerrain;
        _session.Pref.TrackSource = SelectedTrackSource;
        _session.Pref.Keyword = Keyword;
        _session.Pref.Tags = TagOptions.Where(t => t.IsSelected).Select(t => t.Name).ToList();
        _session.Pref.MainTabIndex = MainTabIndex;
        _session.Pref.LastSelectedName = SelectedSpot?.Name ?? string.Empty;
        _session.Save();
        OnPropertyChanged(nameof(PreferenceSummaryText));
        OnPropertyChanged(nameof(RecentCount));
        OnPropertyChanged(nameof(SavedRouteChoiceCount));
    }

    /// <summary>登录 / 点「恢复上次筛选」时，把用户偏好整套还原到界面。</summary>
    public void RestorePreference()
    {
        _restoring = true;
        try
        {
            var pref = _session.Pref;
            _selectedProvince = ProvinceOptions.Contains(pref.Province) ? pref.Province : ProvinceOptions[0];
            _selectedLevel = LevelOptions.Contains(pref.Level) ? pref.Level : LevelOptions[0];
            _selectedSort = SortOptions.Contains(pref.Sort) ? pref.Sort : SortOptions[0];
            _selectedSeason = SeasonOptions.Contains(pref.Season) ? pref.Season : SeasonOptions[0];
            _selectedPopularity = PopularityOptions.Contains(pref.Popularity) ? pref.Popularity : PopularityOptions[0];
            _selectedTerrain = TerrainOptions.Contains(pref.Terrain) ? pref.Terrain : TerrainOptions[0];
            _selectedTrackSource = TrackSourceOptions.Contains(pref.TrackSource) ? pref.TrackSource : TrackSourceOptions[0];
            _keyword = pref.Keyword ?? string.Empty;

            foreach (var old in TagOptions) old.PropertyChanged -= OnTagChanged;
            TagOptions.Clear();
            var wanted = new HashSet<string>(pref.Tags, StringComparer.Ordinal);
            foreach (var name in _service.AllTags)
            {
                var option = new TagOption(name) { IsSelected = wanted.Contains(name) };
                option.PropertyChanged += OnTagChanged;
                TagOptions.Add(option);
            }

            RebuildCityOptions();
            _selectedCity = CityOptions.Contains(pref.City) ? pref.City : "全部城市";
            OnPropertyChanged(nameof(SelectedProvince));
            OnPropertyChanged(nameof(SelectedCity));
            OnPropertyChanged(nameof(SelectedLevel));
            OnPropertyChanged(nameof(SelectedSort));
            OnPropertyChanged(nameof(SelectedSeason));
            OnPropertyChanged(nameof(SelectedPopularity));
            OnPropertyChanged(nameof(SelectedTerrain));
            OnPropertyChanged(nameof(SelectedTrackSource));
            OnPropertyChanged(nameof(Keyword));

            ApplyQuery();
            RebuildCandidates();
            RebuildRecentItems();
            _mainTabIndex = pref.MainTabIndex is 0 or 1 ? pref.MainTabIndex : 0;
            OnPropertyChanged(nameof(MainTabIndex));

            if (!string.IsNullOrWhiteSpace(pref.LastSelectedName))
            {
                var spot = _service.Find(pref.LastSelectedName);
                if (spot is not null) SelectSpot(spot, persist: false);
            }
        }
        finally
        {
            _restoring = false;
        }
        OnPropertyChanged(nameof(PreferenceSummaryText));
    }

    // ---------- 筛选属性 ----------

    public string SelectedProvince
    {
        get => _selectedProvince;
        set
        {
            if (!SetField(ref _selectedProvince, value ?? "全部省份")) return;
            _selectedCity = "全部城市";
            RebuildCityOptions();
            OnPropertyChanged(nameof(SelectedCity));
            ApplyQuery();
        }
    }

    public string SelectedCity
    {
        get => _selectedCity;
        set { if (SetField(ref _selectedCity, value ?? "全部城市")) ApplyQuery(); }
    }

    public string SelectedLevel
    {
        get => _selectedLevel;
        set { if (SetField(ref _selectedLevel, value)) ApplyQuery(); }
    }

    public string SelectedSort
    {
        get => _selectedSort;
        set { if (SetField(ref _selectedSort, value)) ApplyQuery(); }
    }

    public string SelectedSeason
    {
        get => _selectedSeason;
        set { if (SetField(ref _selectedSeason, value)) ApplyQuery(); }
    }

    public string SelectedPopularity
    {
        get => _selectedPopularity;
        set { if (SetField(ref _selectedPopularity, value)) ApplyQuery(); }
    }

    public string SelectedTerrain
    {
        get => _selectedTerrain;
        set { if (SetField(ref _selectedTerrain, value)) ApplyQuery(); }
    }

    public string SelectedTrackSource
    {
        get => _selectedTrackSource;
        set { if (SetField(ref _selectedTrackSource, value)) ApplyQuery(); }
    }

    public string Keyword
    {
        get => _keyword;
        set { if (SetField(ref _keyword, value)) ApplyQuery(); }
    }

    public string StatusText
    {
        get => _statusText;
        set => SetField(ref _statusText, value);
    }

    public int ResultCount
    {
        get => _resultCount;
        private set => SetField(ref _resultCount, value);
    }

    public bool HasNoResult
    {
        get => _hasNoResult;
        private set
        {
            if (SetField(ref _hasNoResult, value)) OnPropertyChanged(nameof(HasResults));
        }
    }

    public bool HasResults => !HasNoResult;

    /// <summary>0 = 线路卡片，1 = 软件内嵌地图。</summary>
    public int MainTabIndex
    {
        get => _mainTabIndex;
        set
        {
            if (!SetField(ref _mainTabIndex, value)) return;
            if (value == 1)
            {
                // 还没选线路也直接给出一条完整轨迹，避免地图只剩孤零零的定位点。
                if (SelectedSpot is null && Results.Count > 0)
                {
                    SelectedSpot = Results[0].Spot;
                    RebuildRouteOptions();
                }
                RouteFitRequested?.Invoke();
            }
            SavePreference();
        }
    }

    /// <summary>0 = 线路详情，1 = 候选清单，2 = 我的记录。</summary>
    public int SideTabIndex
    {
        get => _sideTabIndex;
        set => SetField(ref _sideTabIndex, value);
    }

    public int StarCount
    {
        get => _starCount;
        private set
        {
            if (SetField(ref _starCount, value)) OnPropertyChanged(nameof(StarButtonText));
        }
    }

    public bool HasNoStars => StarCount == 0;
    public string StarButtonText => $"候选清单 ({StarCount})";

    public IReadOnlyList<HikeSpot> MapSpots
    {
        get => _mapSpots;
        private set => SetField(ref _mapSpots, value);
    }

    public string MapSummaryText => SelectedRoute is null
        ? $"当前筛选 {MapSpots.Count} 个可定位点位 · 在右侧选一条登山路线即可显示完整轨迹"
        : $"{SelectedSpot?.Name} · {SelectedRoute.Name}　|　{SelectedRoute.MetaText}　|　滚轮缩放 / 拖动平移";

    // ---------- 选中线路与登山路线 ----------

    public HikeSpot? SelectedSpot
    {
        get => _selectedSpot;
        private set
        {
            if (!SetField(ref _selectedSpot, value)) return;
            foreach (var name in new[]
            {
                nameof(HasSelection), nameof(DetailTitle), nameof(DetailSubtitle), nameof(DetailMeta),
                nameof(DetailTags), nameof(DetailDescription), nameof(DetailNav), nameof(DetailRoute),
                nameof(DetailSource), nameof(DetailCoordinate), nameof(DetailTrack),
                nameof(SelectedStarGlyph), nameof(CanExportGpx), nameof(HasRoutes),
                nameof(RoutePanelTitle), nameof(MapSummaryText)
            }) OnPropertyChanged(name);
        }
    }

    public HikeRoute? SelectedRoute
    {
        get => _selectedRoute;
        private set
        {
            if (!SetField(ref _selectedRoute, value)) return;
            foreach (var name in new[]
            {
                nameof(HasRoute), nameof(RouteMetaText), nameof(RouteNoteText), nameof(RouteBadgeText),
                nameof(RouteWaypointText), nameof(RouteNoticeText), nameof(CanExportGpx),
                nameof(MapSummaryText)
            }) OnPropertyChanged(name);
        }
    }

    public bool HasSelection => SelectedSpot is not null;
    public bool HasRoutes => SelectedSpot?.HasRoutes == true;
    public bool HasRoute => SelectedRoute is not null;
    public bool CanExportGpx => SelectedSpot?.HasTrack == true || SelectedRoute?.IsMeasured == true;

    public string RoutePanelTitle => SelectedSpot is null
        ? "登山路线选择"
        : $"登山路线选择 · {SelectedSpot.Routes.Count} 条可选";

    public string RouteMetaText => SelectedRoute is null
        ? string.Empty
        : string.IsNullOrEmpty(SelectedRoute.AltText)
            ? SelectedRoute.MetaText
            : $"{SelectedRoute.MetaText}　·　{SelectedRoute.AltText}";
    public string RouteNoteText => SelectedRoute?.Note ?? string.Empty;
    public string RouteBadgeText => SelectedRoute?.BadgeText ?? string.Empty;

    public string RouteWaypointText => SelectedRoute is null
        ? string.Empty
        : string.Join("　→　", SelectedRoute.NamedWaypoints.Select(w => w.Label));

    public string RouteNoticeText => SelectedRoute is null
        ? string.Empty
        : SelectedRoute.IsMeasured
            ? "这条是导入的实测 GPS 轨迹，可作为行进参考；出发前仍请核实现地路况与管制信息。"
            : "示意走向：按线路里程与爬升生成的形态演示，不是实测 GPS 轨迹，不可用于导航。想看真实轨迹请用「导入 GPX / CSV」。";

    public string DetailTitle => SelectedSpot?.Name ?? "点一张卡片，查看完整线路与登山路线";
    public string DetailSubtitle => SelectedSpot is null
        ? "选中的线路会在这里展开：位置、强度、看点、导航口、可选登山路线与景点特色。"
        : $"{SelectedSpot.LocationText}　·　{SelectedSpot.Region}　·　{SelectedSpot.Area}";
    public string DetailMeta => SelectedSpot is null ? string.Empty :
        $"{SelectedSpot.LevelText}　|　{SelectedSpot.ElevationText}　|　{SelectedSpot.DistanceText}　|　{SelectedSpot.Duration}";
    public string DetailTags => SelectedSpot is null ? string.Empty : "看点：" + string.Join(" · ", SelectedSpot.Tags);
    public string DetailDescription => SelectedSpot?.Description ?? string.Empty;
    public string DetailNav => SelectedSpot is null ? string.Empty : "导航 / 登山口：" + SelectedSpot.NavPoint;
    public string DetailRoute => SelectedSpot is null ? string.Empty :
        string.IsNullOrWhiteSpace(SelectedSpot.StartPoint) && string.IsNullOrWhiteSpace(SelectedSpot.EndPoint)
            ? string.Empty
            : $"起终点：{SelectedSpot.StartPoint} → {SelectedSpot.EndPoint}";
    public string DetailSource => SelectedSpot is null ? string.Empty :
        $"来源：{SelectedSpot.Source}" +
        (SelectedSpot.Batch.HasValue ? $"（第 {SelectedSpot.Batch.Value} 批国家森林步道，属规划线路）" : string.Empty);
    public string DetailCoordinate => SelectedSpot is null ? string.Empty :
        SelectedSpot.HasCoordinate
            ? $"坐标：{SelectedSpot.Latitude:0.0000}°N, {SelectedSpot.Longitude:0.0000}°E　·　{SelectedSpot.CoordinateKindText}"
            : "坐标：暂无";
    public string DetailTrack => SelectedSpot is null ? string.Empty :
        $"地图轨迹：已为这条线路准备 {SelectedSpot.Routes.Count} 条可选路线" +
        (SelectedSpot.HasTrack ? "（含 1 条导入的实测 GPS 轨迹）" : "（均为示意走向）");
    public string SelectedStarGlyph => SelectedSpot is not null && _service.IsStarred(SelectedSpot.Name) ? "★ 已加入候选" : "☆ 加入候选";

    // ---------- 命令 ----------

    public ICommand LuckyCommand { get; }
    public ICommand PrevPageCommand { get; }
    public ICommand NextPageCommand { get; }
    public ICommand ResetCommand { get; }

    public int PageIndex => _pageIndex;
    public int PageCount => Math.Max(1, (_current.Count + PageSize - 1) / PageSize);
    public bool CanPrevPage => PageIndex > 1;
    public bool CanNextPage => PageIndex < PageCount;
    public string PageText => $"第 {PageIndex} / {PageCount} 页　·　本页 {Results.Count} 条 / 共筛出 {_current.Count} 条";

    private void NotifyPageChanged()
    {
        foreach (var name in new[]
        {
            nameof(PageIndex), nameof(PageCount), nameof(CanPrevPage),
            nameof(CanNextPage), nameof(PageText)
        }) OnPropertyChanged(name);
    }

    /// <summary>只渲染当前页，并把悬停/选中态接回新卡片。</summary>
    private void RebuildPage(string? hoveredName)
    {
        var selectedName = _selectedCard?.Spot.Name ?? SelectedSpot?.Name;
        _selectedCard?.SetSelected(false);
        _selectedCard = null;
        _hoveredCard = null;
        Results.Clear();
        foreach (var spot in _current.Skip((PageIndex - 1) * PageSize).Take(PageSize))
            Results.Add(new HikeCardViewModel(spot, this));

        if (hoveredName is not null)
        {
            _hoveredCard = Results.FirstOrDefault(c => c.Spot.Name == hoveredName);
            _hoveredCard?.ApplyHovered(true);
        }
        if (selectedName is not null)
        {
            _selectedCard = Results.FirstOrDefault(c => c.Spot.Name == selectedName);
            _selectedCard?.SetSelected(true);
        }
        NotifyPageChanged();
    }

    private void GoPage(int delta)
    {
        var next = Math.Clamp(_pageIndex + delta, 1, PageCount);
        if (next == _pageIndex) return;
        _pageIndex = next;
        RebuildPage(null);
        StatusText = $"当前筛出 {_current.Count} 条 · 第 {PageIndex}/{PageCount} 页";
    }

    /// <summary>从「最近查看」或随机挑中不在本页的线路时，自动翻到它所在的页。</summary>
    private void EnsurePageContains(string name)
    {
        var index = _current.FindIndex(s => s.Name == name);
        if (index < 0) return;
        var target = index / PageSize + 1;
        if (target == _pageIndex) return;
        _pageIndex = target;
        RebuildPage(null);
    }

    public ICommand CopyCommand { get; }
    public ICommand ClearStarsCommand { get; }
    public ICommand RefreshOnlineCommand { get; }
    public ICommand ImportCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand SelectCommand { get; }
    public ICommand ViewOnMapCommand { get; }
    public ICommand OpenLargeMapCommand { get; }
    public ICommand ShowDetailCommand { get; }
    public ICommand ShowCandidatesCommand { get; }
    public ICommand ShowMyRecordsCommand { get; }
    public ICommand ToggleSelectedStarCommand { get; }
    public ICommand ExportSelectedGpxCommand { get; }
    public ICommand SelectRouteCommand { get; }
    public ICommand ViewRouteOnMapCommand { get; }
    public ICommand SelectRecentCommand { get; }
    public ICommand RestorePreferenceCommand { get; }
    public ICommand SwitchUserCommand { get; }
    public ICommand LogoutCommand { get; }
    public ICommand ToggleUserMenuCommand { get; }
    public ICommand SavePreferenceCommand { get; }
    public ICommand OpenPhotosCommand { get; }

    public bool IsStarred(string name) => _service.IsStarred(name);
    public bool IsPicked(string name) => _pickedName == name;

    public void SetHoveredCard(HikeCardViewModel card, bool value)
    {
        if (value)
        {
            if (_hoveredCard is not null && !ReferenceEquals(_hoveredCard, card))
                _hoveredCard.ApplyHovered(false);
            _hoveredCard = card;
        }
        else if (ReferenceEquals(_hoveredCard, card))
        {
            _hoveredCard = null;
        }
        card.ApplyHovered(value);
    }

    public void ToggleStar(string name)
    {
        _service.ToggleStar(name);
        RefreshAfterStarChange();
        SavePreference();
    }

    /// <summary>单击卡片：展开详情、装载该线路的可选路线、记录到「最近查看」。</summary>
    public void SelectSpot(HikeSpot spot, bool persist = true)
    {
        EnsurePageContains(spot.Name);
        _selectedCard?.SetSelected(false);
        _selectedCard = Results.FirstOrDefault(c => c.Spot.Name == spot.Name);
        _selectedCard?.SetSelected(true);
        SelectedSpot = _service.Find(spot.Name) ?? spot;
        SideTabIndex = 0;
        StatusText = $"已选中：{spot.Name}　·　{spot.LocationText}";

        RebuildRouteOptions();
        _ = LoadCoverAsync(SelectedSpot);

        if (persist && _session.IsLoggedIn && !_restoring)
        {
            var pref = _session.Pref;
            pref.RecentNames.RemoveAll(n => n == spot.Name);
            pref.RecentNames.Insert(0, spot.Name);
            if (pref.RecentNames.Count > 12) pref.RecentNames.RemoveRange(12, pref.RecentNames.Count - 12);
            pref.LastSelectedName = spot.Name;
            _session.Save();
            RebuildRecentItems();
        }
    }

    // ---------- 景区图片：单击卡片即异步装载 ----------

    /// <summary>请求打开独立图集窗口，由 MainWindow 负责创建与复用窗口实例。</summary>
    public event Action<HikeSpot>? PhotoGalleryRequested;

    public Bitmap? CoverImage { get => _coverImage; private set => SetField(ref _coverImage, value); }
    public string CoverBadgeText { get => _coverBadgeText; private set => SetField(ref _coverBadgeText, value); }
    public string CoverSourceText { get => _coverSourceText; private set => SetField(ref _coverSourceText, value); }
    public string PhotoStatusText { get => _photoStatusText; private set => SetField(ref _photoStatusText, value); }
    public bool HasCover { get => _hasCover; private set => SetField(ref _hasCover, value); }
    public bool IsLoadingPhoto { get => _isLoadingPhoto; private set => SetField(ref _isLoadingPhoto, value); }

    public IPhotoLibrary PhotoLibrary => _photos;

    /// <summary>
    /// 先同步放上本地照片或内置意境图，让点卡片的反馈是即时的；
    /// 再在后台检索真实景区照片，成功后替换封面。切换卡片会取消上一次请求，
    /// 避免慢请求回来把新卡片的图覆盖掉。
    /// </summary>
    private async Task LoadCoverAsync(HikeSpot? spot)
    {
        _coverCts?.Cancel();
        if (spot is null)
        {
            IsLoadingPhoto = false;
            ApplyCover(null, null, string.Empty);
            return;
        }

        var cts = _coverCts = new CancellationTokenSource();
        var instant = _photos.GetInstantCover(spot);
        var hasLocal = instant.Kind == PhotoKind.Local;
        // 没本地照片时先留白并明确写「正在取真实照片」，不要先甩一张意境插画
        // 让人误以为那就是该景区的最终图片。
        ApplyCover(hasLocal ? PhotoImageLoader.Load(instant.FilePath, 760) : null,
                   hasLocal ? instant : null,
                   hasLocal ? "本机照片" : "正在检索该景区真实照片…");
        IsLoadingPhoto = !hasLocal && _photos.OnlineEnabled;

        try
        {
            var items = await _photos.GetPhotosAsync(spot, 3, false, cts.Token);
            if (cts.IsCancellationRequested) return;
            var best = items.FirstOrDefault(p => p.IsRealPhoto) ?? instant;
            ApplyCover(PhotoImageLoader.Load(best.FilePath, 760), best, _photos.LastOnlineStatus);
            IsLoadingPhoto = false;
        }
        catch (OperationCanceledException) { /* 已切换到别的卡片，由新请求接管状态 */ }
        catch (Exception ex)
        {
            IsLoadingPhoto = false;
            PhotoStatusText = "图片载入失败：" + ex.Message;
        }
    }

    private void ApplyCover(Bitmap? bitmap, PhotoItem? item, string status)
    {
        void Apply()
        {
            CoverImage = bitmap;
            HasCover = bitmap is not null;
            CoverBadgeText = item?.BadgeText ?? string.Empty;
            CoverSourceText = item is null ? string.Empty :
                string.Join("　·　", new[] { item.ResolutionText, item.SourceText }
                    .Where(t => !string.IsNullOrWhiteSpace(t)));
            PhotoStatusText = status;
        }
        if (Dispatcher.UIThread.CheckAccess()) Apply();
        else Dispatcher.UIThread.Post(Apply);
    }

    private void RebuildRouteOptions()
    {
        RouteOptions.Clear();
        SelectedRoute = null;
        var spot = SelectedSpot;
        if (spot is null) return;

        foreach (var route in spot.Routes)
            RouteOptions.Add(new RouteOptionViewModel(route, this));

        string? choice = null;
        if (_session.IsLoggedIn)
            _session.Pref.RouteChoices.TryGetValue(spot.Name, out choice);

        var chosen = spot.Routes.FirstOrDefault(r => r.Id == choice) ?? spot.DefaultRoute;
        SelectRoute(chosen, persist: false);
    }

    /// <summary>在详情里选一条登山路线；地图会同步切换到这条轨迹。</summary>
    public void SelectRoute(HikeRoute? route, bool persist = true)
    {
        SelectedRoute = route;
        foreach (var option in RouteOptions)
            option.IsSelected = route is not null && ReferenceEquals(option.Route, route);

        if (persist && route is not null && SelectedSpot is not null && _session.IsLoggedIn && !_restoring)
        {
            _session.Pref.RouteChoices[SelectedSpot.Name] = route.Id;
            _session.Save();
            OnPropertyChanged(nameof(SavedRouteChoiceCount));
        }
        if (MainTabIndex == 1) RouteFitRequested?.Invoke();
    }

    public void ViewRouteOnMap()
    {
        if (SelectedRoute is null)
        {
            StatusText = "先在右侧选一条登山路线，再切到地图";
            return;
        }
        MainTabIndex = 1;
        RouteFitRequested?.Invoke();
        StatusText = $"地图已显示：{SelectedSpot?.Name} · {SelectedRoute.Name}";
    }

    /// <summary>切到软件内嵌地图并聚焦该线路，全程不打开浏览器。</summary>
    public void ViewOnMap(HikeSpot spot)
    {
        SelectSpot(spot);
        MainTabIndex = 1;
        if (SelectedRoute is null) FocusMapRequested?.Invoke(SelectedSpot);
        else RouteFitRequested?.Invoke();
        StatusText = $"已在软件内地图显示：{spot.Name} 的完整路线";
    }

    private void OpenLargeMap()
    {
        if (SelectedSpot is null)
        {
            StatusText = "先点一张卡片选中线路，再放大地图";
            return;
        }
        new TrackWindow(SelectedSpot, SelectedRoute, MapSpots, _dialog).Show(_owner);
        StatusText = $"已打开独立轨迹地图窗口：{SelectedSpot.Name}";
    }

    private void ToggleSelectedStar()
    {
        if (SelectedSpot is null) return;
        ToggleStar(SelectedSpot.Name);
        OnPropertyChanged(nameof(SelectedStarGlyph));
    }

    private async void ExportSelectedGpx()
    {
        if (SelectedSpot?.HasTrack != true)
        {
            StatusText = "这条线路暂无实测轨迹可导出；示意走向不作为轨迹导出";
            return;
        }
        try
        {
            var safe = string.Concat(SelectedSpot.Name.Select(ch =>
                Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
            var path = await _dialog.PickSavePathAsync(safe + ".gpx");
            if (string.IsNullOrWhiteSpace(path)) return;
            _service.ExportGpx(path, SelectedSpot);
            StatusText = "已导出 GPX：" + path;
        }
        catch (Exception ex)
        {
            StatusText = "导出失败：" + ex.Message;
        }
    }

    /// <summary>窗口显示后由 View 调用；自检模式不调用，因此不会触发任何联网请求。</summary>
    public void StartOnlineRefresh()
    {
        _online.LoadCache();
        RebuildTags();
        RebuildCityOptions();
        RefreshStats();
        ApplyQuery();
        _ = RefreshOnlineAsync();
    }

    private async Task RefreshOnlineAsync()
    {
        try
        {
            await _online.RefreshAsync(SelectedProvince == "全部省份" ? null : SelectedProvince);
            RebuildTags();
            RebuildCityOptions();
            RefreshStats();
            ApplyQuery();
        }
        catch (Exception ex)
        {
            StatusText = "在线检索异常，已使用离线库：" + ex.Message;
        }
    }

    private void RebuildCityOptions()
    {
        CityOptions = _service.CityOptionsFor(
            SelectedProvince == "全部省份" ? null : SelectedProvince).ToArray();
        OnPropertyChanged(nameof(CityHintText));
    }

    public string CityHintText => SelectedProvince == "全部省份"
        ? $"全部省份 · {Math.Max(0, CityOptions.Length - 1)} 个城市可选"
        : $"{SelectedProvince} · {Math.Max(0, CityOptions.Length - 1)} 个城市可选";

    private void RebuildTags()
    {
        foreach (var old in TagOptions) old.PropertyChanged -= OnTagChanged;
        TagOptions.Clear();
        foreach (var name in _service.AllTags)
        {
            var option = new TagOption(name);
            option.PropertyChanged += OnTagChanged;
            TagOptions.Add(option);
        }
    }

    private void OnTagChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TagOption.IsSelected)) ApplyQuery();
    }

    private void RefreshStats()
    {
        foreach (var name in new[]
        {
            nameof(TotalCount), nameof(ProvinceCount), nameof(OfficialCount),
            nameof(OnlineCount), nameof(RouteTotalCount), nameof(ScenicCount),
            nameof(CountyCount), nameof(MeasuredCount)
        }) OnPropertyChanged(name);
    }

    private void ApplyQuery()
    {
        var tags = new HashSet<string>(
            TagOptions.Where(t => t.IsSelected).Select(t => t.Name),
            StringComparer.Ordinal);

        var levelIndex = Array.IndexOf(LevelOptions, SelectedLevel);
        var sortIndex = Array.IndexOf(SortOptions, SelectedSort);
        var city = SelectedCity;
        var isProvinceLevel = city == HikeService.ProvinceLevelCity;

        var query = new HikeQuery
        {
            Province = SelectedProvince == "全部省份" ? null : SelectedProvince,
            CityName = city is "全部城市" or "" || isProvinceLevel ? null : city,
            ProvinceLevelOnly = isProvinceLevel,
            Level = levelIndex > 0 ? levelIndex : null,
            Tags = tags,
            Season = SelectedSeason,
            PopularityTier = SelectedPopularity,
            Terrain = SelectedTerrain,
            TrackSource = SelectedTrackSource,
            Keyword = Keyword,
            Sort = sortIndex >= 0 ? (SortMode)sortIndex : SortMode.Default
        };

        _current = _service.Query(query);
        _pickedName = null;
        _pageIndex = 1;
        var hoveredName = _hoveredCard?.Spot.Name;

        // 只渲染当前页；在线刷新重建列表时按名称把悬停/选中态接回新卡片。
        RebuildPage(hoveredName);

        MapSpots = _current.Where(s => s.HasCoordinate).ToList();
        OnPropertyChanged(nameof(MapSummaryText));

        // 在线检索/导入后实例可能被替换，按名称重新绑定，保证地图高亮与详情是同一个对象。
        if (_selectedSpot is not null)
        {
            var rebound = _service.Find(_selectedSpot.Name);
            if (rebound is not null && !ReferenceEquals(rebound, _selectedSpot))
            {
                SelectedSpot = rebound;
                RebuildRouteOptions();
            }
        }

        // 列表重建后恢复选中卡片的高亮，避免在线刷新完成时高亮莫名消失。
        _selectedCard = SelectedSpot is null
            ? null
            : Results.FirstOrDefault(c => c.Spot.Name == SelectedSpot.Name);
        _selectedCard?.SetSelected(true);

        ResultCount = _current.Count;
        HasNoResult = _current.Count == 0;
        StatusText = $"当前筛出 {_current.Count} 条 · 第 {PageIndex}/{PageCount} 页";
        SavePreference();
    }

    private void Lucky()
    {
        var spot = _service.PickRandom(_current);
        if (spot is null)
        {
            StatusText = "当前没有可挑的线路，先放宽筛选条件";
            return;
        }

        _pickedName = spot.Name;
        EnsurePageContains(spot.Name);
        foreach (var card in Results) card.Refresh();
        SelectSpot(spot);
        StatusText = $"随机挑中：{spot.Name}（{spot.LocationText} · {spot.DistanceText}）— 已在右侧展开详情与路线";
    }

    private void Reset()
    {
        _selectedProvince = ProvinceOptions[0];
        _selectedCity = "全部城市";
        _selectedLevel = LevelOptions[0];
        _selectedSort = SortOptions[0];
        _selectedSeason = SeasonOptions[0];
        _selectedPopularity = PopularityOptions[0];
        _selectedTerrain = TerrainOptions[0];
        _selectedTrackSource = TrackSourceOptions[0];
        _keyword = string.Empty;
        foreach (var tag in TagOptions) tag.IsSelected = false;

        RebuildCityOptions();
        OnPropertyChanged(nameof(SelectedProvince));
        OnPropertyChanged(nameof(SelectedCity));
        OnPropertyChanged(nameof(SelectedLevel));
        OnPropertyChanged(nameof(SelectedSort));
        OnPropertyChanged(nameof(SelectedSeason));
        OnPropertyChanged(nameof(SelectedPopularity));
        OnPropertyChanged(nameof(SelectedTerrain));
        OnPropertyChanged(nameof(SelectedTrackSource));
        OnPropertyChanged(nameof(Keyword));

        ApplyQuery();
        StatusText = $"筛选已重置，共 {_current.Count} 条 · 想回到上次状态可点「我的记录」里的恢复";
    }

    private async void Import()
    {
        try
        {
            var files = await _dialog.PickOpenFilesAsync();
            if (files.Count == 0) return;
            var items = _service.ImportFromFiles(files);
            RebuildTags();
            RebuildCityOptions();
            RefreshStats();
            ApplyQuery();
            if (SelectedSpot is not null)
            {
                var rebound = _service.Find(SelectedSpot.Name);
                if (rebound is not null) { SelectedSpot = rebound; RebuildRouteOptions(); }
            }
            StatusText = items.Count > 0
                ? $"已导入 {items.Count} 条线路，实测轨迹已成为该线路的第一条可选路线"
                : "文件里没有可识别的轨迹或路线数据";
        }
        catch (Exception ex)
        {
            StatusText = "导入失败：" + ex.Message;
        }
    }

    private async void Export(string? mode)
    {
        try
        {
            var all = mode == "all";
            var list = all
                ? _service.All.ToList()
                : _service.All.Where(s => _service.IsStarred(s.Name)).ToList();

            if (list.Count == 0)
            {
                StatusText = "候选清单是空的，先点卡片右下角的星标";
                return;
            }

            var path = await _dialog.PickSavePathAsync(all ? "hiking-all.csv" : "hiking-candidates.csv");
            if (string.IsNullOrWhiteSpace(path)) return;
            _service.ExportCsv(path, list);
            StatusText = $"已导出 {list.Count} 条到 {path}";
        }
        catch (Exception ex)
        {
            StatusText = "导出失败：" + ex.Message;
        }
    }

    private async void CopyList()
    {
        var text = _service.BuildShareText();
        if (string.IsNullOrEmpty(text))
        {
            StatusText = "候选清单还是空的，先点卡片右下角的星标";
            return;
        }

        try
        {
            await _clipboard.SetTextAsync(text);
            StatusText = "已复制候选清单到剪贴板";
        }
        catch (Exception ex)
        {
            StatusText = "复制失败：" + ex.Message;
        }
    }

    private void ClearStars()
    {
        _service.ClearStars();
        RefreshAfterStarChange();
        SavePreference();
        StatusText = "候选清单已清空";
    }

    private void RefreshAfterStarChange()
    {
        StarCount = _service.Stars.Count;
        OnPropertyChanged(nameof(HasNoStars));
        OnPropertyChanged(nameof(SelectedStarGlyph));
        foreach (var card in Results) card.Refresh();
        RebuildCandidates();
    }

    private void RebuildCandidates()
    {
        Candidates.Clear();
        foreach (var spot in _service.All.Where(s => _service.IsStarred(s.Name)))
            Candidates.Add(new CandidateViewModel(spot, RemoveStar));
        StarCount = _service.Stars.Count;
        OnPropertyChanged(nameof(HasNoStars));
    }

    private void RemoveStar(string name)
    {
        _service.RemoveStar(name);
        RefreshAfterStarChange();
        SavePreference();
    }

    private void RebuildRecentItems()
    {
        RecentItems.Clear();
        if (!_session.IsLoggedIn) return;
        foreach (var name in _session.Pref.RecentNames.Take(12))
        {
            var spot = _service.Find(name);
            if (spot is null) continue;
            var item = new RecentItemViewModel(
                name,
                $"{spot.LocationText} · {spot.LevelText} · {spot.ElevationText}",
                SelectRecentCommand);
            RecentItems.Add(item);
        }
        OnPropertyChanged(nameof(RecentCount));
        OnPropertyChanged(nameof(HasNoRecentItems));
    }
}
