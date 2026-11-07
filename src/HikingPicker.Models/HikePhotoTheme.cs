namespace HikingPicker.Models;

/// <summary>
/// 为「内置意境示意图」挑一类地貌。只在离线 / 没找到真实照片时兜底，
/// 选出来的图仍然是程序化插画，不代表该景区长这样。
///
/// 顺序即优先级：先判特征最强的地貌，再判季节与植被，最后按地形兜底。
/// </summary>
public static class HikePhotoTheme
{
    public static readonly string[] Keys =
    {
        "danxia", "karst", "snow", "coast", "terrace",
        "autumn", "lake", "canyon", "alpine", "forest"
    };

    private static readonly (string Key, string[] Words)[] Rules =
    {
        ("snow", new[] { "雪山", "冰川", "雪岭", "雪线", "雾凇", "冰瀑", "冰洞", "积雪", "玉龙雪山", "贡嘎", "梅里" }),
        ("coast", new[] { "海岸", "海岛", "沙滩", "岬角", "海蚀", "看海", "滨海", "海岛", "潮汐", "渔村" }),
        ("danxia", new[] { "丹霞", "赤壁", "红岩", "赤水", "崀山", "龙虎山", "龟峰", "翠微峰", "方岩", "齐云山" }),
        ("karst", new[] { "喀斯特", "峰林", "石林", "溶洞", "洞穴", "天坑", "天生桥", "张家界", "桂林", "峰丛", "石芽" }),
        ("terrace", new[] { "梯田", "晒秋", "古村", "村落", "茶园", "农耕", "哈尼", "龙脊", "篁岭" }),
        ("autumn", new[] { "红叶", "彩林", "银杏", "秋色", "枫叶", "黄叶", "晒秋", "层林尽染" }),
        ("lake", new[] { "湖泊", "湿地", "天池", "海子", "水库", "倒影", "碧潭", "湖畔", "镜泊湖" }),
        ("canyon", new[] { "峡谷", "瀑布", "溯溪", "溪流", "大峡谷", "一线天", "栈道", "飞瀑", "水帘" }),
        ("alpine", new[] { "草甸", "云海", "高山", "垭口", "山脊", "日出", "观星", "露营", "顶峰", "高原" }),
        ("forest", new[] { "森林", "竹林", "古树", "林海", "氧吧", "公园", "步道", "松林", "杉林" })
    };

    public static readonly Dictionary<string, string> Labels = new()
    {
        ["danxia"] = "丹霞赤壁",
        ["karst"] = "喀斯特峰林",
        ["snow"] = "雪山冰川",
        ["coast"] = "海岸岬角",
        ["terrace"] = "梯田村落",
        ["autumn"] = "秋色红叶",
        ["lake"] = "高原湖泊",
        ["canyon"] = "峡谷瀑布",
        ["alpine"] = "高山草甸云海",
        ["forest"] = "森林步道"
    };

    /// <summary>返回 Assets/Backdrops/backdrop-{key}.jpg 的 key。</summary>
    public static string For(HikeSpot spot)
    {
        var text = string.Concat(spot.Tags) + " " + spot.Name + " " + spot.Description;
        foreach (var (key, words) in Rules)
            if (words.Any(text.Contains)) return key;

        // 没命中特征词时按地形强度给一个不会太离谱的类别
        if (spot.Elevation is >= 3000) return "snow";
        if (spot.Level >= 4 || (spot.DistanceKm ?? 0) >= 18) return "alpine";
        return spot.Seasons.Contains("冬") ? "snow" : "forest";
    }

    public static string LabelOf(string key) => Labels.TryGetValue(key, out var label) ? label : "山岳意境";
}
