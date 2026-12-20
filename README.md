# 听歌年鉴 (MusicYearbook)

> 一个 MusicBee 本地插件：**把每一次播放完整记下来，年底给你一份中文听歌年鉴。**

原版 [MusicBeeWrapped](https://github.com/nielsjsc/MusicBeeWrapped)（MIT）做的是同一件事，但有三个不便：数据存在 `%AppData%`（便携版换机器带不走）、格式是 XML（全量重写、坏一处就整份读不出）、界面与报告全英文。这个项目是从零写的重做版，只保留它「听歌 → 出年度报告」的产品形态，代码与数据结构都是新的。

## 三个要点

1. **数据跟着便携版走**。插件用自身 DLL 位置反推 MusicBee 安装目录，写进 `<安装目录>\AppData\MusicYearbook`；盘符从 Y: 变成 Z: 也照样能找到自己。找不到便携目录时才退回 `%AppData%`。
2. **JSONL 追加写，单条损坏不牵连全家**。每年一个 `2026\plays.jsonl`，一行一条记录，跨年自动开新文件。字段只增不改，`schema` 版本号负责兼容。
3. **能采的都采了**。除了 Wrapped 原有字段，额外记录了作词/作曲/情绪/BPM/评分、音质（格式/码率/采样率）、行为（实际听了几秒、完成度、暂停、拖动次数）、环境（随机/循环/音量）、场次（sessionId）。目标是十年后回头看，不缺维度。

## 功能

| 功能 | 说明 |
| --- | --- |
| 自动记录 | 播放中每秒采样，切歌/关闭时落盘；听完不足 5 秒的跳过（可在 `config.json` 改） |
| 工具菜单 | `工具 → 听歌年鉴 - 本年报告` / `听歌年鉴 - 历年报告`，点开自动生成并打开中文 HTML 报告 |
| 中文报告 | 单文件 HTML、离线可看、无外链 |
| 独立设置窗口 | `工具 → 听歌年鉴 - 设置…`，改记录门槛 / 曲库文件数，弹自己的窗口，不用 MusicBee 内嵌面板 |
| 历史导入 | 已把 Wrapped 的 3,395 条 XML 历史转成 JSONL 写入 2026 年文件 |

## 已知问题：不要给本插件设内嵌配置面板

`ConfigurationPanelHeight` 必须保持 `0`。实测在 MusicBee **3.7.9796** 上，只要这个值大于 0，打开「首选项 → 插件」页必弹
`System.NullReferenceException`（栈：`#=z0_ypH2cyEw2qoSqR$Q==.#=zM2Uae4M=(IntPtr)`）。

几次对照实验（都真机复现过）：

| 面板内容 | 插件高度 | 打开插件页 |
| --- | --- | --- |
| 空 `Configure` | 0 | 正常 |
| 空 `Configure` | 40 | 崩溃 |
| 面板里只有一个 Label | 150 | 崩溃 |
| TableLayoutPanel 完整面板 | 150 | 崩溃 |
| 停用本插件（其他插件正常） | — | 正常 |

结论：崩溃点不在我们往面板里放什么，而在 MusicBee 为本插件挂载配置面板的那段混淆代码里，且只有本插件触发。
因此本插件彻底改走「无内嵌面板 + 自带设置窗口」路线，和 MusicBeeWrapped 的做法一致。

当前形态：

- `ConfigurationPanelHeight = 0`，`Configure()` 只记日志；MusicBee 不会再为本插件创建内嵌面板，打开「首选项 → 插件」不再报错。
- 代价：本插件不会出现在「首选项 → 插件」的插件列表里（MusicBee 只列出带配置面板的插件），也不能在那里点「禁用」。要停用就把 `Plugins\mb_MusicYearbook.dll` 改名成 `.off`。
- 设置改从 `工具 → 听歌年鉴 - 设置…` 打开独立窗口（数据目录、记录门槛、曲库文件数、打开数据目录）。

## 目录

```
MusicYearbook\
├─ src\
│  ├─ MusicBeeInterface.cs   官方插件接口（勿改）
│  ├─ Plugin.cs              采样、菜单、落盘
│  └─ PlayRecord.cs          记录结构与 JSON 序列化
├─ report\
│  ├─ build_report.py        统计 + 注入模板（参数 2026 / all）
│  ├─ build_report.cmd       给插件调用的 shim（会去 python.txt 里找 Python）
│  ├─ template.html          中文报告模板（占位符 /*__DATA__*/{}）
│  └─ out\                   生成的 2026.html / all-years.html
├─ docs\数据字典.md           plays.jsonl 每个字段的含义与取舍
├─ dist\                     编译产物
└─ build.ps1                 编译 + 部署
```

## 编译与部署

```powershell
cd C:\Users\bark\CodeHub\MusicYearbook
.\build.ps1                 # 编译 + 部署到 Y:\PortableApps\MusicBee
.\build.ps1 -Build          # 只编译
```

部署会做三件事：DLL 拷到 `Plugins\`、报告脚本拷到 `AppData\MusicYearbook\report\`、必要时建目录。**装完要重启 MusicBee** 插件才会加载。

运行时数据（不进仓库）：

```
Y:\PortableApps\MusicBee\AppData\MusicYearbook\
├─ config.json      minPlaySeconds / libraryFiles 等
├─ plugin.log       运行日志，排查问题时先看这个
├─ heartbeat.json   当前播放进度快照
├─ 2026\plays.jsonl
└─ report\out\      报告输出
```

## 报告怎么生成

插件只负责调 `report\build_report.cmd <year|all>`，真正的统计在 Python 里做：读当年的 `plays.jsonl` → 算指标 → 把 JSON 塞进 `template.html` 的占位符 → 写 `out\<year>.html`。这样改版式不用重编 DLL，改 `template.html` 就行。

需要 Python 3（报告侧只用到标准库，装了 `opencc` 会顺带做简繁归一）。shim 默认用豆包沙箱里的 Python，你可以往 `report\python.txt` 里写自己的解释器路径覆盖。

## 与 MusicBeeWrapped 同时装会怎样

两个插件都会记录播放，互不干扰（数据目录不同）。确认新插件工作正常后，可以把 `Plugins\mb_MusicBeeWrapped.dll` 改名成 `.off` 关掉，避免重复写一遍数据。

## 路线图

- [x] 采集器：多字段、JSONL、便携目录、工具菜单
- [x] 报告管线：读 JSONL → 中文 HTML（复用 v1 版式）
- [ ] 报告 v2：把新增维度做成版面（完成度、场次、音质、随机/循环、四季、周末比）
- [ ] 历年报告：真正的「合订本」版式（每年一页 + 全期总览）
- [ ] 曲库回填：用 `Library_QueryFiles` 给旧记录补 durationMs / 标签
