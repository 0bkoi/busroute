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

`data/nanjing-bus.json` 是南京市公交线路数据，由 `data/nanjing-bus.overpassql` 这条查询从 Overpass API 导出。
管理员登录后在“数据管理 → 从文件批量导入”里导入，或者运行：

```sh
dotnet run --project src/BusRoute.Cli -- import data/nanjing-bus.json
```

OpenStreetMap 由志愿者绘制，只覆盖了南京的部分线路；它没有站间时间，导入时按两站距离估算。

## 数据来源

公交线路和站点数据来自 OpenStreetMap，© OpenStreetMap contributors，
以 [ODbL](https://opendatacommons.org/licenses/odbl/) 许可发布。
