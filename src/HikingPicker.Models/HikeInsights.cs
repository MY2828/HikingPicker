namespace HikingPicker.Models;

/// <summary>
/// 从已有的看点标签、强度、里程、来源推导「季节 / 参考热度 / 地形难度」三个筛选维度。
///
/// 为什么要推导而不是写死在 JSON：全库 600+ 条来自五路数据（原始清单、国家步道、
/// 风景路线、用户导入、在线缓存），逐条人工标注季节和热度不现实，也不好维护。
/// 这里只用公开可核对的信号（官方名录、景区等级、看点标签、里程、强度）加一个
/// 名称稳定值，所有条目都能得到确定性的、同一套口径的结果。
///
/// 重要：「参考热度」是离线估算分，不是实时浏览量，界面必须如实标注。
/// </summary>
public static class HikeInsights
{
    public static readonly string[] SeasonOptions =
    {
        "全部季节", "春", "夏", "秋", "冬", "四季皆宜"
    };

    public static readonly string[] PopularityOptions =
    {
        "全部热度", "热门（70+）", "小众（50–69）", "冷门（<50）"
    };

    public static readonly string[] TerrainOptions =
    {
        "全部地形", "平缓步道", "常规山径", "陡坡登高", "长线穿越", "险道野路"
    };

    public static readonly string[] TrackSourceOptions =
    {
        "全部轨迹", "含实测 GPS", "仅示意走向"
    };

    private static readonly string[] SpringKeys =
        { "花木", "杜鹃", "油菜", "桃花", "樱花", "春", "踏青", "茶园", "梯田" };

    // 「森林」「人文」「观景」这类标签全库过半都有，不能当季节信号，否则夏季会命中 75% 的线路。
    private static readonly string[] SummerKeys =
        { "避暑", "溯溪", "瀑布", "漂流", "峡谷", "草原", "云海", "露营",
          "观鸟", "海岛", "海岸", "湿地", "洞穴", "湖泊", "看水" };

    private static readonly string[] AutumnKeys =
        { "红叶", "秋", "银杏", "彩林", "晒秋", "梯田", "草甸", "日出", "观星",
          "长城", "古道", "村落", "花木" };

    private static readonly string[] WinterKeys =
        { "雪山", "冰川", "冰瀑", "滑雪", "雾凇", "温泉", "冰洞", "雪" };

    private static readonly string[] FamousKeys =
        { "世界遗产", "雪山", "云海", "日出", "丹霞", "喀斯特", "梯田", "红叶", "湖泊", "瀑布", "云海" };

    private static readonly string[] WildKeys = { "险道", "野路", "硬核", "栈道野路" };

    /// <summary>在数据层载入 / 导入时补齐派生字段；重复调用结果一致。</summary>
    public static void Enrich(HikeSpot spot)
    {
        spot.Seasons = InferSeasons(spot);
        spot.Popularity = InferPopularity(spot);
        spot.Terrain = InferTerrain(spot);
    }

    public static List<string> InferSeasons(HikeSpot spot)
    {
        var haystack = string.Concat(spot.Tags) + spot.Name + spot.Description;
        var set = new List<string>();
        if (SpringKeys.Any(haystack.Contains)) set.Add("春");
        if (SummerKeys.Any(haystack.Contains)) set.Add("夏");
        if (AutumnKeys.Any(haystack.Contains)) set.Add("秋");
        if (WinterKeys.Any(haystack.Contains)) set.Add("冬");
        // 命中三季以上说明这条线路没有明显季节偏向，归到「四季」而不是把四季都打上，
        // 否则每个季节筛选都会把大半库筛出来，失去组合筛选的意义。
        if (set.Count == 0 || set.Count >= 3) return new List<string> { "四季" };
        return set;
    }

    /// <summary>
    /// 离线参考热度 25–99：等级 / 官方名录 / 知名看点 / 实测轨迹 / 里程适中 / 名称稳定值。
    /// 名称稳定值只用来把同类条目拉开一点，避免整屏分数完全相同。
    /// </summary>
    public static int InferPopularity(HikeSpot spot)
    {
        var score = 25;
        if (spot.Grade == "4A景区") score += 15;
        score += spot.Source switch
        {
            "国家林草局" => 12,
            "国家体育总局" => 10,
            "县域 A 级景区整理" => 8,
            "开放数据" => 4,
            "自建导入" => 0,
            _ => 6
        };

        var haystack = string.Concat(spot.Tags) + spot.Description;
        score += Math.Min(15, FamousKeys.Count(haystack.Contains) * 5);
        if (spot.TrackPoints.Count > 1) score += 12;
        if (spot.Level == 4) score += 4;
        if (spot.DistanceKm is >= 5 and <= 15) score += 5;
        score += (int)(StableHash(spot.Name) % 20);
        return Math.Clamp(score, 1, 99);
    }

    public static string InferTerrain(HikeSpot spot)
    {
        var tags = string.Concat(spot.Tags);
        if (spot.Level == 4 || WildKeys.Any(tags.Contains)) return "险道野路";
        if ((spot.DistanceKm ?? 0) >= 15 || spot.Hours >= 7) return "长线穿越";
        if (spot.Level >= 3 || (spot.Elevation ?? 0) >= 1500) return "陡坡登高";
        if (spot.Level <= 1 && new[] { "步道", "亲子", "村落", "城市", "湖泊" }.Any(tags.Contains))
            return "平缓步道";
        return "常规山径";
    }

    /// <summary>季节筛选：选「四季皆宜」时，四季条目与未标注条目都算命中。</summary>
    public static bool MatchesSeason(HikeSpot spot, string? option)
    {
        if (string.IsNullOrWhiteSpace(option) || option == "全部季节") return true;
        if (option == "四季皆宜") return spot.Seasons.Contains("四季");
        return spot.Seasons.Contains(option) || spot.Seasons.Contains("四季");
    }

    public static bool MatchesPopularity(HikeSpot spot, string? option) => option switch
    {
        "热门（70+）" => spot.Popularity >= 70,
        "小众（50–69）" => spot.Popularity is >= 50 and < 70,
        "冷门（<50）" => spot.Popularity < 50,
        _ => true
    };

    public static bool MatchesTrackSource(HikeSpot spot, string? option) => option switch
    {
        "含实测 GPS" => spot.HasMeasuredRoute,
        "仅示意走向" => !spot.HasMeasuredRoute,
        _ => true
    };

    private static uint StableHash(string text)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (var ch in text)
            {
                hash ^= ch;
                hash *= 16777619;
            }
            return hash;
        }
    }
}
