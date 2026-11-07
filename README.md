# 峦途 · 全国登山路线选择器（HikingPicker）

一个**以离线数据为核心**的本地桌面工具：按省份 / 城市 / 强度 / 季节 / 参考热度 / 地形 / 看点组合筛选全国登山线路，
在软件内自绘「两步路」风格的轨迹地图、海拔剖面与地点路标，**单击卡片即可查看该景区的高清图片与图集**，
并记住每个本地账户的筛选与选择。

- 技术栈：.NET 10 + Avalonia 11，无外部 MVVM 框架，手写 `ViewModelBase` / `RelayCommand`
- 四项目三层架构：`HikingPicker.Models` / `DAL` / `BLL` / `Desktop`
- 数据：763 条线路、2230 条可选路线、623 条风景路线（含 162 条县域 A 级景区），34 个省级行政区全覆盖
- 合规：地图为自绘经纬网格，不加载地图瓦片、不绘制国界、不需要任何地图 key；
  图片检索可用开关一键关闭，软件本身不打包分发任何第三方图片（真实照片仅按需缓存在本机）

## 构建与运行

```bash
dotnet restore HikingPicker.sln
dotnet build   HikingPicker.sln -c Release
dotnet run --project src/HikingPicker.Desktop -c Release
```

发行版入口：`src/HikingPicker.Desktop/bin/Release/net10.0/HikingPicker.Desktop.exe`

无界面自检（不联网、不改真实用户数据，结果写到 `selftest.txt`）：

```bash
cd src/HikingPicker.Desktop/bin/Release/net10.0
./HikingPicker.Desktop.exe --selftest
```

调试时可加 `--guest` 跳过登录、`--view=scenic|map|detail|photos` 指定预置状态、`--name=翠微峰` 预选指定景区。
单独排查图片源（**会联网**，结果写 `phototest.txt`，`--offline` 可强制离线、
`--refresh` 清缓存重取、`--batch=N` 批量抽样）：

```bash
./HikingPicker.Desktop.exe --phototest --name=翠微峰 --refresh
./HikingPicker.Desktop.exe --phototest --batch=20 --refresh
```

## 项目结构

| 项目 | 职责 |
| --- | --- |
| `HikingPicker.Models` | 实体、值对象、偏好模型；`HikeInsights` 推导季节 / 热度 / 地形，`PhotoItem` / `HikePhotoTheme` 描述图片与意境图分类 |
| `HikingPicker.DAL` | JSON 离线库、OSM 在线检索、GPX/CSV 导入导出、路线装配、`PhotoLibrary` 图片库与 `ImageProbe` 图片头解析、本地用户与收藏存储 |
| `HikingPicker.BLL` | 筛选 / 排序 / 候选清单 / 登录会话 / 在线降级 |
| `HikingPicker.Desktop` | Avalonia 界面、自绘地图控件、ViewModel、`PhotoWindow` 图集窗口、`PhotoImageLoader` 图片解码缓存、无界面自检入口 |
| `tools/` | 数据生成脚本（`build-scenic.mjs` / `build-routes.mjs`）、意境图生成（`build-backdrops.py`）、图标与验证脚本 |

