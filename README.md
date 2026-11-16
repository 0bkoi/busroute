# 公交路线自动化选择系统

南京邮电大学程序设计实训课题。输入起点和终点，给出公交乘车方案（最短时间 / 最少换乘 / 最少站数），
没有直达线路时给出换乘方案，并显示预估总耗时和首末班时间。

## 目录结构

| 路径 | 内容 |
| --- | --- |
| `src/BusRoute.Core` | 核心类库：数据模型、建图、最短路算法、耗时计算、SQLite 数据读写 |
| `src/BusRoute.Cli` | 命令行界面 |
| `src/BusRoute.Gui` | 图形界面 |
| `tests/BusRoute.Tests` | 单元测试和随机对拍测试 |

界面层只负责输入输出，所有算法都在 Core 里，命令行和图形界面共用同一份。

## 运行

需要 .NET 10 SDK。

```sh
dotnet run --project src/BusRoute.Cli    # 命令行版
dotnet run --project src/BusRoute.Gui    # 图形界面版
dotnet test                              # 运行全部测试
dotnet format                            # 按 .editorconfig 整理格式
```

## 开发约定

- 每个公开的类型、函数、参数、返回值都要写 XML 文档注释，缺注释编译不通过（CS1591）。
- 所有警告当作错误。
- Core 里的算法用显式循环和数组实现，不用 LINQ 链式调用。
- 推送后 GitHub Actions 会在 Windows / macOS / Linux 上检查格式、编译并运行测试。

## 数据

程序第一次运行时会写入几条示例线路。真实数据有两份，管理员登录后在“数据管理 → 从文件批量导入”里导入，
或者运行（`--clear` 表示先清空现有线路，避免示例线路和真实数据混在一起）：

```sh
dotnet run --project src/BusRoute.Cli -- import data/nanjing-amap.json --clear
```

| 文件 | 来源 | 说明 |
| --- | --- | --- |
| `data/nanjing-amap.json` | 高德开放平台公交线路查询 | 由 `tools/fetch_amap.py` 下载并整理成本系统的线路文件格式；含真实的首末班时间和站间路程 |
| `data/nanjing-bus.json` | OpenStreetMap | 由 `data/nanjing-bus.overpassql` 从 Overpass API 导出；只覆盖部分线路 |

两份数据都没有站间乘车时间，导入时按站间路程除以平均车速（18 公里/小时）估算。
高德的数据仅用于本课程作业，不对外发布。

## 数据来源

公交线路和站点数据来自 OpenStreetMap，© OpenStreetMap contributors，
以 [ODbL](https://opendatacommons.org/licenses/odbl/) 许可发布。
