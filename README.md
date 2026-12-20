# 听歌年鉴 / MusicYearbook

> 给 [MusicBee](https://getmusicbee.com/) 用的中文年度听歌报告插件：**把每一次播放都记下来，年底点一下，生成一份属于你的中文听歌年鉴。**

本项目是在开源项目 [MusicBeeWrapped](https://github.com/nielsjsc/MusicBeeWrapped)（MIT，作者 Niels Christoffersen）的基础与产品形态上重做的中文版。**代码由豆包（AI）在原项目基础上编写**，你可以随意 fork、修改、自己加维度——报告模板和统计脚本都是纯文本，改起来没有门槛。

---

## 为什么要写这个

原版 MusicBeeWrapped 很好用，但它是面向英语用户写的：界面、报告、菜单全是英文，数据结构是 XML，数据存在 `%AppData%`，对便携版用户不友好。我自己是中文用户 + 便携版用户，想要的其实是这么几件事：

1. **中文报告**。年度总结这种东西，读起来得有代入感，“你今年听了 216 小时”比 “You listened for 216.1 hours” 舒服太多。
2. **数据跟着 MusicBee 走**。便携版放在移动硬盘或 U 盘里，换台电脑插上就能用，数据不该留在 C 盘。
3. **数据别丢、别坏**。原版用 XML 全量写，一处坏了整份读不出来；改成一行一条的 JSONL，坏一行不影响其他。
4. **维度尽量多**。年度总结一年只看一次，等发现“缺数据”时已经补不回来了。所以宁可在记录时多存字段。
5. **一键出报告**。工具菜单点一下，后台算完自动打开网页。

---

## 相比原项目新增了什么

| 方面 | MusicBeeWrapped | 本项目 |
| --- | --- | --- |
| 语言 | 英文界面 + 英文报告 | 全中文（菜单、设置、报告） |
| 数据位置 | `%AppData%\MusicBee\Plugins\MusicBeeWrapped` | 便携版 → `<安装目录>\AppData\MusicYearbook`；非便携版走 MusicBee 持久化目录 |
| 存储格式 | XML（全量重写） | 每年一个 `plays.jsonl`，一行一条，追加写，跨年自动开新文件；崩溃最多丢最后一行，不会毁掉整年 |
| 记录逻辑 | 30 秒门槛 + 5 秒预写 | 完全照搬（门槛、预写、时长截断、`playedAt` 都对齐），多记 5~30 秒切走的低权重记录 |
| 采集字段 | 基础播放信息 | 追加作词/作曲/情绪/BPM/评分、音质（格式/码率/采样率）、行为（实际听了几秒、完成度、暂停/拖动次数）、环境（随机/循环/音量）、场次 sessionId |
| 报告维度 | 年度歌手/单曲/专辑等基础页 | 见下表，14 个区块 |
| 生成方式 | 生成 HTML 并在内置浏览器打开 | 工具菜单 / 快捷键 / 工具栏按钮触发，后台统计后**用默认浏览器打开本地 html** |
| 历史迁移 | — | 附带 `tools/import_wrapped_xml.py`，可把原版 XML 历史幂等导入本插件 |

### 报告里的维度

| 区块 | 说明 |
| --- | --- |
| 年度数字 | 播放次数 / 总时长 / 歌手数 / 曲目数 |
| 年度歌手 | TOP 歌手 + 占全年比例 + 横跨曲目数 + 巅峰月份 |
| 每月谁在唱 | 12 个月的 TOP1 歌手与 TOP3，画出全年歌手更替时间线 |
| 年度单曲 + 初遇表 | TOP 曲目、播放次数，以及每首歌**第一次听的日期/季节**和**陪伴了多少天** |
| 年度专辑 / TOP20 | 专辑与曲目榜单 |
| 听歌年历 | 12×31 热力图，一格一天，深浅=当天播放量；配月度柱状图 |
| 音乐生物钟 | 24 小时分布 + **深夜明细**（0–6 点归到前一晚，列出具体是哪天几点听了哪首） |
| 一周情绪 | 周一到周日 7 张卡：播放量 / 时长 / 主导曲风 / 完成度 |
| 年代 & 音乐年龄 | 各年代占比、按发行年加权算出的“音乐年龄”、今年新发行歌曲占比、曲风分布 |
| 播放行为 | 播放模式（顺序/列表循环/单曲循环）、完整听完率、切走率 |
| 年度纪录 | 最猛一天、连续听歌天数、最长一口气 |
| 上下半年对比 | 两个半年的口味变化 |
| 年度关键词 | 按统计规则生成的人格标签（旧时光收藏家 / 夜行听众 / 晚八点档 / 整首派 / 快切手 / 单曲循环体质 …） |

---

## 安装

1. 关闭 MusicBee。
2. 把 `mb_MusicYearbook.dll` 放进 MusicBee 的 `Plugins\` 目录。
   - 便携版：`<MusicBee 安装目录>\Plugins\`
   - 安装版：一般在 `C:\Program Files (x86)\MusicBee\Plugins\`（或你自选的安装目录）
3. 启动 MusicBee。

装完就能用，**不需要任何配置**：数据目录自动推断，报告脚本内嵌在 DLL 里、首次启动自动解包，菜单和快捷键也会自动注册。

确认装好了：`工具` 菜单里有 `听歌年鉴 - 生成本年报告 / 生成历年报告 / 设置…` 三项。

## 安装 Python（生成报告需要）

**记录播放是纯 C#，不需要 Python；只有“生成报告”这一步需要 Python 3。**
没装 Python 时插件不会崩，只是点“生成报告”会弹窗提醒你去装。

### 方法一：winget（Win10 1809+ / Win11，最省事）

```powershell
winget install -e --id Python.Python.3.12
```

装完**新开一个终端**（让 PATH 生效）验证：

```powershell
py -3 --version          # 期望输出 Python 3.12.x
```

### 方法二：官网安装包（任何 Windows 版本）

1. 打开 <https://www.python.org/downloads/windows/>，下载最新的 **Windows installer (64-bit)**（3.10 及以上都行）。
2. 运行安装包，**第一屏底部务必勾上 `Add python.exe to PATH`**，再点 `Install Now`。
   这一步是最容易漏的：漏了就会“明明装了 Python，插件却说找不到”。
3. 新开终端验证 `py -3 --version` 或 `python --version`。

### 方法三：已经装了，但插件说找不到

插件按这个顺序找解释器：`py -3` → `python` → `python3` →
`%LOCALAPPDATA%\Programs\Python\Python3*\python.exe` → `%ProgramFiles%\Python3*\python.exe`。

都不匹配（装在 D 盘自定义目录、或 Microsoft Store 版别名）时，在下面这个文件里写一行完整路径即可，插件会优先用它：

```
<数据根>\report\python.txt
```

例如：

```
D:\Tools\Python312\python.exe
```

`<数据根>` 就是设置窗口顶部显示的那行“数据目录”，便携版一般是 `<MusicBee 安装目录>\AppData\MusicYearbook`。

> 报告侧只用 Python 标准库，不用 `pip install` 任何东西。装了 `opencc` 会额外做一次简繁归一（可选，不影响运行）。

---

## 使用

### 生成报告

- `工具 → 听歌年鉴 - 生成本年报告`：统计当年数据，生成 `<数据根>\report\out\<年份>.html` 并用默认浏览器打开。
- `工具 → 听歌年鉴 - 生成历年报告`：把各年合起来出一份 `all-years.html`。
- 想更顺手：`首选项 → 快捷键` 搜“听歌年鉴”可绑热键；`首选项 → 布局(1) → 工具列按钮 → 自定义布局...` 可把命令拖成工具栏按钮。

生成是后台线程做的，不卡 MusicBee 界面；失败会弹窗并指向日志 `<数据根>\plugin.log`。

### 设置

两个入口，内容一样：

- `首选项 → 插件 → 听歌年鉴`（内嵌面板）
- `工具 → 听歌年鉴 - 设置…`（独立窗口）

可改项：

| 项 | 默认 | 说明 |
| --- | --- | --- |
| 听满多少秒才算一次播放 | 30 秒 | 与原版一致。5~30 秒就切走的会记成 `skipped: true` 的低权重记录，不计入播放次数，只用于算“切走率” |
| 曲库文件数 | 0 | 只用于报告里的“曲库覆盖率”，0 = 不统计 |

### 记录逻辑（与原版 MusicBeeWrapped 对齐）

- **播满 5 秒先落一条**（`provisional: true`）：万一 MusicBee 崩溃，已经写进文件了；曲末把这一行回填成正式记录（按 `playId` 定位，只重写那一行）。
- **播满 30 秒才算一次播放**；不足 5 秒直接丢弃。
- **5~30 秒切走**：记成 `skipped: true`，报告里不计播放次数、不计时长，只进“切走率”。
- **时长** = 真正播放的时间（暂停不计），并按曲长截断，口径同原版 `PlayDuration`。
- **`playedAt` 是开始播放的时间**，顺手多记一个 `endedAt`。
- 一次播放 = 一条记录，**带上完整的文件路径**：同一首歌如果在两个文件夹里各有一份，会记成两条独立记录，报告里的“单曲榜”按「歌手 - 歌名」合并展示。
- 磁盘上历史记录不会被自动清理：你在库里删掉某个文件后，之前听过的记录还在，报告也照旧统计（文件路径会变成一个失效路径，仅此而已）。

### 数据在哪

```
<数据根>\
├─ config.json      设置（minPlaySeconds / libraryFiles）
├─ plugin.log       运行日志，出问题先看这个
├─ 2026\plays.jsonl 当年播放记录，一行一条
└─ report\
   ├─ build_report.py / template.html / build_report.cmd   报告脚本（从 DLL 自动解包，可自行修改）
   └─ out\         生成的 html 与同名 json
```

想让报告更好看，直接改 `report\template.html`；想加维度，改 `report\build_report.py`（里面有完整注释）。改完记得把 `report\.assets_version` 删掉并重启 MusicBee 之前先备份——或者干脆改了就不再升级插件。

**所有数据只存在你本地，插件不联网、不上传任何东西。**

### 从 MusicBeeWrapped 迁移历史（可选）

如果你之前用过原版想保留历史：

```powershell
py -3 tools\import_wrapped_xml.py --data-root "<你的数据根>" --dry-run   # 先看会导入多少
py -3 tools\import_wrapped_xml.py --data-root "<你的数据根>"
```

默认从 `%AppData%\MusicBee\Plugins\MusicBeeWrapped\<年份>\play_history.xml` 读；按 `(播放时间, 文件)` 去重，并把“同一文件开始时间相差 ≤5 秒”合并为一次播放，所以可以反复执行。

---

## 开发

### 目录

```
MusicYearbook\
├─ src\
│  ├─ MusicBeeInterface.cs   官方插件接口（勿改）
│  ├─ Plugin.cs              采样、菜单、设置面板、生成报告
│  └─ PlayRecord.cs          记录结构与 JSON 序列化
├─ report\
│  ├─ build_report.py        统计 + 注入模板（参数：年份 或 all）
│  ├─ build_report.cmd       给插件调用的 shim（找 Python、报错误码）
│  └─ template.html          报告模板（占位符 /*__DATA__*/{}）
├─ tools\import_wrapped_xml.py
├─ docs\数据字典.md           plays.jsonl 每个字段的含义
├─ dist\                     编译产物（不进版本库）
└─ build.ps1                 编译 + 部署（内嵌报告脚本）
```

### 编译

只用 .NET Framework 自带的 `csc`，不需要 Visual Studio：

```powershell
.\build.ps1 -Build      # 只编译出 dist\mb_MusicYearbook.dll
.\build.ps1             # 编译 + 部署到 -MusicBeeDir 指定的目录（默认 Y:\PortableApps\MusicBee）
```

`build.ps1` 会把 `report\` 下三个脚本作为**嵌入资源**打进 DLL，插件启动时解包到 `<数据根>\report`，版本号（`Plugin.cs` 里的 `ReportAssetsVersion`）变了才重新解包。改了报告脚本记得把这个版本号 +1。

### 踩过的两个坑（给后来者省时间）

1. **插件菜单不显示**：`MB_AddMenuItem` 的路径要用 MusicBee 内部菜单 id `mnuTools`，写 `Tools/xxx` 会返回一个对象但不挂进菜单；而且要在 `Initialise` 里注册，别等 `PluginStartup` 通知。
2. **打开“首选项 → 插件”就报 NullReferenceException**：契约是 `bool Configure(IntPtr panelHandle)`，写成 `void Configure(IntPtr)` 时 MusicBee 拿 `void` 的返回当 bool 用，直接在自己内部炸掉。改回 `bool` 即可。
3. `build_report.cmd` 必须是 **CRLF** 换行，用 LF 保存会被 cmd 拆错行报 `'6' 不是内部或外部命令`。

---

## 已知限制

- 生成报告依赖本机 Python 3（记录播放不需要）。彻底去依赖需要把统计改成 C# 内建，在路线图里。
- 只统计 MusicBee 正在播放的内容；手机、其他播放器不算。
- 曲目身份用文件 URL 判定，挪动歌曲文件路径会被当成新歌。
- 封面相关维度（音乐颜色、封面墙）暂未实现。

## 路线图

- [x] 采集器：多字段、JSONL、便携目录、工具菜单
- [x] 报告 v2：热力图、月度歌手、初遇/陪伴、深夜明细、周情绪、音乐年龄、播放模式、完整率、关键词
- [x] 一键生成：菜单/快捷键/工具栏触发，后台统计并自动打开本地 html
- [x] 开箱即用：报告脚本内嵌 DLL、Python 自动探测
- [ ] 统计改用 C# 内建，彻底去掉 Python 依赖
- [ ] 历年报告做成真正的「合订本」版式（每年一页 + 全期总览）
- [ ] 曲库回填：给早期记录补 durationMs / 标签
- [ ] 音乐颜色 / 封面墙（读 APIC 取封面平均色）

## 致谢与许可

- 产品形态与灵感来自 [MusicBeeWrapped](https://github.com/nielsjsc/MusicBeeWrapped)，作者 Niels Christoffersen，MIT 许可。
- 本项目代码由豆包（AI）在上述项目基础上编写，同样以 MIT 许可发布，详见 [LICENSE](LICENSE)。
- 欢迎 fork、提 issue、自己改着玩。改坏了也没关系，删掉 `<数据根>` 重来就是。