数据文件都在 `src/HikingPicker.DAL/Data/`，以内嵌资源打包，运行时优先读取程序目录下同名 `Data\` 文件。

## 重新生成数据

```bash
node tools/build-scenic.mjs     # 生成 scenic.json（风景路线 + 县域 A 级景区）
node tools/build-routes.mjs     # 依据三份 JSON 生成 routes.json（示意走向 + 海拔剖面）
python tools/build-backdrops.py # 重新生成 10 张 1920x1080 意境示意图（需 Pillow / numpy）
```

行格式（第 11 字段为可选山顶海拔）：

```
省|城市或县|名称|难度1-4|里程km|小时|看点标签|描述|起终点|沿途地名(/分隔)|海拔m
```

生成器内置自洽校验：往返 / 环线端点必须回到登山口海拔、穿越终点必须在合理区间、
爬升量必须等于剖面正增量之和、同一线路的三条路线形态不得雷同。

## 接入真实 GPS 轨迹

软件内置的路线是**程序化生成的示意走向，不是实测 GPS，不可用于导航**。
有公开 GPX 时，把文件放到以下任一目录，重启后会自动挂到同名线路，并成为该线路的第一条
「实测 GPS 轨迹」（卡片与地图都会显示 `实测 GPS` 徽标）：

```
<程序目录>/Data/gpx/<线路名>.gpx
%LOCALAPPDATA%/HikingPicker/gpx/<线路名>.gpx
```

也可以在界面点「导入 GPX / CSV」即时导入。GPX 轨道 `<name>` 或文件名与线路名一致即可匹配；
匹配不到的不会新建线路，避免污染全库。示意轨迹与实测轨迹可用「轨迹」筛选分开查看。

## 景区图片

> **先说清楚**：软件本身**不内置任何景区的真实照片**。763 条线路要各自打包授权高清图，
> 体积和版权都不现实。真实照片一律在点开卡片时**按需联网检索并缓存到本机**；
> 只有翠微峰在开发调试时被反复验证过，所以它最早有缓存，并不是只对它做了图片。
> 断网、图源繁忙或确实没有公开高清图时，才会回退到内置意境插画，界面明确标注「非实景」。

单击任意线路卡片，右侧「线路详情」顶部会显示该景区封面；点封面或卡片上的「▣ 景区图片」
打开独立图集窗口。检索期间封面显示「正在获取该景区真实照片…」，不会先甩一张插画当结果。
图片按三级优先级取用：

1. **本地照片**（最高优先级，完全离线）：放在 `%LOCALAPPDATA%/HikingPicker/photos/`
   或 `<程序目录>/Data/photos/`，文件名用景区全名，例如 `宁都翠微峰景区.jpg`；
   加 `-2`、`-3` 或说明文字后缀可放多张。图集窗口的「打开照片目录」可直接打开该文件夹。
2. **联网检索的景区真实图片**：主源是 360 图片结构化接口（返回标题、来源页与像素尺寸，
   可在下载前筛掉缩略图），结果不足时才用必应图片兜底。查询词由「城市+核心地名」逐级降级到
   短地名，候选按「标题是否含完整景区名」打分排序，宁可提示未取到也不拿城市风光冒充；
   下载后再校验文件头与尺寸（≥600×380）。结果缓存到
   `%LOCALAPPDATA%/HikingPicker/photo-cache/`（14 天有效），二次打开秒开。缓存带版本号，
   相关性口径升级后旧图自动失效。图集窗口右上角开关可关闭联网，关闭后不再发起任何图片请求。
3. **内置意境示意图**（兜底）：`Assets/Backdrops/` 下 10 类 1920×1080 程序化风景插画，
   断网、图源失败或没有本地照片时显示，界面明确标注「意境示意图 · 非实景」。

图集窗口支持：多图切换（按钮或 ← → 键）、适应窗口 / 原始 1:1、另存为、重新检索（清缓存）、
打开照片目录、查看来源页、Esc 关闭。每张图都显示来源角标、分辨率与来源说明。

**图片合规说明**：联网检索只发送景区名与城市名，不上传任何用户数据；图片仅缓存在用户本机，
不随软件打包分发，版权归原作者，仅供个人在本软件内浏览参考。标题相关性为自动判定，
个别结果仍可能与景区名不完全对应，请自行核对。内置意境图是程序绘制的插画，不代表任何景区的真实景观。

批量验证（`--refresh` 会清缓存重取，用于确认图源可用性；连续大批量请求可能触发限流）：

```bash
./HikingPicker.Desktop.exe --phototest --batch=20 --refresh
# 结果写 phototest.txt，逐条列出每个景区拿到几张真实照片与耗时
```

实测 20 个不同省份 / 类型景区：**20/20 拿到真实照片，平均约 1.5 秒**。

排查图源故障时设环境变量 `HP_PHOTO_DEBUG=1`，会把检索页与逐张下载结果写到系统临时目录
（`hp-photo-last.html` / `hp-photo-debug.log`）。未处理异常会写 `crash.txt`，两者都默认关闭、不入库。

## 数据口径与免责声明

- **坐标**：绝大多数为「城市 / 县域范围示意定位」，界面有明确标注，不是精确山体坐标。
- **海拔剖面**：示意值。仅资料明确给出主峰高度的线路使用真实山顶海拔；其余按强度档估算。
  登山口 → 最高点 → 终点三者严格自洽，爬升由剖面逐点累加得出，但数值不代表实测。
- **参考热度**：离线估算分（0–100），由景区等级、官方名录、看点、里程、是否含实测轨迹推导，
  **不是实时浏览量**。季节与地形同样是从看点标签推导的分类，供组合筛选使用。
- **景区等级**：县域条目按公开文旅 A 级景区名录整理，部分景区后续可能已升级或调整，
  出发前请以当地最新公告为准。
- **景区图片**：网络图片来自公开搜索结果，版权归原作者；内置意境图为插画、非实景。
  两者都不作为实地状况依据。
- 里程、耗时为公开攻略的常见参考区间。出发前请核实开放、管制与天气信息，本工具不作为导航依据。

## Git 提交约定

使用 [Conventional Commits](https://www.conventionalcommits.org/)：

```
<type>(<scope>): <简短中文描述>

<可选正文：说明动机、实现取舍、验证方式>
```

`type` 取 `feat` / `fix` / `refactor` / `perf` / `docs` / `test` / `chore`；
`scope` 取 `data` / `map` / `filter` / `track` / `photo` / `ui` / `repo` 等。
提交前保证 `dotnet build -c Release` 0 警告 0 错误、`--selftest` 输出 `自检完成: OK`。
构建产物、自检截图与本地用户数据一律不入库（见 `.gitignore`）。

## 许可

见 [LICENSE.txt](LICENSE.txt)。
