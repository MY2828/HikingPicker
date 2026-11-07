using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using HikingPicker.BLL;
using HikingPicker.DAL;
using HikingPicker.Desktop.Services;
using HikingPicker.Models;

namespace HikingPicker.Desktop.ViewModels;

/// <summary>缩略图条里的一个格子。</summary>
public sealed class PhotoThumbViewModel : ViewModelBase
{
    private bool _isCurrent;

    public PhotoThumbViewModel(PhotoItem item, int index, Action<int> select)
    {
        Index = index;
        Thumb = PhotoImageLoader.Load(item.FilePath, 200);
        Badge = item.BadgeText;
        SelectCommand = new RelayCommand(_ => select(index));
    }

    public int Index { get; }
    public Bitmap? Thumb { get; }
    public string Badge { get; }
    public ICommand SelectCommand { get; }

    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetField(ref _isCurrent, value);
    }
}

/// <summary>
/// 景区图集窗口。单击线路卡片后可从详情面板打开；图片一律从本地文件解码，
/// 联网检索由 IPhotoLibrary 在后台完成，界面如实区分「网络图片 / 本地照片 / 意境示意图」。
/// </summary>
public sealed class PhotoGalleryViewModel : ViewModelBase
{
    private readonly HikeSpot _spot;
    private readonly IPhotoLibrary _library;
    private readonly IFileDialogService _dialog;

    private List<PhotoItem> _photos = new();
    private int _index;
    private bool _isFit = true;
    private bool _isLoading;
    private Bitmap? _currentImage;
    private string _currentTitle = string.Empty;
    private string _currentDetail = string.Empty;
    private string _statusText = "正在准备图片…";

    public event Action? CloseRequested;

    public PhotoGalleryViewModel(HikeSpot spot, IPhotoLibrary library, IFileDialogService dialog)
    {
        _spot = spot;
        _library = library;
        _dialog = dialog;

        PrevCommand = new RelayCommand(_ => Select(_index - 1));
        NextCommand = new RelayCommand(_ => Select(_index + 1));
        ToggleZoomCommand = new RelayCommand(_ => ToggleZoom());
        ReloadCommand = new RelayCommand(async _ => await ReloadAsync(true));
        SaveCommand = new RelayCommand(async _ => await SaveAsync());
        OpenFolderCommand = new RelayCommand(_ => OpenFolder());
        OpenSourceCommand = new RelayCommand(_ => OpenSource());
        CloseCommand = new RelayCommand(_ => CloseRequested?.Invoke());
    }

    public ObservableCollection<PhotoThumbViewModel> Thumbs { get; } = new();

    public ICommand PrevCommand { get; }
    public ICommand NextCommand { get; }
    public ICommand ToggleZoomCommand { get; }
    public ICommand ReloadCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand OpenSourceCommand { get; }
    public ICommand CloseCommand { get; }

    public string TitleText => "景区图集 · " + _spot.Name;
    // 不要把内置插画的地貌类别写进景区描述，那会让人误以为在描述真实景观。
    public string SubtitleText =>
        $"{_spot.LocationText}　·　{_spot.LevelText}　·　{_spot.SourceBadgeText}";

    public bool OnlineEnabled
    {
        get => _library.OnlineEnabled;
        set
        {
            _library.OnlineEnabled = value;
            OnPropertyChanged();
            StatusText = value
                ? "联网检索已开启，点「重新检索」获取景区图片"
                : "联网检索已关闭：只用本机照片与意境示意图";
        }
    }

    public bool IsLoading { get => _isLoading; private set => SetField(ref _isLoading, value); }
    public bool HasPhotos => _photos.Count > 0;
    public string CountText => _photos.Count == 0 ? "0 / 0" : $"{_index + 1} / {_photos.Count}";
    public string ZoomButtonText => _isFit ? "原始尺寸 1:1" : "适应窗口";
    public Stretch ImageStretch => _isFit ? Stretch.Uniform : Stretch.None;

