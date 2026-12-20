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
| 工具菜单 | `工具 → 听歌年鉴 - 生成本年报告` / `听歌年鉴 - 生成历年报告`，点一下后台统计并自动用默认浏览器打开中文 HTML 报告 |
| 中文报告 | 单文件 HTML、离线可看、无外链，14 个区块（见下） |
| 首选项内嵌面板 | `首选项 → 插件 → 听歌年鉴` 里直接改记录门槛 / 曲库文件数，另可一键打开数据目录 |
| 工具菜单设置 | `工具 → 听歌年鉴 - 设置…` 也能弹出同样的独立设置窗口 |
| 快捷键 / 工具栏 | 另外注册了 `听歌年鉴：生成本年报告` / `生成历年报告` 两个命令，可在 `首选项 → 快捷键` 绑热键，也可在 `首选项 → 布局(1) → 工具列按钮 → 自定义布局...` 里拖成工具栏按钮 |
| 历史导入 | `tools\import_wrapped_xml.py` 把 Wrapped 的 XML 历史转成 JSONL（幂等，已导入 2026 年 3,396 条） |

## 报告 v2 有哪些维度

`report\build_report.py` 在 v1 之上补齐了这些（全部数据驱动，改版式只动 `template.html`）：

| 区块 | 数据来源 | 说明 |
| --- | --- | --- |
| 听歌年历热力图 | PlayedAt 按天聚合 | 12×31 格，深浅=当天播放量（非法日期用 -1 占位保证对齐） |
| 每月谁在唱 | 月份 × Artist | 每月 TOP1 歌手 + TOP3，全年歌手更替时间线 |
| 年度单曲 + 初遇表 | FileUrl + PlayedAt 分组 | TOP12 曲目的初遇日期/季节/陪伴天数/首次时间 |
| 深夜明细 | PlayedAt 小时 | 0–6 点归到前一晚，列出 TOP5 夜晚的逐首时间与歌名 |
| 一周情绪 | weekday | 周一到周日 7 张卡：播放数/小时/主导曲风/完成度 |
| 音乐年龄 | Year 加权 | 按播放时长加权平均发行年 → “你的音乐年龄” |
| 新发行占比 | Year == 报告年 | 今年追新还是怀旧 |
| 播放模式 | ListeningMode | 顺序 / 列表循环 / 单曲循环 归一后占比 |
| 完整率 / 跳过率 | PlayDuration vs Duration | 完整听完、切走各占多少 |
| 年度关键词 | 上述统计 | 规则生成标签：旧时光收藏家 / 夜行听众 / 晚八点档 / 整首派 / 快切手 / 单曲循环体质 … |
| 其它 | — | 年度歌手巅峰月、最猛一天、连续天数、最长一口气、上下半年对比、TOP20 |

## 已修复：工具菜单里看不到我们的菜单项

现象：`MB_AddMenuItem("Tools/听歌年鉴 - …")` 返回非 null、日志也写 `menu items added: True`，但
`工具` 菜单里只有 Wrapped 的两项，我们三项完全不出现（中文名、英文名都一样）。

根因：**菜单路径要用 MusicBee 内部的菜单 id `mnuTools`，不是显示名 `Tools`**，而且要在 `Initialise`
里注册（不是等 `PluginStartup` 通知）。参照 MusicBeeWrapped 的写法：`MB_AddMenuItem("mnuTools/…")`。
写成 `Tools/…` 时 MusicBee 会返回一个包装对象、但不把它挂进菜单，所以“看起来成功、实际不显示”。

真机验证（2026-12-20，MusicBee 3.7 / api 58）：`工具` 菜单出现 `听歌年鉴 - 生成本年报告` /
`生成历年报告` / `设置…` 三项；点第一项 → `plugin.log` 依次 `report start: 2026` →
`report(2026) exit=0 out=…（3396 次播放 / 216.1 小时 / 88 位歌手）` → `report opened: …2026.html`；
`首选项 → 快捷键` 搜索“听歌年鉴”能看到两个命令。


## 已修复：首选项插件页 / 设置窗口的空引用异常

