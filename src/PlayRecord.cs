using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MusicBeePlugin
{
    /// <summary>一次播放的完整记录。字段只增不改，旧记录缺的字段按 null 处理。</summary>
    internal sealed class PlayRecord
    {
        // —— 时间 ——
        public DateTime StartedAt;
        public DateTime EndedAt;
        public string EndReason = "";
        public string SessionId = "";
        public string PlayId = "";        // 一次播放的唯一 id，用于“5 秒预写 → 曲末回填”定位同一行

        // —— 曲目标识 ——
        public string File = "";
        public string Title = "";
        public string Artist = "";
        public string AlbumArtist = "";
        public string Album = "";
        public string Genre = "";
        public string Year = "";
        public string Composer = "";
        public string Lyricist = "";
        public string Mood = "";
        public string Occasion = "";
        public string Bpm = "";
        public string TrackNo = "";
        public string DiscNo = "";

        // —— 时长与行为 ——
        public long DurationMs;
        public long WallMs;          // 墙钟播放时长（只在 Playing 时累加，= 原版的“经过时间 - 暂停”）
        public long ListenedMs;      // 有效时长：min(WallMs, 曲长)，与原版 PlayDuration 对齐
        public long PositionMs;      // 播放位置增量累加（我们多采的：真实走带了多少）
        public long PausedMs;
        public int StartPosMs;
        public int EndPosMs;
        public int SeekCount;
        public int MaxPosMs;

        // —— 记录状态 ——
        public bool Provisional;     // true = 播满 5 秒先落的临时记录，曲末会被回填
        public bool Skipped;         // true = 播了 5~30 秒就切走，算“切走”不算一次播放
        public bool Crashed;         // true = 上次异常退出留下的残缺记录
        public bool Prewritten;      // 只是运行期标记：这一首是否已经预写过（不写进 JSON）

        public PlayRecord Clone()
        {
            return (PlayRecord)MemberwiseClone();
        }

        // —— 音频属性 ——
        public string Format = "";
        public string Bitrate = "";
        public string SampleRate = "";
        public string Channels = "";
        public string FileSize = "";

        // —— 曲库属性 ——
        public string Rating = "";
        public string PlayCount = "";
        public string SkipCount = "";

        // —— 播放环境 ——
        public bool Shuffle;
        public string Repeat = "";
        public int Volume = -1;

        public double Completion
        {
            get { return DurationMs > 0 ? Math.Round((double)ListenedMs / DurationMs, 4) : 0; }
        }

        public string ToJson()
        {
            var sb = new StringBuilder(1024);
            sb.Append('{');
            Str(sb, "schema", "1");
            Str(sb, "playedAt", Iso(StartedAt));
            Str(sb, "endedAt", Iso(EndedAt));
            Str(sb, "endReason", EndReason);
            Str(sb, "sessionId", SessionId);
            Str(sb, "playId", PlayId);
            Str(sb, "file", File);
            Str(sb, "title", Title);
            Str(sb, "artist", Artist);
            Str(sb, "albumArtist", AlbumArtist);
            Str(sb, "album", Album);
            Str(sb, "genre", Genre);
            Str(sb, "year", Year);
            Str(sb, "composer", Composer);
            Str(sb, "lyricist", Lyricist);
            Str(sb, "mood", Mood);
            Str(sb, "occasion", Occasion);
            Str(sb, "bpm", Bpm);
            Str(sb, "trackNo", TrackNo);
            Str(sb, "discNo", DiscNo);
            Num(sb, "durationMs", DurationMs);
            Num(sb, "wallMs", WallMs);
            Num(sb, "listenedMs", ListenedMs);
            Num(sb, "positionMs", PositionMs);
            Num(sb, "completion", Completion);
            Num(sb, "pausedMs", PausedMs);
            Num(sb, "startPosMs", StartPosMs);
            Num(sb, "endPosMs", EndPosMs);
            Num(sb, "seekCount", SeekCount);
            Str(sb, "format", Format);
            Str(sb, "bitrate", Bitrate);
            Str(sb, "sampleRate", SampleRate);
            Str(sb, "channels", Channels);
            Str(sb, "fileSize", FileSize);
            Str(sb, "rating", Rating);
            Str(sb, "playCount", PlayCount);
            Str(sb, "skipCount", SkipCount);
            sb.Append("\"shuffle\":").Append(Shuffle ? "true" : "false").Append(',');
            Str(sb, "repeat", Repeat);
            Num(sb, "volume", Volume);
            sb.Append("\"provisional\":").Append(Provisional ? "true" : "false").Append(',');
            sb.Append("\"skipped\":").Append(Skipped ? "true" : "false").Append(',');
            sb.Append("\"crashed\":").Append(Crashed ? "true" : "false").Append(',');
            // 去掉末尾逗号
            sb.Length -= 1;
            sb.Append('}');
            return sb.ToString();
        }

        private static void Str(StringBuilder sb, string k, string v)
        {
            sb.Append('"').Append(k).Append("\":").Append(Quote(v)).Append(',');
        }

        private static void Num(StringBuilder sb, string k, double v)
        {
            sb.Append('"').Append(k).Append("\":").Append(v.ToString("0.####", CultureInfo.InvariantCulture)).Append(',');
        }

        private static string Iso(DateTime t)
        {
            return t.ToString("yyyy-MM-dd'T'HH:mm:ss.fffK", CultureInfo.InvariantCulture);
        }

        internal static string Quote(string s)
        {
            if (string.IsNullOrEmpty(s)) return "\"\"";
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
