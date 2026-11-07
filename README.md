# 峦途 · 全国登山路线选择器（HikingPicker）

一个**完全离线**的本地桌面工具：按省份 / 城市 / 强度 / 季节 / 参考热度 / 地形 / 看点组合筛选全国登山线路，
在软件内自绘「两步路」风格的轨迹地图、海拔剖面与地点路标，并记住每个本地账户的筛选与选择。

- 技术栈：.NET 10 + Avalonia 11，无外部 MVVM 框架，手写 `ViewModelBase` / `RelayCommand`
- 四项目三层架构：`HikingPicker.Models` / `DAL` / `BLL` / `Desktop`
- 数据：763 条线路、2230 条可选路线、623 条风景路线（含 162 条县域 A 级景区），34 个省级行政区全覆盖
- 合规：地图为自绘经纬网格，不加载地图瓦片、不绘制国界、不需要任何地图 key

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

调试时可加 `--guest` 跳过登录、`--view=scenic` 指定默认页签。

## 项目结构

| 项目 | 职责 |
| --- | --- |
| `HikingPicker.Models` | 实体、值对象、偏好模型；`HikeInsights` 从看点标签推导季节 / 参考热度 / 地形 |
| `HikingPicker.DAL` | JSON 离线库、OSM 在线检索、GPX/CSV 导入导出、路线装配、本地用户与收藏存储 |
| `HikingPicker.BLL` | 筛选 / 排序 / 候选清单 / 登录会话 / 在线降级 |
| `HikingPicker.Desktop` | Avalonia 界面、自绘地图控件、ViewModel、无界面自检入口 |
| `tools/` | 数据生成脚本（`build-scenic.mjs` / `build-routes.mjs`）、图标与验证脚本 |

数据文件都在 `src/HikingPicker.DAL/Data/`，以内嵌资源打包，运行时优先读取程序目录下同名 `Data\` 文件。

## 重新生成数据

```bash
node tools/build-scenic.mjs     # 生成 scenic.json（风景路线 + 县域 A 级景区）
node tools/build-routes.mjs     # 依据三份 JSON 生成 routes.json（示意走向 + 海拔剖面）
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

## 数据口径与免责声明

- **坐标**：绝大多数为「城市 / 县域范围示意定位」，界面有明确标注，不是精确山体坐标。
- **海拔剖面**：示意值。仅资料明确给出主峰高度的线路使用真实山顶海拔；其余按强度档估算。
  登山口 → 最高点 → 终点三者严格自洽，爬升由剖面逐点累加得出，但数值不代表实测。
- **参考热度**：离线估算分（0–100），由景区等级、官方名录、看点、里程、是否含实测轨迹推导，
  **不是实时浏览量**。季节与地形同样是从看点标签推导的分类，供组合筛选使用。
- **景区等级**：县域条目按公开文旅 A 级景区名录整理，部分景区后续可能已升级或调整，
  出发前请以当地最新公告为准。
- 里程、耗时为公开攻略的常见参考区间。出发前请核实开放、管制与天气信息，本工具不作为导航依据。

## Git 提交约定

使用 [Conventional Commits](https://www.conventionalcommits.org/)：

```
<type>(<scope>): <简短中文描述>

<可选正文：说明动机、实现取舍、验证方式>
```

`type` 取 `feat` / `fix` / `refactor` / `perf` / `docs` / `test` / `chore`；
`scope` 取 `data` / `map` / `filter` / `track` / `ui` / `repo` 等。
提交前保证 `dotnet build -c Release` 0 警告 0 错误、`--selftest` 输出 `自检完成: OK`。
构建产物、自检截图与本地用户数据一律不入库（见 `.gitignore`）。

## 许可

见 [LICENSE.txt](LICENSE.txt)。
