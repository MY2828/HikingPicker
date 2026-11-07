using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using HikingPicker.BLL;
using HikingPicker.DAL;
using HikingPicker.Desktop.Controls;
using HikingPicker.Desktop.Services;
using HikingPicker.Desktop.ViewModels;
using HikingPicker.Desktop.Views;
using HikingPicker.Models;

namespace HikingPicker.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase)))
        {
            RunSelfTest();
            return;
        }

        if (args.Any(a => string.Equals(a, "--phototest", StringComparison.OrdinalIgnoreCase)))
        {
            RunPhotoTest(args);
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "crash.txt"),
                e.ExceptionObject?.ToString() ?? "unknown", Encoding.UTF8); }
            catch (Exception) { /* 诊断文件写不了就算了 */ }
        };

        App.AutoGuest = args.Any(a => string.Equals(a, "--guest", StringComparison.OrdinalIgnoreCase));
        App.DebugView = args.FirstOrDefault(a => a.StartsWith("--view=", StringComparison.OrdinalIgnoreCase))
            ?.Split('=', 2)[1];
        App.DebugPick = args.FirstOrDefault(a => a.StartsWith("--name=", StringComparison.OrdinalIgnoreCase))
            ?.Split('=', 2)[1];
        var rest = args.Where(a =>
            !string.Equals(a, "--guest", StringComparison.OrdinalIgnoreCase) &&
            !a.StartsWith("--view=", StringComparison.OrdinalIgnoreCase) &&
            !a.StartsWith("--name=", StringComparison.OrdinalIgnoreCase)).ToArray();

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(rest);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    /// <summary>自检用的内存用户库，避免碰到真实的 users.json。</summary>
    private sealed class MemoryUserStore : IUserStore
    {
        private UserDatabase _db = new();
        public UserDatabase Load() => _db;
        public void Save(UserDatabase database) => _db = database;
    }

    /// <summary>
    /// 图片源链路排查：--phototest [--name=景区名] [--offline] [--refresh]
    /// 会真实访问图片检索服务并把结果写入程序目录 phototest.txt（图片缓存在本机用户目录）。
    /// 主自检不联网，这里单独留一个手动入口，方便验证网络、防盗链与图源可用性。
    /// </summary>
    private static void RunPhotoTest(string[] args)
    {
        var log = new StringBuilder();
        try
        {
            var name = args.FirstOrDefault(a => a.StartsWith("--name=", StringComparison.OrdinalIgnoreCase))
                ?.Split('=', 2)[1] ?? "翠微峰";
            var repo = new JsonHikeRepository();
            var library = new PhotoLibrary
            {
                OnlineEnabled = !args.Any(a => string.Equals(a, "--offline", StringComparison.OrdinalIgnoreCase))
            };
            var batchArg = args.FirstOrDefault(a => a.StartsWith("--batch", StringComparison.OrdinalIgnoreCase));

            if (batchArg is not null)
            {
                var parts = batchArg.Split('=', 2);
                var count = parts.Length > 1 && int.TryParse(parts[1], out var n) ? Math.Clamp(n, 1, 60) : 14;
                var refresh = args.Any(a => string.Equals(a, "--refresh", StringComparison.OrdinalIgnoreCase));
                RunPhotoBatch(repo, library, count, refresh, log);
            }
            else
            {
                var spot = repo.GetAll().FirstOrDefault(s => s.Name.Contains(name))
                           ?? new HikeSpot { Name = name, City = string.Empty };
                var refresh = args.Any(a => string.Equals(a, "--refresh", StringComparison.OrdinalIgnoreCase));

                log.AppendLine($"景区: {spot.Name} / 城市: {spot.City} / 意境类别: {HikePhotoTheme.LabelOf(HikePhotoTheme.For(spot))}");
                log.AppendLine($"联网检索: {(library.OnlineEnabled ? "开启" : "关闭")} / 照片目录: {library.LocalPhotoDirectory}");
                var cover = library.GetInstantCover(spot);
                log.AppendLine($"即时封面: {cover.BadgeText} / {cover.ResolutionText} / {Path.GetFileName(cover.FilePath)}");

                var photos = library.GetPhotosAsync(spot, 5, refresh).GetAwaiter().GetResult();
                log.AppendLine($"状态: {library.LastOnlineStatus}");
                log.AppendLine($"图集共 {photos.Count} 张:");
                foreach (var photo in photos)
                    log.AppendLine($"  [{photo.BadgeText}] {photo.ResolutionText,-12} {photo.Title[..Math.Min(46, photo.Title.Length)]}");
                log.AppendLine($"文件检查: {photos.Count(p => File.Exists(p.FilePath))}/{photos.Count} 存在 / 末张为示意图={photos[^1].Kind == PhotoKind.Backdrop}");
            }
        }
        catch (Exception ex)
        {
            log.AppendLine("ERROR: " + ex);
        }

        try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "phototest.txt"), log.ToString(), Encoding.UTF8); }
        catch (Exception) { /* 排查工具写不了文件不影响主程序 */ }
    }

    /// <summary>批量诊断：抽查不同来源 / 省份的景区，看有多少能真正拿到真实照片。</summary>
    private static void RunPhotoBatch(JsonHikeRepository repo, PhotoLibrary library, int count, bool refresh, StringBuilder log)
    {
        var all = repo.GetAll();
        string[] anchors =
        {
            "翠微峰", "张家界", "武功山", "黄山", "莫干山", "金鞭溪", "五桂山", "大尖山",
            "云台山", "崀山", "太白山", "梵净山", "武夷山", "天山", "崂山", "四姑娘山"
        };
        var picked = new List<HikeSpot>();
        foreach (var key in anchors)
        {
            if (picked.Count >= count) break;
            var hit = all.FirstOrDefault(s => s.Name.Contains(key));
            if (hit is not null && !picked.Contains(hit)) picked.Add(hit);
        }
        // 再用等距抽样补齐，覆盖普通条目与县域条目
        var step = Math.Max(1, all.Count / Math.Max(1, count));
        for (var i = 0; i < all.Count && picked.Count < count; i += step)
            if (!picked.Any(p => p.Name == all[i].Name)) picked.Add(all[i]);

        log.AppendLine($"批量诊断: 抽样 {picked.Count} 个景区 / 全库 {all.Count} 条 / 联网={library.OnlineEnabled} / 清缓存重取={refresh}");
        var ok = 0;
        for (var i = 0; i < picked.Count; i++)
        {
            var s = picked[i];
            var sw = Stopwatch.StartNew();
            IReadOnlyList<PhotoItem> items;
            try { items = library.GetPhotosAsync(s, 3, refresh).GetAwaiter().GetResult(); }
            catch (Exception ex) { log.AppendLine($"{i + 1,2}. {s.Name} ERROR {ex.Message}"); continue; }
            sw.Stop();
            var real = items.Count(p => p.IsRealPhoto);
            if (real > 0) ok++;
            log.AppendLine($"{i + 1,2}. {s.Name,-24} [{s.City,-7}] 真实 {real} 张 / {sw.Elapsed.TotalSeconds:0.0}s / {library.LastOnlineStatus}");
        }
        log.AppendLine($"汇总: {ok}/{picked.Count} 个景区拿到真实照片，{picked.Count - ok} 个只能显示意境示意图");
    }

    /// <summary>
    /// 无界面自检：全程不联网，验证数据、筛选、路线、登录偏好、地图轨迹渲染与窗体创建。
    /// 结果写到程序目录 selftest.txt；结束后还原 stars.json / users.json，不改动真实用户数据。
    /// </summary>
    private static void RunSelfTest()
    {
        var starPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HikingPicker", "stars.json");
        var userPath = JsonUserStore.FilePath;
        string? originalStars = File.Exists(starPath) ? File.ReadAllText(starPath, Encoding.UTF8) : null;
        string? originalUsers = File.Exists(userPath) ? File.ReadAllText(userPath, Encoding.UTF8) : null;

        var log = new StringBuilder();
        try
        {
            IHikeRepository repository = new JsonHikeRepository();
            var spots = repository.GetAll();
            log.AppendLine($"DAL 载入记录: {spots.Count}");
            log.AppendLine($"覆盖省级标签: {spots.Where(s => !string.IsNullOrEmpty(s.Province)).Select(s => s.Province).Distinct().Count()}");
            log.AppendLine($"官方森林步道: {spots.Count(s => s.IsOfficialTrail)}");
            log.AppendLine($"全国风景路线: {spots.Count(s => s.IsScenicRoute)} 条 / 国家登山健身步道: {spots.Count(s => s.Source == "国家体育总局")} 条");
            log.AppendLine($"可定位点位: {spots.Count(s => s.HasCoordinate)} / 示意定位: {spots.Count(s => s.IsApproximateLocation)}");
            log.AppendLine($"可选登山路线: {spots.Sum(s => s.Routes.Count)} 条 / 无路线线路: {spots.Count(s => !s.HasRoutes)}");
            log.AppendLine($"路线形态库: {RouteCatalog.ShapeCount} 条 / 说明「{RouteCatalog.Notice}」");

            var firstRoute = spots[0].DefaultRoute;
            log.AppendLine($"路线样例: {spots[0].Name} -> {string.Join(" | ", spots[0].Routes.Select(r => r.Name))}");
            log.AppendLine($"路线轨迹: {firstRoute?.Waypoints.Count} 点 / 路标 {firstRoute?.NamedWaypoints.Count()} 个 / {firstRoute?.MetaText}");
            log.AppendLine($"路线性质: {firstRoute?.BadgeText} / 里程标 {string.Join(", ", firstRoute?.NamedWaypoints.Select(w => w.Label) ?? Array.Empty<string>())}");
            var scenicSample = spots.First(s => s.Name == "武功山沈子村金顶反穿");
            log.AppendLine($"风景路线地点标: {scenicSample.Name} -> {string.Join(" → ", scenicSample.DefaultRoute?.NamedWaypoints.Select(w => w.Name) ?? Array.Empty<string>())}");

            // 路线形态 / 海拔自洽性：往返与环线必须回到登山口海拔，穿越终点不能低于起点一大截，
            // 爬升量必须等于剖面里的正增量之和，三条路线形态不能雷同。
            var allRoutes = spots.SelectMany(s => s.Routes).Where(r => !r.IsMeasured).ToList();
            var badRoundTrip = allRoutes
                .Where(r => r.Kind is "往返" or "环线")
                .Count(r => Math.Abs(r.StartAlt - r.EndAlt) > 1 || Math.Abs(r.StartAlt - r.Waypoints[^1].Elevation) > 1);
            var badTraverse = allRoutes
                .Where(r => r.Kind == "穿越")
                .Count(r => r.EndAlt < r.StartAlt * 0.8 || r.EndAlt > r.StartAlt * 1.3);
            var ascentMismatch = allRoutes.Count(r =>
            {
                double gain = 0;
                for (var i = 1; i < r.Waypoints.Count; i++)
                {
                    var d = r.Waypoints[i].Elevation - r.Waypoints[i - 1].Elevation;
                    if (d > 0) gain += d;
                }
                return Math.Abs(gain - r.AscentM) > 2;
            });
            var sameShape = spots.Count(s =>
            {
                var sigs = s.Routes.Where(r => !r.IsMeasured)
                    .Select(r => string.Join(";", r.Waypoints.Take(12).Select(w => $"{w.Latitude:0.0000},{w.Longitude:0.0000}")));
                return sigs.Count() != sigs.Distinct().Count();
            });
            log.AppendLine($"路线海拔自洽: 往返/环线端点不一致 {badRoundTrip} / 穿越终点越界 {badTraverse} / 爬升与剖面不符 {ascentMismatch} / 同线路形态重复 {sameShape}");

            var roundSample = spots.First(s => s.Name == "五桂山主峰").Routes.First(r => r.Kind == "往返");
            var traverseSample = spots.First(s => s.Name == "武功山沈子村金顶反穿").Routes.First(r => r.Kind == "穿越");
            log.AppendLine($"海拔样例: 五桂山往返 {roundSample.StartAlt:0}→{roundSample.HighAlt:0}→{roundSample.EndAlt:0} m / 爬升 {roundSample.AscentM:0} m");
            log.AppendLine($"海拔样例: 武功山穿越 {traverseSample.StartAlt:0}→{traverseSample.HighAlt:0}→{traverseSample.EndAlt:0} m / 爬升 {traverseSample.AscentM:0} m");

            var service = new HikeService(repository, new JsonStarStore());
            log.AppendLine($"看点标签数: {service.AllTags.Count} / 省份筛选项: {service.ProvinceOptions.Count}");
            log.AppendLine($"中山 + 轻松: {service.Query(new HikeQuery { City = CityFilter.Zhongshan, Level = 2 }).Count}");
            log.AppendLine($"四川: {service.Query(new HikeQuery { Province = "四川" }).Count} / 广东: {service.Query(new HikeQuery { Province = "广东" }).Count}");

            // 本轮新增：县域 A 级景区 + 季节 / 参考热度 / 地形 / 轨迹来源四个组合筛选维度
            var countySpots = spots.Where(s => !string.IsNullOrWhiteSpace(s.Grade)).ToList();
            var ningdu = spots.FirstOrDefault(s => s.Name.Contains("翠微峰"));
            log.AppendLine($"县域 4A 景区: {countySpots.Count} 条 / 覆盖县市 {countySpots.Select(s => s.Province + s.City).Distinct().Count()} 个");
            log.AppendLine($"用户点名样例: 宁都翠微峰 = {(ningdu is null ? "缺失" : $"OK / 城市={ningdu.City} / 徽标={ningdu.SourceBadgeText} / 季节={ningdu.SeasonText} / 热度={ningdu.Popularity}")}");
            log.AppendLine($"组合筛选: 4A景区标签 {service.Query(new HikeQuery { Tags = new HashSet<string> { "4A景区" } }).Count} 条 / 春季 {service.Query(new HikeQuery { Season = "春" }).Count} 条 / 冬季 {service.Query(new HikeQuery { Season = "冬" }).Count} 条");
            log.AppendLine($"组合筛选: 热门 {service.Query(new HikeQuery { PopularityTier = HikeInsights.PopularityOptions[1] }).Count} 条 / 险道野路 {service.Query(new HikeQuery { Terrain = "险道野路" }).Count} 条 / 仅示意走向 {service.Query(new HikeQuery { TrackSource = "仅示意走向" }).Count} 条");
            log.AppendLine($"热度排序首位: {service.Query(new HikeQuery { Sort = SortMode.ByPopularity }).FirstOrDefault()?.Name}");
            log.AppendLine($"季节分布: {string.Join(" ", new[] { "春", "夏", "秋", "冬", "四季" }.Select(k => k + spots.Count(s => s.Seasons.Contains(k))))}");

            // 省份 → 城市联动
            var gdCities = service.CityOptionsFor("广东");
            var scCities = service.CityOptionsFor("四川");
            log.AppendLine($"联动校验: 广东含中山={gdCities.Contains("中山")} 含珠海={gdCities.Contains("珠海")} / 四川不含珠海={!scCities.Contains("珠海")}");
            log.AppendLine($"广东+珠海: {service.Query(new HikeQuery { Province = "广东", CityName = "珠海" }).Count}");
            log.AppendLine($"海岛标签: {service.Query(new HikeQuery { Tags = new HashSet<string> { "海岛" } }).Count}");

            // 登录、密码与偏好往返（内存库，不写真实文件）
            var store = new MemoryUserStore();
            var session = new UserSession(store);
            var regError = session.Register("selftest", "自检用户", "p@ss1234");
            log.AppendLine($"注册账户: {regError ?? "OK"} / 当前用户 {session.DisplayName} / 登录态 {session.IsLoggedIn}");
            session.Pref.Province = "四川";
            session.Pref.RouteChoices["大尖山"] = "ridge";
            session.Pref.RecentNames.Add("黄杨山");
            session.Save();

            var reopened = new UserSession(store);
            log.AppendLine($"偏好持久化: 上次用户 {reopened.LastUserName} / 省份 {reopened.Users[0].Preference.Province} / 记住路线 {reopened.Users[0].Preference.RouteChoices.Count}");
            log.AppendLine($"密码校验: 错密码「{reopened.Login("selftest", "wrong")}」/ 正确「{reopened.Login("selftest", "p@ss1234") ?? "OK"}」");
            var scoped = new HikeService(repository, new UserScopedStarStore(reopened));
            scoped.ToggleStar("大尖山");
            log.AppendLine($"按用户收藏: 业务层 {scoped.Stars.Count} 条 / 账户内 {reopened.Pref.Stars.Count} 条 / 摘要「{reopened.Pref.FilterSummary}」");

            // CSV 往返 / GPX 解析
            var temp = Path.Combine(Path.GetTempPath(), "hikingpicker-selftest");
            Directory.CreateDirectory(temp);
            var csvPath = Path.Combine(temp, "routes.csv");
            HikeImportExport.ToCsv(csvPath, spots.Take(3));
            log.AppendLine($"CSV 往返: {HikeImportExport.FromCsv(csvPath).Count} 条");

            var gpxPath = Path.Combine(temp, "track.gpx");
            File.WriteAllText(gpxPath,
                "<gpx version=\"1.1\"><trk><name>自检轨迹</name><trkseg>" +
                "<trkpt lat=\"22.500\" lon=\"113.400\"><ele>100</ele></trkpt>" +
                "<trkpt lat=\"22.510\" lon=\"113.410\"><ele>180</ele></trkpt>" +
                "<trkpt lat=\"22.520\" lon=\"113.415\"><ele>240</ele></trkpt>" +
                "</trkseg></trk></gpx>", Encoding.UTF8);
            var fromGpx = HikeImportExport.FromGpx(gpxPath);
            log.AppendLine($"GPX 解析: {fromGpx.Count} 条 / {fromGpx[0].TrackPoints.Count} 点");
            var importedSpot = fromGpx[0];
            importedSpot.Latitude = 22.5;
            importedSpot.Longitude = 113.4;
            RouteCatalog.Attach(importedSpot);
            log.AppendLine($"导入线路实测路线: {importedSpot.DefaultRoute?.Name} / {importedSpot.DefaultRoute?.BadgeText} / {importedSpot.Routes.Count} 条");

            // 合规地图出口（不实际打开浏览器）
            var url = MapLinkService.BuildSearchUrl(spots.First(s => s.Province == "广东"));
            log.AppendLine($"地图出口: {(url.Contains("apis.map.qq.com") ? "腾讯地图 OK" : "FAIL")} / 无内置 key: {!url.Contains("key=")}");

            BuildAvaloniaApp().SetupWithoutStarting();

            // 两步路式轨迹地图：点位 + 完整折线 + 路标 + 海拔剖面，走一遍真实绘制路径
            var dashan = spots.First(s => s.Name == "大尖山");
            try
            {
                var routeMap = new MapViewControl
                {
                    Width = 700, Height = 470,
                    Spots = spots.Where(s => s.Province == "广东").ToList(),
                    SelectedSpot = dashan,
                    Route = dashan.DefaultRoute
                };
                routeMap.Measure(new Size(700, 470));
                routeMap.Arrange(new Rect(0, 0, 700, 470));
                routeMap.FitRoute();
                using var bitmap = new RenderTargetBitmap(new PixelSize(700, 470), new Vector(96, 96));
                using (var ctx = bitmap.CreateDrawingContext()) routeMap.Render(ctx);
                log.AppendLine($"轨迹地图离屏渲染: OK / 轨迹点 {routeMap.RenderedRoutePointCount} / 三角地点标 {routeMap.RenderedWaypointCount} / 常显地名标签 {routeMap.RenderedLabelCount} / 剖面点 {routeMap.RenderedProfilePointCount}");
                log.AppendLine($"轨迹视野: {routeMap.ViewInfoText}");

                // 把离屏渲染落盘（selftest-map.png），供外部脚本核对三角钉实色与标签效果
                var mapPng = Path.Combine(AppContext.BaseDirectory, "selftest-map.png");
                using (var fs = File.Create(mapPng)) bitmap.Save(fs);
                log.AppendLine($"离屏渲染图已保存: {Path.GetFileName(mapPng)}");

                // 三种形态各渲染一张，便于核对「往返是叶形、环线闭合、穿越单向」的视觉效果
                var triSpot = spots.First(s => s.Name == "五桂山主峰");
                foreach (var kindName in new[] { "往返", "环线", "穿越" })
                {
                    var route = triSpot.Routes.FirstOrDefault(r => r.Kind == kindName);
                    if (route is null) continue;
                    var view = new MapViewControl
                    {
                        Width = 700, Height = 470,
                        Spots = routeMap.Spots,
                        SelectedSpot = triSpot,
                        Route = route
                    };
                    view.Measure(new Size(700, 470));
                    view.Arrange(new Rect(0, 0, 700, 470));
                    view.FitRoute();
                    using var bmp = new RenderTargetBitmap(new PixelSize(700, 470), new Vector(96, 96));
                    using (var ctx = bmp.CreateDrawingContext()) view.Render(ctx);
                    var file = Path.Combine(AppContext.BaseDirectory, $"selftest-{kindName}.png");
                    using var stream = File.Create(file);
                    bmp.Save(stream);
                }
                log.AppendLine($"三形态渲染图: {string.Join(" / ", triSpot.Routes.Select(r => r.Kind))}");
            }
            catch (Exception ex)
            {
                log.AppendLine("轨迹地图离屏渲染: FAIL - " + ex.GetType().Name + ": " + ex.Message);
            }

            // 应用图标
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            var iconOk = false;
            var iconFrames = 0;
            if (File.Exists(iconPath))
            {
                var bytes = File.ReadAllBytes(iconPath);
                iconOk = bytes.Length > 6 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 1 && bytes[3] == 0;
                iconFrames = BitConverter.ToUInt16(bytes, 4);
            }
            log.AppendLine($"应用图标: 存在={File.Exists(iconPath)} 格式OK={iconOk} 尺寸帧数={iconFrames}");

            App.DisablePhotoOnline = true;      // 自检不发起任何图片请求
            var window = new MainWindow();
            var vm = (MainWindowViewModel)window.DataContext!;
            log.AppendLine($"窗体创建: OK / 标题栏=自绘 / 登录覆盖层可见={vm.IsLoginVisible}");
            log.AppendLine($"VM 本页卡片数: {vm.Results.Count} / 收录 {vm.TotalCount} / 可选路线 {vm.RouteTotalCount} / 分页数 {vm.PageCount}");

            vm.SelectedProvince = "四川";
            log.AppendLine($"切到四川: {vm.Results.Count} 条 / 城市选项 {string.Join("/", vm.CityOptions)}");
            vm.ResetCommand.Execute(null);

            var target = vm.Results[0].Spot;
            vm.SelectSpot(target);
            log.AppendLine($"单击选中: {vm.SelectedSpot?.Name} / 路线选项 {vm.RouteOptions.Count} / 当前路线 {vm.SelectedRoute?.Name}");
            log.AppendLine($"路线详情: 路标「{vm.RouteWaypointText}」");
            if (vm.RouteOptions.Count > 1)
            {
                vm.SelectRoute(vm.RouteOptions[1].Route);
                log.AppendLine($"切换路线: {vm.SelectedRoute?.Name} / 按钮高亮 {vm.RouteOptions[1].IsSelected}");
            }
            vm.ViewRouteOnMapCommand.Execute(null);
            log.AppendLine($"在地图查看路线: 主标签={vm.MainTabIndex} / 摘要「{vm.MapSummaryText}」");

            var card = vm.Results[1];
            var colorBefore = ((SolidColorBrush)card.CardBackground).Color.ToString();
            card.SetHovered(true);
            var colorAfter = ((SolidColorBrush)card.CardBackground).Color.ToString();
            card.SetHovered(false);
            card.SetSelected(true);
            var colorSelected = ((SolidColorBrush)card.CardBackground).Color.ToString();
            log.AppendLine($"悬停/选中高亮: {colorBefore} -> {colorAfter} -> {colorSelected} / 变化={colorBefore != colorAfter && colorAfter != colorSelected}");

            // 登录覆盖层：走游客登录，验证偏好与最近查看被记录（users.json 会在 finally 还原）
            vm.Login.GuestCommand.Execute(null);
            log.AppendLine($"游客登录: 覆盖层可见={vm.IsLoginVisible} / 用户={vm.UserDisplayName} / 游客={vm.IsGuestMode}");
            vm.SelectSpot(vm.Results[2].Spot);
            vm.SelectRoute(vm.RouteOptions[0].Route);
            vm.SavePreference();
            log.AppendLine($"用户记录: 最近查看 {vm.RecentCount} 条 / 记住路线 {vm.SavedRouteChoiceCount} 条 / 筛选摘要「{vm.PreferenceSummaryText}」");
            log.AppendLine($"卡片图片入口: 图集命令可用={vm.OpenPhotosCommand.CanExecute(null)} / 封面已加载={vm.HasCover} / 状态「{vm.PhotoStatusText}」");

            var largeMap = new TrackWindow(target, target.DefaultRoute, vm.MapSpots, new FileDialogService(window));
            log.AppendLine($"独立轨迹地图窗口: {largeMap.Title} / 窗口图标={(window.Icon is null ? "未加载" : "已加载")}");
            _ = new HikeCardControl();
            _ = new LoginOverlay();
            log.AppendLine("卡片 / 登录用户控件: 构造 OK");

            vm.LuckyCommand.Execute(null);
            vm.ToggleStar("大尖山");
            log.AppendLine($"候选数: {vm.StarCount} / 候选面板 {vm.Candidates.Count}");
            vm.ClearStarsCommand.Execute(null);
            vm.ResetCommand.Execute(null);
            log.AppendLine($"分页起始: {vm.PageText}");
            vm.NextPageCommand.Execute(null);
            log.AppendLine($"分页翻页: {vm.PageText} / 本页卡片 {vm.Results.Count} 条 / 上一页可用={vm.CanPrevPage}");
            vm.PrevPageCommand.Execute(null);
            log.AppendLine($"分页返回: {vm.PageText}");

            // 实测 GPS 接入通道：把一个临时 GPX 放进用户 gpx\ 目录，验证自动挂载与「含实测 GPS」筛选。
            // 只用唯一文件名的探针文件，finally 里精确删除，不碰用户自己的 GPX。
            var gpxFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HikingPicker", "gpx");
            var probeGpx = Path.Combine(gpxFolder, "__selftest_gpx_probe__.gpx");
            try
            {
                Directory.CreateDirectory(gpxFolder);
                File.WriteAllText(probeGpx,
                    "<gpx version=\"1.1\" creator=\"selftest\"><trk><name>五桂山主峰</name><trkseg>" +
                    "<trkpt lat=\"22.5400\" lon=\"113.4400\"><ele>230</ele></trkpt>" +
                    "<trkpt lat=\"22.5430\" lon=\"113.4430\"><ele>330</ele></trkpt>" +
                    "<trkpt lat=\"22.5460\" lon=\"113.4460\"><ele>530</ele></trkpt>" +
                    "</trkseg></trk></gpx>", Encoding.UTF8);
                var probeRepo = new JsonHikeRepository();
                var probeSpot = probeRepo.GetAll().First(s => s.Name == "五桂山主峰");
                var probeService = new HikeService(probeRepo, new JsonStarStore());
                log.AppendLine($"GPX 自动挂载: 条数={probeRepo.BundledGpxTrackCount} / 明细「{probeRepo.BundledGpxReport}」 / 实测路线 {probeSpot.Routes.Count(r => r.IsMeasured)} 条 / 首条={probeSpot.DefaultRoute?.BadgeText}");
                log.AppendLine($"含实测 GPS 筛选: {probeService.Query(new HikeQuery { TrackSource = "含实测 GPS" }).Count} 条 / 示意轨迹筛选: {probeService.Query(new HikeQuery { TrackSource = "仅示意走向" }).Count} 条");
            }
            finally
            {
                try { if (File.Exists(probeGpx)) File.Delete(probeGpx); }
                catch (Exception) { /* 探针清理失败不掩盖自检结论 */ }
            }

            // 景区图片库：只验离线链路，临时目录 + 一次性探针照片，finally 精确清理
            var photoRoot = Path.Combine(Path.GetTempPath(), "hp-selftest-photos-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                var backdropDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Backdrops");
                var keys = HikePhotoTheme.Keys;
                var hdCount = keys.Count(k =>
                {
                    var f = Path.Combine(backdropDir, $"backdrop-{k}.jpg");
                    return File.Exists(f) && ImageProbe.ReadSize(f).Width >= 1600;
                });
                log.AppendLine($"内置意境图: {hdCount}/{keys.Length} 张 ≥1600px / 当前景区归类 {HikePhotoTheme.LabelOf(HikePhotoTheme.For(target))}");

                var photoLib = new PhotoLibrary(photoRoot) { OnlineEnabled = false };
                var photoSpot = new JsonHikeRepository().GetAll().First(s => s.Name.Contains("翠微峰"));
                var instant = photoLib.GetInstantCover(photoSpot);
                var emptyGallery = photoLib.GetPhotosAsync(photoSpot, 3).GetAwaiter().GetResult();
                log.AppendLine($"图片库离线兜底: 封面={instant.BadgeText} / 图集 {emptyGallery.Count} 张 / 末张为示意图={emptyGallery[^1].Kind == PhotoKind.Backdrop} / 状态「{photoLib.LastOnlineStatus}」");

                var probePhoto = Path.Combine(photoLib.LocalPhotoDirectory, photoSpot.Name + "-1.jpg");
                File.Copy(Path.Combine(backdropDir, "backdrop-danxia.jpg"), probePhoto, true);
                var localGallery = photoLib.GetPhotosAsync(photoSpot, 3).GetAwaiter().GetResult();
                var localCover = photoLib.GetInstantCover(photoSpot);
                log.AppendLine($"图片库本地优先: 本地 {localGallery.Count(p => p.Kind == PhotoKind.Local)} 张 / 封面={localCover.BadgeText} / 封面尺寸 {localCover.ResolutionText}");

                // 图集窗口命令级验证：切换、缩放、来源标注都在无界面下跑通
                var galleryVm = new PhotoGalleryViewModel(photoSpot, photoLib, new FileDialogService(window));
                galleryVm.ReloadAsync(false).GetAwaiter().GetResult();
                var firstTitle = galleryVm.CurrentTitle;
                galleryVm.NextCommand.Execute(null);
                galleryVm.ToggleZoomCommand.Execute(null);
                log.AppendLine($"图集交互: {galleryVm.CountText} / 切换后换图={galleryVm.CurrentTitle != firstTitle} / 缩放={galleryVm.ZoomButtonText} / Stretch={galleryVm.ImageStretch} / 缩略图 {galleryVm.Thumbs.Count} 格");
            }
            finally
            {
                try { if (Directory.Exists(photoRoot)) Directory.Delete(photoRoot, true); }
                catch (Exception) { /* 临时目录清理失败不影响自检结论 */ }
            }

            log.AppendLine("自检完成: OK");
        }
        catch (Exception ex)
        {
            log.AppendLine("ERROR: " + ex);
        }
        finally
        {
            try
            {
                Restore(starPath, originalStars);
                Restore(userPath, originalUsers);
            }
            catch (Exception) { /* 还原失败不掩盖自检结论 */ }
            log.AppendLine("用户数据已还原（自检不改动真实收藏与账户）");
        }

        var path = Path.Combine(AppContext.BaseDirectory, "selftest.txt");
        File.WriteAllText(path, log.ToString(), Encoding.UTF8);
        Console.WriteLine(log.ToString());
    }

    private static void Restore(string path, string? original)
    {
        if (original is null)
        {
            if (File.Exists(path)) File.Delete(path);
        }
        else File.WriteAllText(path, original, Encoding.UTF8);
    }
}
