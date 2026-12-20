using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace MusicBeePlugin
{
    /// <summary>
    /// 听歌年鉴 / MusicYearbook
    /// 目标：① 数据存在便携版安装目录 ② 纯 JSON 存储 ③ 尽量多收有用字段 ④ 菜单生成本年 / 历年中文报告
    /// </summary>
    public partial class Plugin
    {
        private MusicBeeApiInterface _api;
        private readonly PluginInfo _about = new PluginInfo();

        private const string AppName = "MusicYearbook";
        // 与原版 MusicBeeWrapped 对齐：播满 30 秒才算一次播放
        private const int DefaultMinPlayMs = 30000;
        // 5 秒预写：播满 5 秒先落一条临时记录，曲末回填时长；防止 MusicBee 崩溃时丢掉正在播的歌
        private const int PrewriteMs = 5000;
        private const int TickMs = 1000;
        // 排查用开关：false 时完全不采样（不调用任何 MusicBee API）
        private const bool SamplingEnabled = true;
        private const int SeekThresholdMs = 2500;      // 位置跳变超过这个值算一次拖动
        private const int SessionGapMinutes = 30;     // 间隔超过 30 分钟算新的一场
        private const int ConfigVersion = 2;          // v2：门槛 30 秒 + 5 秒预写

        private System.Threading.Timer _sampler;
        private readonly object _lock = new object();

        private string _dataRoot;
        private string _logPath;
        private int _minPlayMs = DefaultMinPlayMs;
        private int _libraryFiles;

        private NumericUpDown _panelMinSec;
        private NumericUpDown _panelLibraryFiles;

        // 当前播放状态
        private PlayRecord _cur;
        private int _lastPos;
        private DateTime _lastFlush = DateTime.MinValue;
        private string _sessionId = "";
        private DateTime _sessionLast = DateTime.MinValue;

        private ToolStripItem _menuYear;
        private ToolStripItem _menuAll;
        private ToolStripItem _menuCfg;
        private bool _menuAdded;

        // ===================== 生命周期 =====================
        public PluginInfo Initialise(IntPtr apiInterfacePtr)
        {
            _api = new MusicBeeApiInterface();
            _api.Initialise(apiInterfacePtr);

            _about.PluginInfoVersion = PluginInfoVersion;
            _about.Type = PluginType.General;
            // 注意：Type 不能随便改（Service 类型下 MusicBee 不会加载 mb_*.dll 的一般插件行为）
            _about.Name = "听歌年鉴 (MusicYearbook)";
            _about.Description = "记录每一次播放（可离线、可回溯），并在工具菜单生成中文年度 / 历年听歌报告。数据保存在便携版安装目录的 AppData\\MusicYearbook。";
            _about.Author = "bark";
            _about.TargetApplication = "MusicBee";
            _about.VersionMajor = 0;
            _about.VersionMinor = 4;
            _about.Revision = 0;
            _about.MinInterfaceVersion = MinInterfaceVersion;
            _about.MinApiRevision = MinApiRevision;
            _about.ReceiveNotifications = ReceiveNotificationFlags.StartupOnly | ReceiveNotificationFlags.PlayerEvents;
            // 内嵌配置面板高度（MusicBee 会据此在“首选项 → 插件”里给我们一块区域）。
            // 早前的 NullReferenceException 根因是 Configure 返回类型写成了 void，
            // 不是面板高度，所以这里保持 150，正常显示内嵌设置面板。
            _about.ConfigurationPanelHeight = 150;

            try
            {
                _dataRoot = ResolveDataRoot();
                Directory.CreateDirectory(_dataRoot);
                _logPath = Path.Combine(_dataRoot, "plugin.log");
                EnsureConfig();
                EnsureReportAssets();
                FinalizeStaleProvisional();
                Log("loaded · musicbee " + _api.MusicBeeVersion + " · api " + _api.ApiRevision + " · data=" + _dataRoot);
                // 定时器不在这里创建：Initialise 不保证在 MusicBee 的 UI 线程上执行，
                // 在这里 new 出来的 WinForms Timer 不会 tick。改到 PluginStartup 通知里启动
                // （那个通知是 UI 线程发出来的），见 EnsureTimer()。
            }
            catch (Exception ex) { Log("init error: " + ex); }

            // 关键：菜单要在 Initialise 里注册（等日志就绪后再做，保证日志顺序可读），
            // 路径必须用 MusicBee 内部的 "mnuTools"；写成 "Tools/..." 时 MB_AddMenuItem
            // 会返回一个对象但不会挂到菜单上（官方示例和 MusicBee Wrapped 都用 mnuTools）。
            AddMenuItems();

            return _about;
        }

        // MusicBee 只按名字找“一个” ReceiveNotification 方法，而且它内部是按
        //   ReceiveNotification(string sourceFileUrl, NotificationType type)
        // 这套（原版用的就是它）来调用的。之前我们同时声明了
        // (NotificationType source, object parameter) 那套，MusicBee 绑到了错误的一个，
        // 结果真实事件类型被塞进了第二个参数、第一个参数一律给 0（日志里表现为
        // “notify 0 PluginStartup · param=PlayingTracksChanged”）。
        // 所以这里只保留 string + type 这一套，并做一次防御：万一类型又从 parameter 里来，也认。
        public void ReceiveNotification(string sourceFileUrl, NotificationType type)
        {
            try { HandleNotification(type, sourceFileUrl); }
            catch (Exception ex) { Log("notify error: " + ex); }
        }

        private void HandleNotification(NotificationType source, string url)
        {
            switch (source)
            {
                case NotificationType.PluginStartup:
                case NotificationType.MusicBeeStarted:
                    Log("notify " + source);
                    EnsureTimer();
                    AddMenuItems();
                    break;
                case NotificationType.TrackChanging:
                    FlushCurrent("trackChanging");
                    break;
                case NotificationType.TrackChanged:
                    _lastPos = 0;
                    // 事件驱动换歌：比轮询早最多 1 秒发现，快速连切时不会把整首漏掉
                    OnTrackChangedEvent();
                    break;
                case NotificationType.PlayStateChanged:
                    OnPlayStateChangedEvent();
                    break;
                // 其余事件（队列变化 7/35/36、歌单、标签、音量…）跟听歌记录无关，直接忽略，
                // 免得日志被刷满。
            }
        }

        // 注意：MusicBee 期望 Configure 返回 bool（官方接口签名是 bool Configure(IntPtr)）。
        // 之前写成 void，MusicBee 反射调用后拿返回值当 bool 用 → 抛 NullReferenceException。
        public bool Configure(IntPtr panelHandle)
        {
            try
            {
                Log("configure called · handle=" + panelHandle);
                if (panelHandle == IntPtr.Zero)
                {
                    ShowSettingsDialog();
                    return true;
                }
                Panel host = Panel.FromHandle(panelHandle) as Panel;
                if (host == null) { Log("configure: host not a Panel"); return false; }
                if (host.Controls.Count == 0) BuildConfigPanel(host);
                return true;
            }
            catch (Exception ex) { Log("configure error: " + ex); return false; }
        }

        private void BuildConfigPanel(Panel host)
        {
            // 自动布局，不写绝对坐标（MusicBee 偏好页宽度会随字体/DPI 变化）。
            var table = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 4,
                Padding = new Padding(4, 2, 4, 2)
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            for (int i = 0; i < 4; i++) table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lblRoot = new Label
            {
                Text = "数据目录：" + _dataRoot,
                AutoSize = true,
                Anchor = AnchorStyles.Left
            };
            table.Controls.Add(lblRoot, 0, 0);
            table.SetColumnSpan(lblRoot, 3);

            var lblSec = new Label { Text = "听满多少秒才算一次播放：", AutoSize = true, Anchor = AnchorStyles.Left };
            var numSec = new NumericUpDown
            {
                Minimum = 0,
                Maximum = 300,
                Value = Math.Max(0, Math.Min(300, _minPlayMs / 1000)),
                Width = 64,
                Anchor = AnchorStyles.Left
            };
            var lblSecUnit = new Label { Text = "秒（默认 30，与原版一致）", AutoSize = true, Anchor = AnchorStyles.Left };
            table.Controls.Add(lblSec, 0, 1);
            table.Controls.Add(numSec, 1, 1);
            table.Controls.Add(lblSecUnit, 2, 1);

            var lblLib = new Label { Text = "曲库文件数（算覆盖率用）：", AutoSize = true, Anchor = AnchorStyles.Left };
            var numLib = new NumericUpDown
            {
                Minimum = 0,
                Maximum = 999999,
                Value = Math.Max(0, Math.Min(999999, _libraryFiles)),
                Width = 80,
                Anchor = AnchorStyles.Left
            };
            var lblLibHint = new Label { Text = "0 = 不统计", AutoSize = true, Anchor = AnchorStyles.Left };
            table.Controls.Add(lblLib, 0, 2);
            table.Controls.Add(numLib, 1, 2);
            table.Controls.Add(lblLibHint, 2, 2);

            var btnOpen = new Button { Text = "打开数据目录", AutoSize = true, Anchor = AnchorStyles.Left };
            btnOpen.Click += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _dataRoot + "\"") { UseShellExecute = true }); }
                catch (Exception ex) { Log("open dir error: " + ex.Message); }
            };
            table.Controls.Add(btnOpen, 0, 3);
            table.SetColumnSpan(btnOpen, 2);

            host.Controls.Add(table);

            // 面板里的控件改动要等 MusicBee 调 SaveSettings 才生效，这里保持一致：
            host.Disposed += (s, e) => { };
            _panelMinSec = numSec;
            _panelLibraryFiles = numLib;
            Log("config panel built · host=" + host.Width + "x" + host.Height);
        }

        public void SaveSettings()
        {
            try
            {
                int sec = _panelMinSec != null ? (int)_panelMinSec.Value : _minPlayMs / 1000;
                int lib = _panelLibraryFiles != null ? (int)_panelLibraryFiles.Value : _libraryFiles;
                _minPlayMs = sec * 1000;
                SaveConfig(sec, lib);
                Log("settings saved: minPlaySeconds=" + sec + " libraryFiles=" + lib);
            }
            catch (Exception ex) { Log("save settings error: " + ex); }
        }

        private void SaveConfig(int minSec, int libraryFiles)
        {
            _libraryFiles = libraryFiles;
            WriteLine(Path.Combine(_dataRoot, "config.json"),
                "{\n" +
                "  \"configVersion\": " + ConfigVersion + ",\n" +
                "  \"minPlaySeconds\": " + minSec + ",\n" +
                "  \"pollIntervalMs\": " + TickMs + ",\n" +
                "  \"sessionGapMinutes\": " + SessionGapMinutes + ",\n" +
                "  \"libraryFiles\": " + libraryFiles + ",\n" +
                "  \"comment\": \"minPlaySeconds：听满多少秒才算一次播放（默认 30，与原版一致；5~30 秒切走的记为 skipped 低权重记录）；libraryFiles：曲库文件数，用于算曲库覆盖率，0 表示不统计\"\n" +
                "}");
        }
        public void Uninstall() { }

        public void Close(PluginCloseReason reason)
        {
            try
            {
                FlushCurrent("close:" + reason);
                if (_sampler != null) { _sampler.Dispose(); }
                Log("closed: " + reason);
            }
            catch { }
        }

        // ===================== 菜单 =====================
        private void AddMenuItems()
        {
            if (_menuAdded) return;
            try
            {
                _menuYear = _api.MB_AddMenuItem("mnuTools/听歌年鉴 - 生成本年报告", "", (s, e) => OpenReport(false));
                _menuAll = _api.MB_AddMenuItem("mnuTools/听歌年鉴 - 生成历年报告", "", (s, e) => OpenReport(true));
                _menuCfg = _api.MB_AddMenuItem("mnuTools/听歌年鉴 - 设置…", "", (s, e) => ShowSettingsDialog());
                _menuAdded = _menuYear != null;
                Log("menu items added: " + _menuAdded);
            }
            catch (Exception ex) { Log("menu error: " + ex.Message); }

            // 注册成 MusicBee 命令：可在「首选项 → 快捷键」绑定热键，
            // 也可在「配置工具栏」里拖到主工具栏，变成一个一键生成报告的按钮。
            try
            {
                _api.MB_RegisterCommand("听歌年鉴：生成本年报告", (s, e) => OpenReport(false));
                _api.MB_RegisterCommand("听歌年鉴：生成历年报告", (s, e) => OpenReport(true));
                Log("commands registered");
            }
            catch (Exception ex) { Log("register command error: " + ex.Message); }
        }

        private void ShowSettingsDialog()
        {
            try
            {
                using (var f = new Form())
                {
                    f.Text = "听歌年鉴 · 设置";
                    f.FormBorderStyle = FormBorderStyle.FixedDialog;
                    f.StartPosition = FormStartPosition.CenterScreen;
                    f.MaximizeBox = false;
                    f.MinimizeBox = false;
                    f.ClientSize = new Size(460, 210);
                    f.Font = SystemFonts.MessageBoxFont;

                    var lblRoot = new Label
                    {
                        Text = "数据目录：" + _dataRoot,
                        AutoSize = false,
                        Bounds = new Rectangle(16, 16, 428, 34)
                    };
                    var lblSec = new Label { Text = "听满多少秒才算一次播放：", AutoSize = true, Location = new Point(16, 62) };
                    var numSec = new NumericUpDown
                    {
                        Bounds = new Rectangle(200, 58, 72, 24),
                        Minimum = 0,
                        Maximum = 300,
                        Value = Math.Max(0, Math.Min(300, _minPlayMs / 1000))
                    };
                    var lblSecUnit = new Label { Text = "秒（默认 30，5~30 秒切走只记“切走率”）", AutoSize = true, Location = new Point(280, 62) };

                    var lblLib = new Label { Text = "曲库文件数（算覆盖率用）：", AutoSize = true, Location = new Point(16, 96) };
                    var numLib = new NumericUpDown
                    {
                        Bounds = new Rectangle(200, 92, 84, 24),
                        Minimum = 0,
                        Maximum = 999999,
                        Value = Math.Max(0, Math.Min(999999, _libraryFiles))
                    };
                    var lblLibHint = new Label { Text = "0 = 不统计", AutoSize = true, Location = new Point(292, 96) };

                    var btnOpen = new Button { Text = "打开数据目录", Bounds = new Rectangle(16, 160, 110, 30) };
                    btnOpen.Click += (s, e) =>
                    {
                        try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _dataRoot + "\"") { UseShellExecute = true }); }
                        catch (Exception ex) { Log("open dir error: " + ex.Message); }
                    };
                    var btnOk = new Button { Text = "确定", Bounds = new Rectangle(266, 160, 84, 30), DialogResult = DialogResult.OK };
                    var btnCancel = new Button { Text = "取消", Bounds = new Rectangle(360, 160, 84, 30), DialogResult = DialogResult.Cancel };

                    f.Controls.AddRange(new Control[] { lblRoot, lblSec, numSec, lblSecUnit, lblLib, numLib, lblLibHint, btnOpen, btnOk, btnCancel });
                    f.AcceptButton = btnOk;
                    f.CancelButton = btnCancel;

                    Log("settings dialog opening");
                    if (f.ShowDialog() == DialogResult.OK)
                    {
                        _minPlayMs = (int)numSec.Value * 1000;
                        SaveConfig((int)numSec.Value, (int)numLib.Value);
                        Log("settings saved from dialog: minPlaySeconds=" + numSec.Value + " libraryFiles=" + numLib.Value);
                    }
                }
            }
            catch (Exception ex) { Log("settings dialog error: " + ex); }
        }

        private void OpenReport(bool allYears)
        {
            string arg = allYears ? "all" : DateTime.Now.Year.ToString();
            try
            {
                string shim = Path.Combine(_dataRoot, "report", "build_report.cmd");
                if (!File.Exists(shim)) EnsureReportAssets();
                if (!File.Exists(shim))
                {
                    MessageBox.Show("报告脚本缺失，且无法从插件里解包：\n" + shim,
                                    "听歌年鉴", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                Log("report start: " + arg);

                // 后台生成，不阻塞 MusicBee 界面；生成完再打开浏览器
                var th = new Thread(() =>
                {
                    try
                    {
                        var psi = new ProcessStartInfo
                        {
                            FileName = shim,
                            Arguments = arg,
                            WorkingDirectory = Path.Combine(_dataRoot, "report"),
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true,
                            StandardOutputEncoding = Encoding.UTF8,
                            StandardErrorEncoding = Encoding.UTF8
                        };
                        string outText, errText;
                        int code;
                        using (var p = Process.Start(psi))
                        {
                            outText = p.StandardOutput.ReadToEnd();
                            errText = p.StandardError.ReadToEnd();
                            p.WaitForExit(180000);
                            code = p.ExitCode;
                            Log("report(" + arg + ") exit=" + code +
                                (string.IsNullOrEmpty(outText) ? "" : " out=" + outText.Trim()) +
                                (string.IsNullOrEmpty(errText) ? "" : " err=" + errText.Trim()));
                        }

                        if (code == 9001)
                        {
                            MessageBox.Show(
                                "没找到 Python 3，报告需要它来统计。\n\n" +
                                "装好 Python 3（python.org，安装时勾选 “Add python to PATH”）后重试即可；\n" +
                                "已经装在其他位置的话，把解释器的完整路径写进：\n" +
                                Path.Combine(_dataRoot, "report", "python.txt"),
                                "听歌年鉴 · 缺少 Python", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }

                        if (code == 9002)
                        {
                            MessageBox.Show(
                                allYears
                                    ? "还没有记录到任何播放。\n\n先去听几首歌，再来生成年鉴吧。"
                                    : "今年还没有记录到播放。\n\n听完几首再来，或者改成生成历年报告看看以前的记录。",
                                "听歌年鉴 · 暂无数据", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            return;
                        }

                        string html = Path.Combine(_dataRoot, "report", "out",
                                                   allYears ? "all-years.html" : (arg + ".html"));
                        if (File.Exists(html))
                        {
                            Process.Start(new ProcessStartInfo(html) { UseShellExecute = true });
                            Log("report opened: " + html);
                        }
                        else
                        {
                            MessageBox.Show("报告没有生成出来，详情见：\n" + _logPath,
                                            "听歌年鉴", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log("report thread error: " + ex);
                        MessageBox.Show("生成报告失败：" + ex.Message, "听歌年鉴");
                    }
                });
                th.IsBackground = true;
                th.SetApartmentState(ApartmentState.STA);
                th.Start();
            }
            catch (Exception ex)
            {
                Log("open report error: " + ex);
                MessageBox.Show("生成报告失败：" + ex.Message, "听歌年鉴");
            }
        }

        // ===================== 采样 =====================
        private void Tick(object state)
        {
            if (!Monitor.TryEnter(_lock)) return;
            try
            {
                string url = _api.NowPlaying_GetFileUrl();
                _tickCount++;
                if (_tickCount % 1200 == 0)   // 每 20 分钟记一次心跳，够判断采样还活着
                    Log("alive · tick=" + _tickCount + " · url=" + (string.IsNullOrEmpty(url) ? "(empty)" : "set"));
                if (string.IsNullOrEmpty(url))
                {
                    if (_cur != null) FlushCurrent("noTrack");
                    return;
                }

                PlayState st = _api.Player_GetPlayState();
                int pos = _api.Player_GetPosition();

                if (_cur == null || !string.Equals(url, _cur.File, StringComparison.OrdinalIgnoreCase))
                {
                    if (_cur != null) FlushCurrent("trackChange");
                    BeginTrack(url, pos);
                    return;
                }

                int delta = pos - _lastPos;
                if (delta < -SeekThresholdMs)
                {
                    // 位置大幅回退：单曲循环或手动重开 → 收尾上一遍，计为新的一次
                    FlushCurrent("replay");
                    BeginTrack(url, pos);
                    return;
                }

                if (st == PlayState.Playing)
                {
                    // 恢复播放：结算刚才那段暂停（事件没送到时这里也能兜住）
                    if (_pauseAt != DateTime.MinValue)
                    {
                        _cur.PausedMs += (long)(DateTime.Now - _pauseAt).TotalMilliseconds;
                        _pauseAt = DateTime.MinValue;
                        Log("resume · pausedMs=" + _cur.PausedMs);
                    }
                    // 墙钟时长只在真正播放时累加，暂停时间单独记 → 等价于原版的“经过时间 - 暂停”
                    _cur.WallMs += TickMs;
                    if (delta > SeekThresholdMs) { _cur.SeekCount++; _cur.PositionMs += TickMs; }
                    else if (delta > 0) _cur.PositionMs += delta;
                }
                else if (st == PlayState.Paused)
                {
                    if (_pauseAt == DateTime.MinValue)
                    {
                        _pauseAt = DateTime.Now;
                        Log("pause · " + _cur.Artist + " - " + _cur.Title);
                    }
                }

                if (pos > _cur.MaxPosMs) _cur.MaxPosMs = pos;
                _cur.EndPosMs = pos;
                _lastPos = pos;

                // 5 秒预写（原版的 FiveSecondRule）：先把这一首落盘，曲末再回填时长
                if (!_cur.Prewritten && EffectiveMs(_cur) >= PrewriteMs) WriteProvisional(_cur);
            }
            catch (Exception ex) { Log("tick error: " + ex.Message); }
            finally { Monitor.Exit(_lock); }
        }

        private DateTime _pauseAt = DateTime.MinValue;

        // 事件驱动：换歌。轮询里也有同样的检测（1 秒一次），这里先到先得，谁先处理谁收尾。
        private void OnTrackChangedEvent()
        {
            if (!Monitor.TryEnter(_lock)) return;
            try
            {
                string url = "";
                try { url = _api.NowPlaying_GetFileUrl(); } catch { }
                if (string.IsNullOrEmpty(url))
                {
                    if (_cur != null) FlushCurrent("trackChanged:empty");
                    return;
                }
                if (_cur == null || !string.Equals(url, _cur.File, StringComparison.OrdinalIgnoreCase))
                {
                    if (_cur != null) FlushCurrent("trackChanged");
                    int pos = 0;
                    try { pos = _api.Player_GetPosition(); } catch { }
                    BeginTrack(url, pos);
                }
            }
            catch (Exception ex) { Log("trackChanged event error: " + ex.Message); }
            finally { Monitor.Exit(_lock); }
        }

        // 事件驱动：播放状态。暂停时长按精确时间戳算，停止立即收尾。
        private void OnPlayStateChangedEvent()
        {
            if (!Monitor.TryEnter(_lock)) return;
            try
            {
                PlayState st;
                try { st = _api.Player_GetPlayState(); }
                catch { return; }

                if (_cur == null) return;
                if (st == PlayState.Paused)
                {
                    if (_pauseAt == DateTime.MinValue) _pauseAt = DateTime.Now;
                }
                else if (st == PlayState.Playing)
                {
                    if (_pauseAt != DateTime.MinValue)
                    {
                        _cur.PausedMs += (long)(DateTime.Now - _pauseAt).TotalMilliseconds;
                        _pauseAt = DateTime.MinValue;
                    }
                }
                else if (st == PlayState.Stopped)
                {
                    FlushCurrent("stopped");
                }
            }
            catch (Exception ex) { Log("playState event error: " + ex.Message); }
            finally { Monitor.Exit(_lock); }
        }

        // 采样用线程池定时器（System.Threading.Timer）：不依赖 UI 线程的消息循环。
        // 之前的 WinForms Timer 即便在 PluginStartup 通知里创建，实测仍然不 tick
        // （那个通知不一定跑在 UI 线程上），所以换掉。
        private void EnsureTimer()
        {
            if (_sampler != null) return;
            try
            {
                _sampler = new System.Threading.Timer(new TimerCallback(Tick), null, 1000, TickMs);
                Log("sampler started · threadpool timer · interval=" + TickMs + "ms · sampling=" + SamplingEnabled);
            }
            catch (Exception ex) { Log("timer error: " + ex.Message); }
        }

        private int _tickCount;

        // 有效时长 = 墙钟播放时长，按曲长截断（原版 CapPlayDuration 的口径）
        private static long EffectiveMs(PlayRecord r)
        {
            long cap = r.DurationMs > 0 ? r.DurationMs : 3600000L;
            long ms = r.WallMs;
            return ms < 0 ? 0 : (ms > cap ? cap : ms);
        }

        private string PlaysFile(PlayRecord r)
        {
            return Path.Combine(_dataRoot, r.StartedAt.Year.ToString(), "plays.jsonl");
        }

        // 播满 5 秒先追加一条 provisional 记录；曲末 FlushCurrent 会按 playId 把这行改成正式记录
        private void WriteProvisional(PlayRecord r)
        {
            try
            {
                r.Prewritten = true;
                var snap = r.Clone();
                snap.ListenedMs = EffectiveMs(r);
                snap.Provisional = true;
                snap.EndedAt = DateTime.Now;
                snap.EndReason = "provisional";
                string file = PlaysFile(snap);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.AppendAllText(file, snap.ToJson() + "\n", new UTF8Encoding(false));
                Log("provisional " + snap.ListenedMs / 1000 + "s  " + snap.Artist + " - " + snap.Title);
            }
            catch (Exception ex) { Log("provisional error: " + ex.Message); }
        }

        // 只重写命中的那一行，其余行原样保留（JSONL 追加写的安全边界不动）
        private static bool TryRewriteLine(string file, string playId, string json)
        {
            try
            {
                if (!File.Exists(file)) return false;
                string key = "\"playId\":\"" + playId + "\"";
                string[] lines = File.ReadAllLines(file, Encoding.UTF8);
                bool hit = false;
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    if (lines[i].IndexOf(key, StringComparison.Ordinal) >= 0) { lines[i] = json; hit = true; break; }
                }
                if (!hit) return false;
                string tmp = file + ".tmp";
                File.WriteAllText(tmp, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
                File.Copy(tmp, file, true);
                try { File.Delete(tmp); } catch { }
                return true;
            }
            catch { return false; }
        }

        // 启动时收拾上次崩溃留下的 provisional 记录：标成 crashed，避免它被当成一次正常播放
        private void FinalizeStaleProvisional()
        {
            try
            {
                int fixedCount = 0;
                foreach (string dir in Directory.GetDirectories(_dataRoot))
                {
                    string name = Path.GetFileName(dir);
                    int y;
                    if (!int.TryParse(name, out y)) continue;
                    string file = Path.Combine(dir, "plays.jsonl");
                    if (!File.Exists(file)) continue;

                    string[] lines = File.ReadAllLines(file, Encoding.UTF8);
                    bool changed = false;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (lines[i].IndexOf("\"provisional\":true", StringComparison.Ordinal) >= 0)
                        {
                            lines[i] = lines[i].Replace("\"provisional\":true", "\"provisional\":false,\"crashed\":true");
                            changed = true;
                            fixedCount++;
                        }
                    }
                    if (!changed) continue;
                    string tmp = file + ".tmp";
                    File.WriteAllText(tmp, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
                    File.Copy(tmp, file, true);
                    try { File.Delete(tmp); } catch { }
                }
                if (fixedCount > 0) Log("stale provisional records fixed: " + fixedCount);
            }
            catch (Exception ex) { Log("provisional cleanup error: " + ex.Message); }
        }

        private void BeginTrack(string url, int pos)
        {
            DateTime now = DateTime.Now;
            if ((now - _sessionLast).TotalMinutes > SessionGapMinutes || string.IsNullOrEmpty(_sessionId))
            {
                _sessionId = now.ToString("yyyyMMddHHmmss");
            }
            _sessionLast = now;

            var r = new PlayRecord
            {
                StartedAt = now,
                SessionId = _sessionId,
                PlayId = now.ToString("yyyyMMddHHmmssfff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                File = url,
                StartPosMs = pos,
                EndPosMs = pos,
                MaxPosMs = pos
            };
            ReadMeta(r, url);
            r.Shuffle = SafeBool(() => _api.Player_GetShuffle());
            r.Repeat = SafeString(() => _api.Player_GetRepeat().ToString());
            r.Volume = SafeInt(() => (int)Math.Round(_api.Player_GetVolume() * 100f));

            _cur = r;
            _lastPos = pos;
            _pauseAt = DateTime.MinValue;
        }

        private void FlushCurrent(string reason)
        {
            try
            {
                if (_cur == null) return;
                PlayRecord r = _cur;
                _cur = null;
                r.EndedAt = DateTime.Now;
                r.EndReason = reason;
                if (_pauseAt != DateTime.MinValue)
                {
                    r.PausedMs += (long)(r.EndedAt - _pauseAt).TotalMilliseconds;
                    _pauseAt = DateTime.MinValue;
                }
                r.ListenedMs = EffectiveMs(r);
                r.Provisional = false;

                // 与原版一致：不足 5 秒直接丢弃；5~30 秒记成“切走”（skipped），不计入播放次数
                if (r.ListenedMs < PrewriteMs)
                {
                    if (r.ListenedMs > 0) Log("skip " + r.ListenedMs + "ms  " + r.Artist + " - " + r.Title);
                    return;
                }
                if (r.ListenedMs < _minPlayMs) r.Skipped = true;

                string file = PlaysFile(r);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                string json = r.ToJson();

                // 已经预写过的，回填那一行；否则追加
                if (!(r.Prewritten && TryRewriteLine(file, r.PlayId, json)))
                    File.AppendAllText(file, json + "\n", new UTF8Encoding(false));

                Log((r.Skipped ? "quick-skip " : "record ") + r.ListenedMs / 1000 + "s  " +
                    r.Artist + " - " + r.Title + "  (" + reason + ")");
            }
            catch (Exception ex) { Log("flush error: " + ex.Message); }
        }

        // ===================== 元数据 =====================
        private void ReadMeta(PlayRecord r, string url)
        {
            Func<MetaDataType, string> tag = f =>
            {
                try { return _api.Library_GetFileTag(url, f) ?? ""; } catch { return ""; }
            };
            Func<FilePropertyType, string> prop = f =>
            {
                string v = "";
                try { v = _api.Library_GetFileProperty(url, f) ?? ""; } catch { }
                if (string.IsNullOrEmpty(v)) { try { v = _api.NowPlaying_GetFileProperty(f) ?? ""; } catch { } }
                return v;
            };

            r.Title = tag(MetaDataType.TrackTitle);
            r.Artist = tag(MetaDataType.Artist);
            r.AlbumArtist = tag(MetaDataType.AlbumArtist);
            r.Album = tag(MetaDataType.Album);
            r.Genre = tag(MetaDataType.Genre);
            r.Year = tag(MetaDataType.Year);
            r.Composer = tag(MetaDataType.Composer);
            r.Lyricist = tag(MetaDataType.Lyricist);
            r.Mood = tag(MetaDataType.Mood);
            r.Occasion = tag(MetaDataType.Occasion);
            r.Bpm = tag(MetaDataType.BeatsPerMin);
            r.TrackNo = tag(MetaDataType.TrackNo);
            r.DiscNo = tag(MetaDataType.DiscNo);
            r.Rating = tag(MetaDataType.Rating);

            long dur = 0;
            // 原版用的是 NowPlaying_GetDuration()（当前曲目时长，毫秒）。
            // Library_GetFileProperty(Duration) 在部分曲库/格式下返回空串，所以优先取 API，
            // 拿不到再退回文件属性，最后用文件后缀兜底格式。
            try { dur = _api.NowPlaying_GetDuration(); } catch { }
            if (dur <= 0) long.TryParse(prop(FilePropertyType.Duration), out dur);
            r.DurationMs = dur;

            r.Format = prop(FilePropertyType.Format);
            if (string.IsNullOrEmpty(r.Format))
            {
                try { r.Format = Path.GetExtension(url).TrimStart('.').ToUpperInvariant(); } catch { }
            }
            r.Bitrate = prop(FilePropertyType.Bitrate);
            r.SampleRate = prop(FilePropertyType.SampleRate);
            r.Channels = prop(FilePropertyType.Channels);
            r.FileSize = prop(FilePropertyType.Size);
            r.PlayCount = prop(FilePropertyType.PlayCount);
            r.SkipCount = prop(FilePropertyType.SkipCount);
        }

        // ===================== 路径与工具 =====================
        private string ResolveDataRoot()
        {
            try
            {
                string dllDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                string installDir = Path.GetDirectoryName(dllDir);
                string portable = Path.Combine(installDir, "AppData");
                if (Directory.Exists(portable)) return Path.Combine(portable, AppName);
            }
            catch { }

            string persistent = "";
            try { persistent = _api.Setting_GetPersistentStoragePath(); } catch { }
            if (string.IsNullOrEmpty(persistent))
                persistent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MusicBee");
            return Path.Combine(persistent, AppName);
        }

        private void EnsureConfig()
        {
            string cfg = Path.Combine(_dataRoot, "config.json");
            if (!File.Exists(cfg))
            {
                SaveConfig(DefaultMinPlayMs / 1000, 0);
            }
            try
            {
                string txt = File.ReadAllText(cfg);
                Match m = Regex.Match(txt, "\"minPlaySeconds\"\\s*:\\s*(\\d+)");
                if (m.Success) _minPlayMs = int.Parse(m.Groups[1].Value) * 1000;
                Match m2 = Regex.Match(txt, "\"libraryFiles\"\\s*:\\s*(\\d+)");
                if (m2.Success) _libraryFiles = int.Parse(m2.Groups[1].Value);
                Match m3 = Regex.Match(txt, "\"configVersion\"\\s*:\\s*(\\d+)");
                int ver = m3.Success ? int.Parse(m3.Groups[1].Value) : 1;

                // 迁移：v1 的默认门槛是 5 秒，v2 起与原版对齐成 30 秒。
                // 只有当用户没改过（仍是 5 秒）时才自动抬到 30，改过的不动。
                if (ver < 2)
                {
                    if (_minPlayMs <= 5000) _minPlayMs = DefaultMinPlayMs;
                    SaveConfig(_minPlayMs / 1000, _libraryFiles);
                    Log("config migrated to v2 · minPlaySeconds=" + (_minPlayMs / 1000));
                }
            }
            catch { }
        }

        // 报告脚本（Python + 模板 + cmd）编译进 DLL，首次运行自动解包到 <数据根>\report。
        // 这样别人装插件只需要一个 mb_MusicYearbook.dll，不用再手工拷脚本。
        private const string ReportAssetsVersion = "6";

        private void EnsureReportAssets()
        {
            try
            {
                string dir = Path.Combine(_dataRoot, "report");
                string stamp = Path.Combine(dir, ".assets_version");
                string cur = File.Exists(stamp) ? File.ReadAllText(stamp).Trim() : "";
                if (cur == ReportAssetsVersion &&
                    File.Exists(Path.Combine(dir, "build_report.py")) &&
                    File.Exists(Path.Combine(dir, "template.html")) &&
                    File.Exists(Path.Combine(dir, "build_report.cmd")))
                    return;

                Directory.CreateDirectory(Path.Combine(dir, "out"));
                ExtractResource("MusicYearbook.build_report.py", Path.Combine(dir, "build_report.py"));
                ExtractResource("MusicYearbook.template.html", Path.Combine(dir, "template.html"));
                ExtractResource("MusicYearbook.build_report.cmd", Path.Combine(dir, "build_report.cmd"));
                WriteLine(stamp, ReportAssetsVersion);
                Log("report assets unpacked · version " + ReportAssetsVersion);
            }
            catch (Exception ex) { Log("report assets error: " + ex.Message); }
        }

        private static void ExtractResource(string name, string target)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(name))
            {
                if (s == null) return;
                using (var fs = new FileStream(target, FileMode.Create, FileAccess.Write))
                    s.CopyTo(fs);
            }
        }

        private static void WriteLine(string path, string text)
        {
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        private static bool SafeBool(Func<bool> f) { try { return f(); } catch { return false; } }
        private static int SafeInt(Func<int> f) { try { return f(); } catch { return -1; } }
        private static string SafeString(Func<string> f) { try { return f() ?? ""; } catch { return ""; } }

        private void Log(string msg)
        {
            try
            {
                if (string.IsNullOrEmpty(_dataRoot)) return;
                Directory.CreateDirectory(_dataRoot);
                File.AppendAllText(_logPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + "\n",
                    new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
