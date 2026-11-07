using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HikingPicker.Models;

namespace HikingPicker.DAL;

/// <summary>
/// 景区图片库实现。
///
/// 合规说明：
/// 1. 联网检索只把「景区名 + 城市名」作为搜索词发给公开图片搜索（360 图片为主、必应为辅），不上传任何用户数据；
/// 2. 取回的图片只缓存在本机用户目录，不随软件打包分发，界面保留原图与来源页地址；
/// 3. 图片版权归原作者所有，仅供个人在本软件内浏览参考；
/// 4. 断网、超时、防盗链失败时一律静默回退到内置意境示意图，并如实标注「非实景」；
/// 5. OnlineEnabled 可在图集窗口里关掉，关掉后本机不再发起任何图片请求。
/// </summary>
public sealed partial class PhotoLibrary : IPhotoLibrary
{
    private const int MinWidth = 600;
    private const int MinHeight = 380;
    private const long MaxBytes = 15L * 1024 * 1024;
    // 相关性口径 / 主图源变更时递增，旧缓存自动失效，避免早期混入的跑题图一直显示。
    private const int CacheVersion = 2;
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromDays(14);

    private static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif" };
    // 检索要带 Referer，下载原图反而要去掉：不少图床对带 bing Referer 的请求直接 403。
    private static readonly HttpClient Http = CreateClient(withReferer: true);
    private static readonly HttpClient ImageHttp = CreateClient(withReferer: false);
    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly string _bundledDir;
    private readonly string _backdropDir;
    private readonly string _cacheRoot;

    public bool OnlineEnabled { get; set; } = true;
    public string LastOnlineStatus { get; private set; } = "尚未检索";
    public string LocalPhotoDirectory { get; }

    public PhotoLibrary()
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HikingPicker");
        LocalPhotoDirectory = Path.Combine(root, "photos");
        _cacheRoot = Path.Combine(root, "photo-cache");
        _bundledDir = Path.Combine(AppContext.BaseDirectory, "Data", "photos");
        _backdropDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Backdrops");