现象：在 MusicBee **3.7.9796.33343P** 上打开「首选项 → 插件」页或关闭设置窗口时弹
`System.NullReferenceException`（栈：`#=z0_ypH2cyEw2qoSqR$Q==.#=zM2Uae4M=(IntPtr)`）。

根因：**`Configure` 的返回类型不对**。官方插件契约是 `bool Configure(IntPtr panelHandle)`，本插件早前实现成了
`void Configure(IntPtr)`。MusicBee 在我们的 `Configure` 返回后把返回值当 `bool` 用，`void` 返回的 `null`
直接被拿去判空 → 在 MusicBee 自己的混淆代码里抛 NRE。所以改面板高度、面板内容、插件名、关采样都没用，
因为崩的不是我们的代码。

修法：`Configure` 改为返回 `bool`（成功 `true`，异常 `false`），`SaveSettings` 保持 `void`（官方亦是 void）。

真机验证（2026-12-20）：

| 验证项 | 结果 |
| --- | --- |
| 首选项 → 插件页（`ConfigurationPanelHeight = 150` + 内嵌面板） | 正常打开，无弹窗 |
| 内嵌面板内容 | 数据目录、记录门槛、曲库文件数、打开数据目录，全部渲染正常 |
| 点「保存」 | `plugin.log` 记录 `settings saved`，`ErrorLog.dat` 无新异常 |
| 关闭首选项 | 正常退出，无异常 |

所以现在有两条设置入口：首选项里的内嵌面板，以及 `工具 → 听歌年鉴 - 设置…` 的独立窗口。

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

## 别人装了怎么用（零配置）

