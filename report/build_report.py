# -*- coding: utf-8 -*-
"""
听歌年鉴 / MusicYearbook —— 报告生成器

用法：
    python build_report.py 2026      # 生成 2026 年报告
    python build_report.py all       # 生成历年合订报告

数据来源：<数据根>/<年份>/plays.jsonl（插件写入，一行一条播放记录）
输出：    <本脚本目录>/out/<year>.html 或 all-years.html
"""
import json
import os
import sys
import datetime as dt
from collections import Counter, defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
DATA_ROOT = os.path.dirname(HERE)          # report 的上一级就是数据根
OUT_DIR = os.path.join(HERE, 'out')

try:
    from opencc import OpenCC
    _cc = OpenCC('t2s')
    def conv(s):
        return _cc.convert(s or '')
except Exception:                           # 没装 opencc 也能跑，只是不做简繁归一
    def conv(s):
        return s or ''


# ---------------------------------------------------------------- 读取
def load(scope):
    """scope = 年份字符串 或 'all'"""
    rows = []
    if scope == 'all':
        dirs = [d for d in os.listdir(DATA_ROOT)
                if d.isdigit() and os.path.isdir(os.path.join(DATA_ROOT, d))]
    else:
        dirs = [scope]
    for d in sorted(dirs):
        p = os.path.join(DATA_ROOT, d, 'plays.jsonl')
        if not os.path.exists(p):
            continue
        with open(p, encoding='utf-8') as f:
            for line in f:
                line = line.strip()
                if not line:
                    continue
                try:
                    rows.append(json.loads(line))
                except Exception:
                    continue
    rows.sort(key=lambda r: r.get('playedAt', ''))
    return rows


def library_files():
    try:
        cfg = json.load(open(os.path.join(DATA_ROOT, 'config.json'), encoding='utf-8'))
        return int(cfg.get('libraryFiles') or 0)
    except Exception:
        return 0