    public Bitmap? CurrentImage { get => _currentImage; private set => SetField(ref _currentImage, value); }
    public string CurrentTitle { get => _currentTitle; private set => SetField(ref _currentTitle, value); }
    public string CurrentDetail { get => _currentDetail; private set => SetField(ref _currentDetail, value); }
    public string StatusText { get => _statusText; private set => SetField(ref _statusText, value); }

    public string DisclaimerText =>
        "网络图片版权归原作者，仅缓存在本机供个人浏览；「意境示意图」为程序绘制，不是景区实景。";

    /// <summary>窗口打开时调用。forceRefresh=false 走本机缓存，秒开。</summary>
    public async Task ReloadAsync(bool forceRefresh)
    {
        IsLoading = true;
        StatusText = forceRefresh ? "正在重新检索景区图片…" : "正在载入景区图片…";
        try
        {
            var items = await _library.GetPhotosAsync(_spot, 6, forceRefresh);
            if (forceRefresh)
                foreach (var item in items) PhotoImageLoader.Invalidate(item.FilePath);

            _photos = items.ToList();
            Thumbs.Clear();
            for (var i = 0; i < _photos.Count; i++)
                Thumbs.Add(new PhotoThumbViewModel(_photos[i], i, Select));

            OnPropertyChanged(nameof(HasPhotos));
            Select(0);
            StatusText = _library.LastOnlineStatus;
        }
        catch (Exception ex)
        {
            StatusText = "图片载入失败：" + ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void Select(int index)
    {
        if (_photos.Count == 0) return;
        _index = (index + _photos.Count) % _photos.Count;
        var item = _photos[_index];
        CurrentImage = PhotoImageLoader.Load(item.FilePath);
        CurrentTitle = item.Title;
        CurrentDetail = item.DetailText;
        foreach (var thumb in Thumbs) thumb.IsCurrent = thumb.Index == _index;
        OnPropertyChanged(nameof(CountText));
    }

    private void ToggleZoom()
    {
        _isFit = !_isFit;
        OnPropertyChanged(nameof(ImageStretch));
        OnPropertyChanged(nameof(ZoomButtonText));
        StatusText = _isFit ? "适应窗口显示" : "原始像素显示，可拖动滚动条查看细节";
    }

    private async Task SaveAsync()
    {
        if (_photos.Count == 0) return;
        var item = _photos[_index];
        var ext = Path.GetExtension(item.FilePath);
        if (string.IsNullOrWhiteSpace(ext)) ext = ".jpg";
        var safe = string.Concat(_spot.Name.Select(ch =>
            Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        var target = await _dialog.PickSavePathAsync($"{safe}-{_index + 1}{ext}");
        if (string.IsNullOrWhiteSpace(target)) return;
        try
        {
            File.Copy(item.FilePath, target, true);
            StatusText = "已保存到：" + target;
        }
        catch (Exception ex)
        {
            StatusText = "保存失败：" + ex.Message;
        }
    }

    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(_library.LocalPhotoDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", _library.LocalPhotoDirectory)
            { UseShellExecute = true });
            StatusText = "把照片命名为「景区全名.jpg」放进这个文件夹，重新检索即可优先显示（支持 -2、-3 多张）";
        }
        catch (Exception ex)
        {
            StatusText = "打开目录失败：" + ex.Message;
        }
    }

    private void OpenSource()
    {
        if (_photos.Count == 0) return;
        var item = _photos[_index];
        var url = item.PageUrl ?? item.SourceUrl;
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
        {
            StatusText = item.Kind == PhotoKind.Backdrop
                ? "这是程序绘制的意境示意图，没有外部来源页"
                : "这张图片没有记录来源页";
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            StatusText = "已在浏览器打开图片来源页";
        }
        catch (Exception ex)
        {
            StatusText = "打开来源页失败：" + ex.Message;
        }
    }
}
