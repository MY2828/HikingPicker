namespace HikingPicker.DAL;

/// <summary>省级行政区检索信息。中心点与半径仅用于在线检索的圆形范围，不表示行政边界。</summary>
public sealed record ProvinceInfo(string Name, string Region, double Lat, double Lon, int RadiusKm);

public static class ProvinceCatalog
{
    public static IReadOnlyList<ProvinceInfo> All { get; } = new[]
    {
        new ProvinceInfo("北京", "华北", 39.90, 116.40, 80),
        new ProvinceInfo("天津", "华北", 39.12, 117.20, 70),
        new ProvinceInfo("河北", "华北", 38.04, 114.50, 160),
        new ProvinceInfo("山西", "华北", 37.87, 112.55, 150),
        new ProvinceInfo("内蒙古", "华北", 40.84, 111.75, 250),
        new ProvinceInfo("辽宁", "东北", 41.80, 123.43, 150),
        new ProvinceInfo("吉林", "东北", 43.88, 125.32, 160),
        new ProvinceInfo("黑龙江", "东北", 45.80, 126.53, 200),
        new ProvinceInfo("上海", "华东", 31.23, 121.47, 60),
        new ProvinceInfo("江苏", "华东", 32.06, 118.80, 130),
        new ProvinceInfo("浙江", "华东", 30.27, 120.16, 140),
        new ProvinceInfo("安徽", "华东", 31.82, 117.23, 140),
        new ProvinceInfo("福建", "华东", 26.07, 119.30, 160),
        new ProvinceInfo("江西", "华东", 28.68, 115.86, 150),
        new ProvinceInfo("山东", "华东", 36.65, 117.12, 150),
        new ProvinceInfo("河南", "华中", 34.75, 113.63, 150),
        new ProvinceInfo("湖北", "华中", 30.58, 114.30, 160),
        new ProvinceInfo("湖南", "华中", 28.23, 112.94, 160),
        new ProvinceInfo("广东", "华南", 23.13, 113.26, 160),
        new ProvinceInfo("广西", "华南", 22.82, 108.37, 180),
        new ProvinceInfo("海南", "华南", 20.04, 110.20, 120),
        new ProvinceInfo("重庆", "西南", 29.56, 106.55, 130),
        new ProvinceInfo("四川", "西南", 30.57, 104.07, 200),
        new ProvinceInfo("贵州", "西南", 26.65, 106.63, 150),
        new ProvinceInfo("云南", "西南", 25.04, 102.71, 200),
        new ProvinceInfo("西藏", "西南", 29.65, 91.13, 250),
        new ProvinceInfo("陕西", "西北", 34.27, 108.95, 170),
        new ProvinceInfo("甘肃", "西北", 36.06, 103.83, 200),
        new ProvinceInfo("青海", "西北", 36.62, 101.78, 250),
        new ProvinceInfo("宁夏", "西北", 38.49, 106.23, 120),
        new ProvinceInfo("新疆", "西北", 43.83, 87.62, 300),
        new ProvinceInfo("中国香港", "港澳台", 22.32, 114.17, 40),
        new ProvinceInfo("中国澳门", "港澳台", 22.20, 113.54, 20),
        new ProvinceInfo("中国台湾", "港澳台", 25.03, 121.56, 120)
    };

    public static string[] Names => All.Select(p => p.Name).ToArray();

    public static ProvinceInfo? Find(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : All.FirstOrDefault(p => p.Name == name);

    public static string RegionOf(string? province) =>
        Find(province)?.Region ?? string.Empty;
}