        try { Directory.CreateDirectory(LocalPhotoDirectory); } catch { /* 只读环境不影响主功能 */ }
        try { Directory.CreateDirectory(_bundledDir); } catch { }
        try { Directory.CreateDirectory(_cacheRoot); } catch { }
    }

    /// <summary>自检 / 测试用：允许把缓存与本地目录指到临时目录，避免污染真实用户数据。</summary>
    public PhotoLibrary(string root) : this()
    {
        LocalPhotoDirectory = Path.Combine(root, "photos");
        _cacheRoot = Path.Combine(root, "photo-cache");
        _bundledDir = Path.Combine(root, "bundled");
        Directory.CreateDirectory(LocalPhotoDirectory);
        Directory.CreateDirectory(_cacheRoot);
        Directory.CreateDirectory(_bundledDir);
    }

    // ---------------------------------------------------------------- 入口

    public PhotoItem GetInstantCover(HikeSpot spot) =>
        FindLocalPhotos(spot).FirstOrDefault() ?? BackdropFor(spot);

    public async Task<IReadOnlyList<PhotoItem>> GetPhotosAsync(
        HikeSpot spot, int maxOnline = 5, bool forceRefresh = false, CancellationToken ct = default)
    {
        var result = new List<PhotoItem>(FindLocalPhotos(spot));
        if (maxOnline > 0 && OnlineEnabled)
        {
            try
            {
                result.AddRange(await GetOnlinePhotosAsync(spot, maxOnline, forceRefresh, ct));
            }
            catch (OperationCanceledException) { /* 切换卡片时取消，不算错误 */ }
            catch (Exception ex)
            {
                LastOnlineStatus = "图片检索失败：" + ex.Message;
            }
        }
        else if (!OnlineEnabled)
        {
            LastOnlineStatus = "联网检索已关闭";
        }

        result.Add(BackdropFor(spot));
        return result;
    }

    // ---------------------------------------------------------------- 本地照片

    private IEnumerable<PhotoItem> FindLocalPhotos(HikeSpot spot)
    {
        var wanted = SafeFileName(spot.Name);
        if (string.IsNullOrWhiteSpace(wanted)) return Array.Empty<PhotoItem>();

        var list = new List<PhotoItem>();
        foreach (var dir in new[] { LocalPhotoDirectory, _bundledDir }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(dir)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir); }
            catch { continue; }

            foreach (var file in files)
            {
                if (!ImageExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) continue;
                var stem = Path.GetFileNameWithoutExtension(file);

                // 支持「翠微峰景区.jpg」「翠微峰景区-2.jpg」「翠微峰景区 3.jpg」「翠微峰景区_全景.png」
                if (!MatchesName(stem, wanted)) continue;
                var (w, h) = ImageProbe.ReadSize(file);
                list.Add(new PhotoItem
                {
                    FilePath = file,
                    Title = stem,
                    Kind = PhotoKind.Local,
                    SourceText = string.Equals(dir, LocalPhotoDirectory, StringComparison.OrdinalIgnoreCase)
                        ? "本机照片目录" : "随程序附带的图片",
                    Width = w, Height = h
                });
            }
        }
        return list.OrderBy(p => p.Title, StringComparer.CurrentCulture);
    }

    private static bool MatchesName(string stem, string wanted)
    {
        if (stem.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return true;
        if (!stem.StartsWith(wanted, StringComparison.OrdinalIgnoreCase)) return false;
        var tail = stem[wanted.Length..].TrimStart('-', '_', ' ', '（', '(', '·');
        // 只要尾部是「序号」或「说明文字」都算这个景区的照片，避免多图被漏掉
        return tail.Length == 0 || char.IsLetterOrDigit(tail[0]) || tail[0] >= '一';
    }

    // ---------------------------------------------------------------- 联网检索

    private async Task<IReadOnlyList<PhotoItem>> GetOnlinePhotosAsync(
        HikeSpot spot, int maxOnline, bool forceRefresh, CancellationToken ct)
    {
        var dir = Path.Combine(_cacheRoot, CacheKey(spot.Name));
        var metaPath = Path.Combine(dir, "meta.json");

        if (!forceRefresh && TryReadCache(metaPath, out var cached) && cached.Items.Count > 0)
        {
            var fromCache = cached.Items
                .Where(e => File.Exists(Path.Combine(dir, e.File)))
                .Take(maxOnline)
                .Select(ToPhotoItem(dir))
                .ToList();
            if (fromCache.Count > 0)
            {
                LastOnlineStatus = $"本机缓存 {fromCache.Count} 张（{cached.Updated:yyyy-MM-dd} 检索）";
                return fromCache;
            }
        }

        await _gate.WaitAsync(ct);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(28));

            var candidates = await SearchAsync(spot, timeout.Token);
            if (candidates.Count == 0)
            {
                LastOnlineStatus = "暂时没取到该景区图片（图源繁忙或暂无公开高清图），稍后点「重新检索」重试";
                return Array.Empty<PhotoItem>();
            }

            // 重新检索时先清掉这个景区自己的缓存，避免旧的低质量结果混进新图集。
            if (forceRefresh && Directory.Exists(dir))
                foreach (var old in Directory.EnumerateFiles(dir))
                    try { File.Delete(old); } catch { /* 占用中的文件留给下次 */ }
            Directory.CreateDirectory(dir);
            var saved = new List<PhotoCacheEntry>();
            var index = 0;
            foreach (var candidate in candidates)
            {
                if (saved.Count >= maxOnline) break;
                if (timeout.IsCancellationRequested) break;
                var entry = await TryDownloadAsync(candidate, dir, index, timeout.Token);
                if (entry is not null) { saved.Add(entry); index++; }
            }

            if (saved.Count == 0)
            {
                LastOnlineStatus = "图片源暂时不可用，稍后点「重新检索」重试";
                return Array.Empty<PhotoItem>();
            }

            // 按像素面积排序，保证封面是最大的那张
            saved = saved.OrderByDescending(e => (long)e.Width * e.Height).ToList();
            var meta = new PhotoCacheMeta
            {
                Query = string.Join(" | ", BuildQueries(spot)),
                Updated = DateTimeOffset.Now,
                Version = CacheVersion,
                Items = saved
            };
            try
            {
                File.WriteAllText(metaPath, JsonSerializer.Serialize(meta, JsonOptions));
            }
            catch { /* 索引写不了不影响本次显示 */ }

            LastOnlineStatus = $"已获取 {saved.Count} 张景区图片（缓存于本机）";
            return saved.Take(maxOnline).Select(ToPhotoItem(dir)).ToList();
        }
        catch (OperationCanceledException)
        {
            LastOnlineStatus = "图片检索已取消或超时";
            return Array.Empty<PhotoItem>();
        }
        catch (Exception ex)
        {
            LastOnlineStatus = "图片检索失败：" + ex.Message;
            return Array.Empty<PhotoItem>();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>主查询词：城市 + 去掉线路后缀的核心地名 + 风景。</summary>
    private static string BuildQuery(HikeSpot spot) => BuildQueries(spot)[0];

    /// <summary>
    /// 线路名里常带「环湖步道 / 经典环线 / 国家森林步道」等后缀，直接拿去搜会得到很少甚至
    /// 不相关的结果。这里生成由精确到宽松的几组查询，实际检索时逐个尝试直到凑够候选。
    /// </summary>
    private static string[] BuildQueries(HikeSpot spot)
    {
        var core = CoreName(spot);
        var city = (spot.City ?? string.Empty).Trim();
        var province = (spot.Province ?? string.Empty).Trim();
        var list = new List<string>();
        void Add(string q)
        {
            q = Regex.Replace(q, @"\s+", " ").Trim();
            if (q.Length > 1 && !list.Contains(q)) list.Add(q);
        }
        Add($"{city} {core} 风景");
        // 完整线路名对部分景区（如「宁都翠微峰景区」）命中率明显更高，短地名反而会被
        // 图源泛化成「江西省风景」之类的无关图，所以两种都要试。
        Add($"{spot.Name} 景区 风景");
        Add($"{core} 风景");
        // 长线路名（如「崀山八角寨丹霞线」）整体搜不到时，退化到第一个地貌字为止的短地名。
        var shortName = ShortName(core);
        if (shortName.Length >= 2 && shortName != core) Add($"{shortName} 风景");
        if (province.Length >= 2) Add($"{province} {core} 景区");
        Add($"{core} 景区");
        return list.Take(5).ToArray();
    }

    /// <summary>取到第一个地貌字为止的短地名：崀山八角寨丹霞 → 崀山，四姑娘山大峰 → 四姑娘山。</summary>
    private static string ShortName(string core)
    {
        const string landmarks = "山峰谷湖岛沟寨溪岭岩洞寺塔林原瀑";
        for (var i = 1; i < Math.Min(core.Length, 6); i++)
            if (landmarks.Contains(core[i])) return core[..(i + 1)];
        return core;
    }

    /// <summary>去掉线路后缀、括号说明与城市前缀，得到真正用于搜图的地名。</summary>
    private static string CoreName(HikeSpot spot)
    {
        var core = (spot.Name ?? string.Empty).Trim();
        bool changed;
        do
        {
            changed = false;
            foreach (var suffix in NameSuffixes)
                if (core.Length > suffix.Length + 1 && core.EndsWith(suffix, StringComparison.Ordinal))
                { core = core[..^suffix.Length]; changed = true; break; }
        } while (changed);

        core = Regex.Replace(core, @"[（(].*?[)）]", string.Empty).Trim();
        var city = (spot.City ?? string.Empty).Trim();
        if (city.Length >= 2 && core.Length > city.Length + 1 &&
            core.StartsWith(city, StringComparison.Ordinal))
            core = core[city.Length..];
        return string.IsNullOrWhiteSpace(core) ? (spot.Name ?? string.Empty).Trim() : core;
    }

    private static DateTime _lastSearchAt = DateTime.MinValue;
    private static DateTime _last360At = DateTime.MinValue;

    /// <summary>多组查询词依次尝试；任一返回页稀疏时自动降级到更短的关键词。</summary>
    private static async Task<List<PhotoCandidate>> SearchAsync(HikeSpot spot, CancellationToken ct)
    {
        var all = new List<PhotoCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queries = BuildQueries(spot);

        // 主源：360 图片结构化接口，一次返回上百条且自带标题和像素尺寸，连续请求也稳定。
        foreach (var query in queries.Take(5))
        {
            if (all.Count >= 8 || ct.IsCancellationRequested) break;
            var batch = await Search360Async(query, spot, seen, ct);
            Debug($"360 「{query}」 -> {batch.Count} 条");
            all.AddRange(batch);
        }

        // 备用源：必应图片 HTML，只在 360 结果不足时才用，尽量少触发它的限流。
        if (all.Count < 8)
            foreach (var query in queries.Skip(2).Take(2))
            {
                if (all.Count >= 8 || ct.IsCancellationRequested) break;
                var batch = await SearchOnceAsync(query, spot, seen, ct);
                Debug($"BING 「{query}」 -> {batch.Count} 条");
                all.AddRange(batch);
            }

        // 先下载标题里出现完整景区名的图，避免泛旅游攻略图混进前几张。
        return all.OrderByDescending(c => c.Score).ToList();
    }

    /// <summary>
    /// 360 图片的结构化结果：字段里直接给了原图地址、标题、来源页与像素尺寸，
    /// 可以在下载前就筛掉小图，比解析搜索页 HTML 稳定得多。
    /// </summary>
    private static async Task<List<PhotoCandidate>> Search360Async(
        string query, HikeSpot spot, HashSet<string> seen, CancellationToken ct)
    {
        var wait = 400 - (int)(DateTime.UtcNow - _last360At).TotalMilliseconds;
        if (wait > 0) await Task.Delay(wait, ct);
        _last360At = DateTime.UtcNow;

        var url = "https://image.so.com/j?q=" + Uri.EscapeDataString(query) +
                  "&pd=1&pn=30&correct=" + Uri.EscapeDataString(query) + "&adstar=0&tab=all";
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) return new List<PhotoCandidate>();
        var jsonText = await response.Content.ReadAsStringAsync(ct);
        Debug($"  360 JSON {jsonText.Length} 字节");

        var result = new List<PhotoCandidate>();
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            if (!doc.RootElement.TryGetProperty("list", out var list) ||
                list.ValueKind != JsonValueKind.Array) return result;

            foreach (var item in list.EnumerateArray())
            {
                if (result.Count >= 24) break;
                var imageUrl = ReadString(item, "img");
                if (string.IsNullOrWhiteSpace(imageUrl) ||
                    !Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri) ||
                    uri.Scheme is not ("http" or "https")) continue;
                if (seen.Contains(imageUrl)) continue;

                // 尺寸已知就先挡掉缩略图，省掉大量无效下载。
                var w = ReadInt(item, "width");
                var h = ReadInt(item, "height");
                if (w > 0 && h > 0 && (w < MinWidth || h < MinHeight)) continue;

                var title = CleanTitle(WebUtility.HtmlDecode(ReadString(item, "title") ?? ""));
                var page = ReadString(item, "link");
                var score = ScoreRelevance(spot, title, page, imageUrl);
                if (score <= 0) continue;
                if (!seen.Add(imageUrl)) continue;
                result.Add(new PhotoCandidate(imageUrl, page, title, score, "360 图片"));
            }
        }
        catch (JsonException) { /* 返回非 JSON（限流页）时交给备用源 */ }
        return result;
    }

    private static string? ReadString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int ReadInt(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var m)) return m;
        return 0;
    }

    private static async Task<List<PhotoCandidate>> SearchOnceAsync(
        string query, HikeSpot spot, HashSet<string> seen, CancellationToken ct)
    {
        // 图源对连续快速请求会返回稀疏结果页，主动限速比拿到空结果再猜原因可靠。
        var wait = 1200 - (int)(DateTime.UtcNow - _lastSearchAt).TotalMilliseconds;
        if (wait > 0) await Task.Delay(wait, ct);
        _lastSearchAt = DateTime.UtcNow;

        var url = "https://cn.bing.com/images/search?q=" + Uri.EscapeDataString(query) +
                  "&qft=+filterui:imagesize-large&form=HDRSC2";
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            Debug($"  HTTP {(int)response.StatusCode}");
            return new List<PhotoCandidate>();
        }
        var html = await response.Content.ReadAsStringAsync(ct);
        Debug($"  HTML {html.Length} 字节");
        if (Environment.GetEnvironmentVariable("HP_PHOTO_DEBUG") == "1")
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "hp-photo-last.html"), html); } catch { }

        var result = new List<PhotoCandidate>();
        var matches = MAttributeRegex().Matches(html);
        var parsed = 0;
        var relevant = 0;
        foreach (Match m in matches)
        {
            if (result.Count >= 24) break;
            try
            {
                var json = WebUtility.HtmlDecode(m.Groups[1].Value);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!root.TryGetProperty("murl", out var urlProp)) continue;
                var imageUrl = urlProp.GetString();
                if (string.IsNullOrWhiteSpace(imageUrl)) continue;
                imageUrl = imageUrl.Replace("\\/", "/");
                if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri)) continue;
                if (uri.Scheme is not ("http" or "https")) continue;
                var lower = uri.AbsolutePath.ToLowerInvariant();
                if (lower.EndsWith(".svg") || lower.EndsWith(".gif")) continue;

                var page = root.TryGetProperty("purl", out var p) ? p.GetString() : null;
                var title = root.TryGetProperty("t", out var t) ? WebUtility.HtmlDecode(t.GetString() ?? "") : "";
                var clean = CleanTitle(title);
                parsed++;
                var score = ScoreRelevance(spot, clean, page, imageUrl);
                if (score <= 0) continue;
                // 只有真正可用的候选才占住去重集合：之前把被过滤掉的 URL 也加进去，
                // 会让后续降级查询里同一批图片被误判为重复，导致 0 张结果。
                if (!seen.Add(imageUrl)) continue;
                relevant++;
                result.Add(new PhotoCandidate(imageUrl, page, clean, score, "必应图片"));
            }
            catch (JsonException) { /* 单条脏数据跳过 */ }
        }
        Debug($"  m属性 {matches.Count} 个 / 解析 {parsed} / 相关 {relevant}");
        return result;
    }

    private static async Task<PhotoCacheEntry?> TryDownloadAsync(
        PhotoCandidate candidate, string dir, int index, CancellationToken ct)
    {
        try
        {
            Debug($"TRY  {candidate.Url}");
            using var perFile = CancellationTokenSource.CreateLinkedTokenSource(ct);
            perFile.CancelAfter(TimeSpan.FromSeconds(6));
            using var response = await ImageHttp.GetAsync(candidate.Url, HttpCompletionOption.ResponseHeadersRead, perFile.Token);
            if (!response.IsSuccessStatusCode) { Debug($"  FAIL http {(int)response.StatusCode}"); return null; }
            // 图床常把 JPEG 标成 application/octet-stream，是否图片交给文件头判断，不信任 Content-Type。
            var type = response.Content.Headers.ContentType?.MediaType ?? "";
            if (response.Content.Headers.ContentLength > MaxBytes) { Debug("  FAIL too large"); return null; }

            await using var source = await response.Content.ReadAsStreamAsync(perFile.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(chunk, perFile.Token)) > 0)
            {
                total += read;
                if (total > MaxBytes) { Debug("  FAIL stream too large"); return null; }
                buffer.Write(chunk, 0, read);
            }
            if (total < 12 * 1024) { Debug($"  FAIL tiny {total}B"); return null; }

            var bytes = buffer.ToArray();
            var ext = DetectExtension(bytes, type);
            if (ext is null) { Debug("  FAIL not an image"); return null; }   // HTML 错误页在这里被挡掉

            var file = $"{index}{ext}";
            var path = Path.Combine(dir, file);
            await File.WriteAllBytesAsync(path, bytes, perFile.Token);
            var (w, h) = ImageProbe.ReadSize(path);
            if (w < MinWidth || h < MinHeight)
            {
                try { File.Delete(path); } catch { }
                Debug($"  FAIL size {w}x{h}");
                return null;                                // 不够清晰，不算「高清图片」
            }

            Debug($"  OK   {w}x{h}");
            return new PhotoCacheEntry
            {
                File = file, Url = candidate.Url, Page = candidate.Page,
                Title = candidate.Title, Width = w, Height = h, Source = candidate.Source
            };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Debug("  FAIL 单张超时 6s");
            return null;                            // 只跳过这一张，不拖垮整个景区
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Debug($"  FAIL {ex.GetType().Name}: {ex.Message}"); return null; }
    }

    private static string? DetectExtension(byte[] bytes, string contentType)
    {
        if (bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return ".jpg";
        if (bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50) return ".png";
        if (bytes.Length > 12 && bytes[0] == 0x52 && bytes[8] == 0x57 && bytes[11] == 0x50) return ".webp";
        if (bytes.Length > 3 && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46) return ".gif";
        if (bytes.Length > 2 && bytes[0] == 0x42 && bytes[1] == 0x4D) return ".bmp";
        return contentType.Contains("jpeg") || contentType.Contains("jpg") ? ".jpg" : null;
    }

    // ---------------------------------------------------------------- 兜底与工具

    private PhotoItem BackdropFor(HikeSpot spot)
    {
        var key = HikePhotoTheme.For(spot);
        var path = Path.Combine(_backdropDir, $"backdrop-{key}.jpg");
        if (!File.Exists(path)) path = Path.Combine(_backdropDir, "backdrop-forest.jpg");
        var (w, h) = ImageProbe.ReadSize(path);
        return new PhotoItem
        {
            FilePath = path,
            Title = $"{spot.Name} · {HikePhotoTheme.LabelOf(key)}意境",
            Kind = PhotoKind.Backdrop,
            SourceText = "程序化绘制的意境插画，非景区实景照片",
            Width = w, Height = h
        };
    }

    private static Func<PhotoCacheEntry, PhotoItem> ToPhotoItem(string dir) => e => new PhotoItem
    {
        FilePath = Path.Combine(dir, e.File),
        Title = string.IsNullOrWhiteSpace(e.Title) ? "景区图片" : e.Title,
        Kind = PhotoKind.Online,
        SourceText = (string.IsNullOrWhiteSpace(e.Source) ? "必应图片" : e.Source) +
                     "检索 · 版权归原作者 · 仅本机浏览",
        SourceUrl = e.Url,
        PageUrl = e.Page,
        Width = e.Width,
        Height = e.Height
    };

    private static bool TryReadCache(string metaPath, out PhotoCacheMeta meta)
    {
        meta = new PhotoCacheMeta();
        try
        {
            if (!File.Exists(metaPath)) return false;
            var loaded = JsonSerializer.Deserialize<PhotoCacheMeta>(File.ReadAllText(metaPath), JsonOptions);
            if (loaded is null || loaded.Items.Count == 0) return false;
            if (loaded.Version < CacheVersion) return false;
            if (DateTimeOffset.Now - loaded.Updated > CacheLifetime) return false;
            meta = loaded;
            return true;
        }
        catch { return false; }
    }

    private static string CacheKey(string name) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..16].ToLowerInvariant();

    private static string SafeFileName(string name) =>
        string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();

    private static string CleanTitle(string title)
    {
        title = Regex.Replace(title ?? "", @"\s+", " ").Trim();
        return title.Length > 60 ? title[..60] + "…" : title;
    }

    private static readonly string[] AdWords =
    {
        "文凭", "毕业证", "办证", "证书", "代开", "发票", "博彩", "彩票", "加Q", "Q微",
        "代办", "学历", "招聘", "加盟", "微商", "二维码", "开户", "贷款", "成人用品"
    };

    // 按长度降序排列，CoreName 会反复剥离，直到得到真正的地名。
    private static readonly string[] NameSuffixes =
    {
        "国家级风景名胜区", "国家森林公园", "国家森林步道", "国家地质公园", "风景名胜区",
        "自然保护区", "旅游度假区", "国家公园", "地质公园", "风景区", "森林公园",
        "环湖步道", "登山步道", "经典环线", "经典线路", "大环线", "小环线", "环山线",
        "大峡谷", "景区", "步道", "栈道", "环线", "穿越", "线路", "主峰", "登山",
        "公园", "徒步", "旅行", "越野", "全线", "线", "段", "道"
    };

    /// <summary>付费素材站 / 图片下载站的水印图，版权与观感都不适合直接展示。</summary>
    private static readonly string[] StockWords =
    {
        "正版图片", "高清图片下载", "摄图网", "千图网", "包图网", "觅元素", "素材下载", "图片素材"
    };

    /// <summary>
    /// 给候选打分：2 = 标题/来源页出现完整景区核心地名，1 = 出现核心地名前三字，0 = 丢弃。
    ///
    /// 之前把城市名也算命中，结果「湖州 莫干山」搜出月亮酒店、「中山 五桂山」搜出城市夜景，
    /// 虽然是真实照片却不是该景区，等于另一种「假图」。现在只认景区名本身，
    /// 宁可少显示、明确提示未找到，也不拿城市风光冒充。
    /// </summary>
    private static int ScoreRelevance(HikeSpot spot, string title, string? page, string imageUrl)
    {
        var text = title + " " + page + " " + imageUrl;
        if (AdWords.Any(text.Contains)) return 0;
        if (StockWords.Any(title.Contains)) return 0;

        var core = CoreName(spot);
        if (core.Length < 2) return 1;
        if (text.Contains(core, StringComparison.OrdinalIgnoreCase)) return 2;
        if (core.Length >= 4 && text.Contains(core[..3], StringComparison.OrdinalIgnoreCase)) return 1;
        return 0;
    }

    private static void Debug(string line)
    {
        if (Environment.GetEnvironmentVariable("HP_PHOTO_DEBUG") != "1") return;
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "hp-photo-debug.log"), line + Environment.NewLine); }
        catch { }
    }

    private static HttpClient CreateClient(bool withReferer)
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
        if (withReferer)
        {
            client.DefaultRequestHeaders.Referrer = new Uri("https://cn.bing.com/");
            client.DefaultRequestHeaders.Accept.ParseAdd(
                "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8");
            client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("zh-CN,zh;q=0.9,en;q=0.8");
        }
        return client;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    [GeneratedRegex("m=\"(\\{&quot;.*?\\})\"", RegexOptions.Singleline)]
    private static partial Regex MAttributeRegex();

    private sealed record PhotoCandidate(string Url, string? Page, string Title, int Score, string Source);

    private sealed class PhotoCacheMeta
    {
        public string Query { get; set; } = string.Empty;
        public DateTimeOffset Updated { get; set; }
        public int Version { get; set; } = 1;
        public List<PhotoCacheEntry> Items { get; set; } = new();
    }

    private sealed class PhotoCacheEntry
    {
        public string File { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public string? Page { get; set; }
        public string Title { get; set; } = string.Empty;
        public int Width { get; set; }
        public int Height { get; set; }
        public string Source { get; set; } = "必应图片";
    }
}