发布物就是**一个文件** `mb_MusicYearbook.dll`，丢进 `MusicBee\Plugins\`，重启 MusicBee 即可：

- **不用改任何配置**。数据目录按 DLL 所在位置自动推断（便携版 → `<安装目录>\AppData\MusicYearbook`），
  非便携版走 MusicBee 自己的 `Setting_GetPersistentStoragePath()`（一般是 `%AppData%\MusicBee\MusicYearbook`）。
- **报告脚本自带**。`build_report.py` / `template.html` / `build_report.cmd` 以嵌入资源的形式编译进 DLL，
  插件启动时解包到 `<数据根>\report`，版本号变了就重新解包；用户不需要手工拷脚本。
- **菜单、快捷键、工具栏**都不需要手工注册，装完 `工具 → 听歌年鉴 - …` 就在那里。
- **唯一的前置条件**：生成报告需要系统里有 Python 3，装法见下一节〈安装 Python〉。
  没装 Python 时插件**照样正常记录播放**，只是点“生成报告”会提示缺 Python。
- **可选配置**：`首选项 → 插件 → 听歌年鉴` 或 `工具 → 听歌年鉴 - 设置…`，能改“少于多少秒不算一次播放”（默认 5 秒）
  和“曲库文件数”（默认 0 = 不计覆盖率，只影响报告里的覆盖率数字）。
- 卸载：删 DLL，可选删 `<数据根>`。

首次点“生成报告”但还没听过歌时，会弹「今年还没有记录到播放」而不是报错（`build_report.py` 返回 9002）。

## 安装 Python（生成报告需要）

**插件分两半看**：记录播放是纯 C#，装了 DLL 就能用；**生成报告**用的是 Python 脚本，所以这台机器上要有 Python 3。
没有 Python 时插件不会崩，只是点“生成报告”会弹提示。装一次就行，之后升级插件不用重装。

### 方法一：winget（Win10 1809+ / Win11，最省事）

```powershell
winget install -e --id Python.Python.3.12
```

装完**新开**一个终端（让 PATH 生效）验证：

```powershell
py -3 --version          # 期望输出 Python 3.12.x
```

### 方法二：官网安装包（任何 Windows 版本）

1. 打开 <https://www.python.org/downloads/windows/>，下载最新的 **Windows installer (64-bit)**（3.10 及以上都行）。
2. 运行安装包，**第一屏底部务必勾上 `Add python.exe to PATH`**，再点 `Install Now`。
   这一步是最容易漏的：漏了就会“装了 Python 但插件说找不到”。
3. 新开终端验证 `py -3 --version` 或 `python --version`。

### 方法三：已经装了但插件找不到

插件按这个顺序找解释器：`py -3` → `python` → `python3` →
`%LOCALAPPDATA%\Programs\Python\Python3*\python.exe` → `%ProgramFiles%\Python3*\python.exe`。
都不匹配（比如装在 D 盘自定义目录、或是 Microsoft Store 版的别名）时，在下面这个文件里写一行完整路径即可：

```
<数据根>\report\python.txt
```

例如：

```
D:\Tools\Python312\python.exe
```

（`<数据根>` 就是设置窗口顶部显示的那行“数据目录”，便携版一般是 `<MusicBee 安装目录>\AppData\MusicYearbook`。）

### 说明

- 报告侧只用 Python 标准库，不装任何第三方包也能跑；装了 `opencc` 会额外做一次简繁归一（可选）。
- 不想装 Python 的话，需要把统计逻辑从 Python 改写成 C# 内置（约 700–900 行 + 手写 JSON 输出），
  这样发布物就彻底零依赖；目前还在路线图里，没有实现。


## 报告怎么生成

插件只负责调 `report\build_report.cmd <year|all>`，真正的统计在 Python 里做：读当年的 `plays.jsonl` → 算指标 → 把 JSON 塞进 `template.html` 的占位符 → 写 `out\<year>.html`。这样改版式不用重编 DLL，改 `template.html` 就行。

需要 Python 3（报告侧只用到标准库，装了 `opencc` 会顺带做简繁归一）。`build_report.cmd` 依次尝试
`py -3` → `python` → `python3` → 常见安装目录 → `report\python.txt` 里手写的解释器，都没有就以退出码 9001 结束，
插件会弹窗提示怎么装（见上一节）。
**注意 `.cmd` 必须是 CRLF 换行**，用 LF 保存会让 cmd 把行拆错。

## 导入 MusicBeeWrapped 的历史数据（可选、一次性、只对我这台机器有意义）

> 注意：这一步**不是插件运行时会做的事**。插件本身就是从零开始记录、只用 `plays.jsonl` 出报告；
> 这个脚本只是把「我从 Wrapped 换过来之前那几年它记的历史」搬进我们的 JSONL，属于迁移工具，别人不需要跑。

```powershell
py -3 tools\import_wrapped_xml.py --data-root "Y:\PortableApps\MusicBee\AppData\MusicYearbook" --dry-run
py -3 tools\import_wrapped_xml.py --data-root "Y:\PortableApps\MusicBee\AppData\MusicYearbook"
```

默认从 `%AppData%\MusicBee\Plugins\MusicBeeWrapped\<年>\play_history.xml` 读，按 `(playedAt, 文件名)` 去重，
另外把“同一文件开始时间相差 ≤5 秒”视为同一场播放再合并一次，所以可以反复执行（幂等）。
本机结果：XML 3,396 条 → 去重后 3,394 条，与插件自己采到的记录合并后 2026 年共 **3,396 条**，再跑 dry-run 显示“新增 0 条”。


## 与 MusicBeeWrapped 同时装会怎样

两个插件都会记录播放，互不干扰（数据目录不同）。确认新插件工作正常后，可以把 `Plugins\mb_MusicBeeWrapped.dll` 改名成 `.off` 关掉，避免重复写一遍数据。

## 路线图

- [x] 采集器：多字段、JSONL、便携目录、工具菜单
- [x] 报告管线：读 JSONL → 中文 HTML
- [x] 报告 v2：热力图、月度歌手、初遇/陪伴、深夜明细、周情绪、音乐年龄、新发行、播放模式、完整率、关键词
- [x] 一键生成：菜单/快捷键触发，后台跑 Python，自动用默认浏览器打开本地 html
- [ ] 历年报告：真正的「合订本」版式（每年一页 + 全期总览）
- [ ] 统计改用 C# 内置实现，彻底去掉 Python 依赖（当前报告依赖 Python 3）
- [ ] 曲库回填：用 `Library_QueryFiles` 给旧记录补 durationMs / 标签
- [ ] 音乐颜色 / 封面墙（需要读 APIC，用户暂缓）