# ---------------------------------------------------------------- 统计
def build_stats(rows, scope):
    if not rows:
        return None

    def parse(r):
        try:
            r['ts'] = dt.datetime.fromisoformat(r['playedAt'])
        except Exception:
            r['ts'] = dt.datetime(1970, 1, 1)
        r['dur'] = (r.get('listenedMs') or r.get('durationMs') or 0) / 1000.0
        r['A'] = conv((r.get('artist') or '未知歌手').strip())
        r['T'] = conv((r.get('title') or '').strip())
        r['MO'] = r['ts'].month
        return r

    rows = [parse(r) for r in rows]
    plays = len(rows)
    seconds = sum(r['dur'] for r in rows)
    hours = seconds / 3600.0

    artists = Counter(r['A'] for r in rows)
    ah = defaultdict(float)
    for r in rows:
        ah[r['A']] += r['dur'] / 3600.0
    tracks = Counter((r['A'], r['T']) for r in rows)
    albums = Counter((r.get('album') or '').split('/')[0].strip() for r in rows
                     if (r.get('album') or '').strip())
    days = sorted({r['ts'].date() for r in rows})

    tdur = {}
    for r in rows:
        tdur.setdefault((r['A'], r['T']), r.get('durationMs') or r['dur'] * 1000)

    def track_rows(n):
        out = []
        for (a, t), c in tracks.most_common(n):
            out.append({
                'artist': a, 'title': t, 'plays': c,
                'minutes': round(tdur[(a, t)] * c / 60000),
                'album': next((r.get('album') or '' for r in rows if r['A'] == a and r['T'] == t), ''),
            })
        return out

    def artist_rows(n):
        out = []
        for a, c in artists.most_common(n):
            tk = {t for (aa, t) in tracks if aa == a}
            out.append({'artist': a, 'plays': c, 'hours': round(ah[a], 1),
                        'tracks': len(tk), 'share': round(c / plays * 100, 1)})
        return out

    mon = Counter(r['MO'] for r in rows)
    monh = defaultdict(float)
    for r in rows:
        monh[r['MO']] += r['dur'] / 3600.0
    hour = Counter(r['ts'].hour for r in rows)
    wd = Counter(r['ts'].weekday() for r in rows)
    dayc = Counter(r['ts'].date() for r in rows)

    # 连续天数
    streak = best = 1
    best_end = days[0]
    prev = days[0]
    for d in days[1:]:
        streak = streak + 1 if (d - prev).days == 1 else 1
        if streak > best:
            best, best_end = streak, d
        prev = d
    best_start = best_end - dt.timedelta(days=best - 1)

    # 最长一口气（相邻曲目间隔 <= 15 分钟算同一场）
    best_sess = (0.0, rows[0]['ts'], 0)
    cs, cl, cn = rows[0]['ts'], rows[0]['dur'], 1
    for a, b in zip(rows, rows[1:]):
        if (b['ts'] - a['ts']).total_seconds() <= 900:
            cl += b['dur']
            cn += 1
        else:
            if cl > best_sess[0]:
                best_sess = (cl, cs, cn)
            cs, cl, cn = b['ts'], b['dur'], 1
    if cl > best_sess[0]:
        best_sess = (cl, cs, cn)

    sd = Counter((r['ts'].date(), r['A'], r['T']) for r in rows)
    best_day_repeat = max(sd.items(), key=lambda kv: kv[1])

    years = Counter(r.get('year') or '' for r in rows)
    decades = Counter((int(y) // 10 * 10) for y in years.elements()
                      if y.isdigit() and 1900 <= int(y) <= 2100)
    dated = [r for r in rows if (r.get('year') or '').isdigit()]
    newest = max(dated, key=lambda r: int(r['year'])) if dated else None
    oldest = min(dated, key=lambda r: int(r['year'])) if dated else None

    h1 = [r for r in rows if r['MO'] <= 7]
    h2 = [r for r in rows if r['MO'] >= 8]

    G = {'Mandopop': '华语流行', 'C-Pop': '华语流行', 'Pop': '流行', '流行歌曲': '华语流行',
         'Ballad': '抒情民谣', 'Blues': '蓝调/布鲁斯', 'Dance-Pop': '舞曲流行',
         'Alternative Pop': '另类流行', 'Contemporary R&B': '当代R&B', 'Rock': '摇滚'}
    gen = Counter((r.get('genre') or '').strip() for r in rows if (r.get('genre') or '').strip())
    gen2 = Counter()
    for k, v in gen.items():
        gen2[G.get(k, k)] += v

    def bucket(h):
        if h >= 23 or h < 6:
            return '深夜 23-6'
        if h < 9:
            return '清晨 6-9'
        if h < 12:
            return '上午 9-12'
        if h < 14:
            return '午间 12-14'
        if h < 18:
            return '下午 14-18'
        if h < 20:
            return '傍晚 18-20'
        return '夜晚 20-23'
    buckets = Counter(bucket(r['ts'].hour) for r in rows)

    # 新增维度（v0.2 采集能力带来的）
    completions = [r.get('completion') or 0 for r in rows]
    full = sum(1 for c in completions if c >= 0.9)
    skipped = sum(1 for c in completions if 0 < c < 0.3)
    modes = Counter(r.get('repeat') or 'None' for r in rows)
    fmts = Counter((r.get('format') or '未知').upper() for r in rows)
    sh = sum(1 for r in rows if r.get('shuffle'))
    seeks = sum(r.get('seekCount') or 0 for r in rows)
    vols = [r.get('volume') for r in rows if isinstance(r.get('volume'), int) and r['volume'] >= 0]

    # 每首歌第一次出现在哪一年（用于“新歌/新歌手”）
    first_seen_artist = {}
    for r in rows:
        first_seen_artist.setdefault(r['A'], r['ts'].date())

    lib_n = library_files()
    per_year = Counter(r['ts'].year for r in rows)

    return {
        'scope': scope,
        'year': scope if scope != 'all' else 'all',
        'plays': plays,
        'hours': round(hours, 1),
        'hours_int': int(hours),
        'minutes': int(hours * 60),
        'artists': len(artists),
        'tracks': len(tracks),
        'albums': len(albums),
        'days': len(days),
        'span_start': str(days[0]),
        'span_end': str(days[-1]),
        'span_days': (days[-1] - days[0]).days + 1,
        'first_play': str(rows[0]['ts']),
        'last_play': str(rows[-1]['ts']),
        'library_files': lib_n,
        'library_coverage': round(len(tracks) / lib_n * 100, 1) if lib_n else 0,
        'avg_len_min': round(seconds / 60 / plays, 2),
        'avg_plays_per_track': round(plays / len(tracks), 2),
        'avg_per_day': round(plays / len(days), 1),
        'avg_hours_per_day': round(hours / len(days), 2),
        'top_artists': artist_rows(12),
        'top_tracks': track_rows(20),
        'top_albums': [{'album': a, 'plays': c,
                        'artist': next((r['A'] for r in rows
                                        if (r.get('album') or '').split('/')[0].strip() == a), '')}
                       for a, c in albums.most_common(8)],
        'monthly': [{'m': m, 'plays': mon.get(m, 0), 'hours': round(monh.get(m, 0), 1)} for m in range(1, 13)],
        'hourly': [hour.get(h, 0) for h in range(24)],
        'weekday': [wd.get(i, 0) for i in range(7)],
        'day_buckets': dict(buckets),
        'genres': gen2.most_common(8),
        'decades': sorted(decades.items()),
        'oldest': {'title': oldest['T'], 'artist': oldest['A'], 'year': oldest['year']} if oldest else None,
        'newest': {'title': newest['T'], 'artist': newest['A'], 'year': newest['year']} if newest else None,
        'busiest': [{'date': str(d), 'plays': c} for d, c in dayc.most_common(5)],
        'streak': {'days': best, 'start': str(best_start), 'end': str(best_end)},
        'best_session': {'minutes': round(best_sess[0] / 60), 'start': str(best_sess[1]), 'tracks': best_sess[2]},
        'best_day_repeat': {'date': str(best_day_repeat[0][0]), 'artist': best_day_repeat[0][1],
                            'title': best_day_repeat[0][2], 'times': best_day_repeat[1]},
        'night_share': round(sum(hour.get(h, 0) for h in list(range(0, 6)) + [23]) / plays * 100, 1),
        'weekend_share': round((wd.get(5, 0) + wd.get(6, 0)) / plays * 100, 1),
        'h1': {'plays': len(h1), 'top': [{'artist': a, 'plays': c} for a, c in Counter(r['A'] for r in h1).most_common(6)]},
        'h2': {'plays': len(h2), 'top': [{'artist': a, 'plays': c} for a, c in Counter(r['A'] for r in h2).most_common(6)]},
        'unique_tracks_per_day': round(len(tracks) / len(days), 1),
        # —— v0.2 新维度 ——
        'completion': {
            'avg': round(sum(completions) / max(1, len(completions)) * 100, 1),
            'full_share': round(full / plays * 100, 1),
            'skip_share': round(skipped / plays * 100, 1),
        },
        'modes': {k: v for k, v in modes.items()},
        'formats': fmts.most_common(5),
        'shuffle_share': round(sh / plays * 100, 1),
        'avg_seeks': round(seeks / plays, 2),
        'avg_volume': round(sum(vols) / len(vols)) if vols else None,
        'per_year': [{'year': y, 'plays': c} for y, c in sorted(per_year.items())],
        'new_artists': len(first_seen_artist),
    }


def main():
    scope = (sys.argv[1] if len(sys.argv) > 1 else str(dt.date.today().year)).strip().lower()
    rows = load(scope)
    if not rows:
        print('[MusicYearbook] 没有找到数据：' + scope + ' 的 plays.jsonl 为空或不存在')
        return 1

    stats = build_stats(rows, scope)
    tpl_path = os.path.join(HERE, 'template.html')
    tpl = open(tpl_path, encoding='utf-8').read()
    html = tpl.replace('/*__DATA__*/{}', json.dumps(stats, ensure_ascii=False))
    if '/*__DATA__*/' in html:
        print('[MusicYearbook] 模板占位符替换失败')
        return 2

    os.makedirs(OUT_DIR, exist_ok=True)
    name = 'all-years.html' if scope == 'all' else scope + '.html'
    dst = os.path.join(OUT_DIR, name)
    open(dst, 'w', encoding='utf-8').write(html)
    print('[MusicYearbook] %s → %s（%s 次播放 / %s 小时 / %s 位歌手）'
          % (scope, dst, stats['plays'], stats['hours'], stats['artists']))
    json.dump(stats, open(os.path.join(OUT_DIR, name.replace('.html', '.json')), 'w', encoding='utf-8'),
              ensure_ascii=False, indent=1)
    return 0


if __name__ == '__main__':
    sys.exit(main())
