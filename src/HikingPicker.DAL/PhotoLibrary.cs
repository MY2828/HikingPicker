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
/// 1. 联网检索只把「景区名 + 城市名」作为搜索词发给必应图片搜索，不上传任何用户数据；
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
                LastOnlineStatus = "未检索到图片，已显示意境示意图";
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
                LastOnlineStatus = "图片源不可达，已显示意境示意图";
                return Array.Empty<PhotoItem>();
            }

            // 按像素面积排序，保证封面是最大的那张
            saved = saved.OrderByDescending(e => (long)e.Width * e.Height).ToList();
            var meta = new PhotoCacheMeta
            {
                Query = BuildQuery(spot),
                Updated = DateTimeOffset.Now,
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

    private static string BuildQuery(HikeSpot spot)
    {
        var name = spot.Name.Trim();
        // 名称里已带城市就不重复；县域名录条目补上城市能显著减少同名误命中
        var city = string.IsNullOrWhiteSpace(spot.City) || name.Contains(spot.City)
            ? string.Empty : spot.City;
        return $"{city} {name} 景区 风景".Trim();
    }

    private static async Task<List<PhotoCandidate>> SearchAsync(HikeSpot spot, CancellationToken ct)
    {
        var query = Uri.EscapeDataString(BuildQuery(spot));
        var url = $"https://cn.bing.com/images/search?q={query}&qft=+filterui:imagesize-large&form=HDRSC2";
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) return new List<PhotoCandidate>();
        var html = await response.Content.ReadAsStringAsync(ct);
        if (Environment.GetEnvironmentVariable("HP_PHOTO_DEBUG") == "1")
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "hp-photo-last.html"), html); } catch { }

        var result = new List<PhotoCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in MAttributeRegex().Matches(html))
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
                if (!seen.Add(imageUrl)) continue;

                var lower = uri.AbsolutePath.ToLowerInvariant();
                if (lower.EndsWith(".svg") || lower.EndsWith(".gif")) continue;

                var page = root.TryGetProperty("purl", out var p) ? p.GetString() : null;
                var title = root.TryGetProperty("t", out var t) ? WebUtility.HtmlDecode(t.GetString() ?? "") : "";
                var clean = CleanTitle(title);
                if (!IsRelevant(spot, clean, page, imageUrl)) continue;
                result.Add(new PhotoCandidate(imageUrl, page, clean));
            }
            catch (JsonException) { /* 单条脏数据跳过 */ }
        }
        return result;
    }

    private static async Task<PhotoCacheEntry?> TryDownloadAsync(
        PhotoCandidate candidate, string dir, int index, CancellationToken ct)
    {
        try
        {
            Debug($"TRY  {candidate.Url}");
            using var response = await ImageHttp.GetAsync(candidate.Url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) { Debug($"  FAIL http {(int)response.StatusCode}"); return null; }
            // 图床常把 JPEG 标成 application/octet-stream，是否图片交给文件头判断，不信任 Content-Type。
            var type = response.Content.Headers.ContentType?.MediaType ?? "";
            if (response.Content.Headers.ContentLength > MaxBytes) { Debug("  FAIL too large"); return null; }

            await using var source = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(chunk, ct)) > 0)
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
            await File.WriteAllBytesAsync(path, bytes, ct);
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
                Title = candidate.Title, Width = w, Height = h
            };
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
        SourceText = "必应图片检索 · 版权归原作者 · 仅本机浏览",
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

    private static readonly string[] NameSuffixes =
    {
        "国家级风景名胜区", "国家森林公园", "国家森林步道", "国家地质公园", "风景名胜区",
        "自然保护区", "旅游度假区", "国家公园", "风景区", "森林公园", "大峡谷", "景区",
        "步道", "环线", "穿越", "线路", "主峰", "登山", "公园", "徒步", "旅行"
    };

    /// <summary>
    /// 图片搜索会混入 SEO 广告图。要求标题 / 来源页 / 图片地址里出现景区核心词，
    /// 并直接排除明显广告词，避免把无关图片当成景区实景展示。
    /// </summary>
    private static bool IsRelevant(HikeSpot spot, string title, string? page, string imageUrl)
    {
        var text = title + " " + page + " " + imageUrl;
        if (AdWords.Any(text.Contains)) return false;

        var core = spot.Name;
        foreach (var suffix in NameSuffixes)
            if (core.EndsWith(suffix, StringComparison.Ordinal))
            { core = core[..^suffix.Length]; break; }
        if (!string.IsNullOrWhiteSpace(spot.City) &&
            core.StartsWith(spot.City, StringComparison.Ordinal) && core.Length > spot.City.Length + 1)
            core = core[spot.City.Length..];
        if (core.Length < 2) return true;

        var keys = new List<string> { core };
        if (core.Length >= 3) keys.Add(core[..2]);
        if (core.Length >= 4) keys.Add(core[^2..]);
        return keys.Any(k => k.Length >= 2 && text.Contains(k, StringComparison.OrdinalIgnoreCase));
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
        if (withReferer) client.DefaultRequestHeaders.Referrer = new Uri("https://cn.bing.com/");
        return client;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    [GeneratedRegex("m=\"(\\{&quot;.*?\\})\"", RegexOptions.Singleline)]
    private static partial Regex MAttributeRegex();

    private sealed record PhotoCandidate(string Url, string? Page, string Title);

    private sealed class PhotoCacheMeta
    {
        public string Query { get; set; } = string.Empty;
        public DateTimeOffset Updated { get; set; }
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
    }
}
