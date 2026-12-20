using System;
using System.Diagnostics;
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
        private const int DefaultMinPlayMs = 5000;
        private const int TickMs = 1000;
        private const int SeekThresholdMs = 2500;      // 位置跳变超过这个值算一次拖动
        private const int SessionGapMinutes = 30;     // 间隔超过 30 分钟算新的一场

        private System.Threading.Timer _timer;
        private readonly object _lock = new object();

        private string _dataRoot;
        private string _logPath;
        private int _minPlayMs = DefaultMinPlayMs;

        // 当前播放状态
        private PlayRecord _cur;
        private int _lastPos;
        private DateTime _lastFlush = DateTime.MinValue;
        private string _sessionId = "";
        private DateTime _sessionLast = DateTime.MinValue;

        private ToolStripItem _menuYear;
        private ToolStripItem _menuAll;
        private bool _menuAdded;

        // ===================== 生命周期 =====================
        public PluginInfo Initialise(IntPtr apiInterfacePtr)
        {
            _api = new MusicBeeApiInterface();
            _api.Initialise(apiInterfacePtr);

            _about.PluginInfoVersion = PluginInfoVersion;
            _about.Type = PluginType.General;
            _about.Name = "听歌年鉴 (MusicYearbook)";
            _about.Description = "记录每一次播放（可离线、可回溯），并在工具菜单生成中文年度 / 历年听歌报告。数据保存在便携版安装目录的 AppData\\MusicYearbook。";
            _about.Author = "bark";
            _about.TargetApplication = "";
            _about.VersionMajor = 0;
            _about.VersionMinor = 2;
            _about.Revision = 0;
            _about.MinInterfaceVersion = MinInterfaceVersion;
            _about.MinApiRevision = MinApiRevision;
            _about.ReceiveNotifications = ReceiveNotificationFlags.StartupOnly | ReceiveNotificationFlags.PlayerEvents;
            _about.ConfigurationPanelHeight = 0;

            try
            {
                _dataRoot = ResolveDataRoot();
                Directory.CreateDirectory(_dataRoot);
                _logPath = Path.Combine(_dataRoot, "plugin.log");
                EnsureConfig();
                Log("loaded · musicbee " + _api.MusicBeeVersion + " · api " + _api.ApiRevision + " · data=" + _dataRoot);
                _timer = new System.Threading.Timer(Tick, null, TickMs, TickMs);
            }
            catch (Exception ex) { Log("init error: " + ex); }

            return _about;
        }

        public void ReceiveNotification(NotificationType source, object parameter)
        {
            try
            {
                switch (source)
                {
                    case NotificationType.PluginStartup:
                    case NotificationType.MusicBeeStarted:
                        AddMenuItems();
                        break;
                    case NotificationType.TrackChanging:
                        FlushCurrent("trackChanging");
                        break;
                    case NotificationType.TrackChanged:
                        _lastPos = 0;
                        break;
                }
            }
            catch (Exception ex) { Log("notify error: " + ex.Message); }
        }

        public void Configure(IntPtr panelHandle) { }
        public void SaveSettings() { }
        public void Uninstall() { }

        public void Close(PluginCloseReason reason)
        {
            try
            {
                FlushCurrent("close:" + reason);
                if (_timer != null) _timer.Dispose();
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
                _menuYear = _api.MB_AddMenuItem("Tools/听歌年鉴 - 本年报告", "", (s, e) => OpenReport(false));
                _menuAll = _api.MB_AddMenuItem("Tools/听歌年鉴 - 历年报告", "", (s, e) => OpenReport(true));
                _menuAdded = _menuYear != null;
                Log("menu items added: " + _menuAdded);
            }
            catch (Exception ex) { Log("menu error: " + ex.Message); }
        }

        private void OpenReport(bool allYears)
        {
            try
            {
                string shim = Path.Combine(_dataRoot, "report", "build_report.cmd");
                if (!File.Exists(shim))
                {
                    MessageBox.Show("未找到报告生成脚本：\n" + shim +
                                    "\n\n请先运行项目里的 build.ps1 部署 report 目录。",
                                    "听歌年鉴", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                string arg = allYears ? "all" : DateTime.Now.Year.ToString();
                var psi = new ProcessStartInfo
                {
                    FileName = shim,
                    Arguments = arg,
                    WorkingDirectory = Path.Combine(_dataRoot, "report"),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    string err = p.StandardError.ReadToEnd();
                    p.WaitForExit(60000);
                    Log("report(" + arg + ") exit=" + p.ExitCode + (string.IsNullOrEmpty(err) ? "" : " err=" + err));
                }

                string html = Path.Combine(_dataRoot, "report", "out", allYears ? "all-years.html" : (arg + ".html"));
                if (File.Exists(html)) Process.Start(new ProcessStartInfo(html) { UseShellExecute = true });
                else
                    MessageBox.Show("报告未生成，详情见 " + Path.Combine(_dataRoot, "plugin.log"),
                                    "听歌年鉴", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
                    if (delta > SeekThresholdMs) { _cur.SeekCount++; _cur.ListenedMs += TickMs; }
                    else if (delta > 0) _cur.ListenedMs += delta;
                }
                else if (st == PlayState.Paused)
                {
                    _cur.PausedMs += TickMs;
                }

                if (pos > _cur.MaxPosMs) _cur.MaxPosMs = pos;
                _cur.EndPosMs = pos;
                _lastPos = pos;

                // 定期把长曲目的进度落盘，避免异常退出丢整首
                if (_cur.ListenedMs - _lastFlushListened > 120000) PersistHeartbeat();
            }
            catch (Exception ex) { Log("tick error: " + ex.Message); }
            finally { Monitor.Exit(_lock); }
        }

        private long _lastFlushListened;

        private void PersistHeartbeat()
        {
            try
            {
                _lastFlushListened = _cur.ListenedMs;
                WriteLine(Path.Combine(_dataRoot, "heartbeat.json"),
                    "{\"file\":" + PlayRecord.Quote(_cur.File) +
                    ",\"title\":" + PlayRecord.Quote(_cur.Title) +
                    ",\"listenedMs\":" + _cur.ListenedMs +
                    ",\"updatedAt\":" + PlayRecord.Quote(DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ssK")) + "}");
            }
            catch { }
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
            _lastFlushListened = 0;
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

                if (r.ListenedMs < _minPlayMs)
                {
                    Log("skip " + r.ListenedMs + "ms  " + r.Artist + " - " + r.Title);
                    return;
                }

                string dir = Path.Combine(_dataRoot, r.StartedAt.Year.ToString());
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "plays.jsonl"), r.ToJson() + "\n", new UTF8Encoding(false));
                Log("record " + r.ListenedMs / 1000 + "s  " + r.Artist + " - " + r.Title + "  (" + reason + ")");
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

            long dur;
            long.TryParse(prop(FilePropertyType.Duration), out dur);
            r.DurationMs = dur;

            r.Format = prop(FilePropertyType.Format);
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
                WriteLine(cfg,
                    "{\n" +
                    "  \"minPlaySeconds\": 5,\n" +
                    "  \"pollIntervalMs\": 1000,\n" +
                    "  \"sessionGapMinutes\": 30,\n" +
                    "  \"libraryFiles\": 0,\n" +
                    "  \"comment\": \"minPlaySeconds：听完多少秒才算一次播放（改后需重启 MusicBee）；libraryFiles：曲库文件数，用于算曲库覆盖率，0 表示不统计\"\n" +
                    "}");
            }
            try
            {
                string txt = File.ReadAllText(cfg);
                Match m = Regex.Match(txt, "\"minPlaySeconds\"\\s*:\\s*(\\d+)");
                if (m.Success) _minPlayMs = int.Parse(m.Groups[1].Value) * 1000;
            }
            catch { }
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
