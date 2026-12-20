# -*- coding: utf-8 -*-
"""
听歌年鉴 / MusicYearbook —— 报告生成器（v2）

用法：
    python build_report.py 2026          # 生成 2026 年报告
    python build_report.py all           # 生成历年合订报告
    python build_report.py 2026 --open   # 生成后直接用默认浏览器打开

数据来源：<数据根>/<年份>/plays.jsonl（插件写入，一行一条播放记录）
输出：    <数据根>/report/out/<year>.html（同时写同名 .json 便于排查）
"""
import json
import os
import sys
import datetime as dt
from collections import Counter, defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
DATA_ROOT = os.path.dirname(HERE)          # report 目录的上一级就是数据根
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


MODE_MAP = {
    'Sequential': '顺序播放', 'Repeat': '列表循环', 'Repeat All': '列表循环',
    'Repeat One': '单曲循环', 'RepeatOne': '单曲循环',
    'Shuffle': '随机播放', 'Auto DJ': '自动 DJ', 'Now Playing List': '即点即播',
}
GENRE_MAP = {
    'Mandopop': '华语流行', 'C-Pop': '华语流行', 'Pop': '流行', '流行歌曲': '华语流行',
    'Ballad': '抒情民谣', 'Blues': '蓝调', 'Dance-Pop': '舞曲流行',
    'Alternative Pop': '另类流行', 'Contemporary R&B': '当代 R&B', 'R&B': 'R&B',
    'Rock': '摇滚', 'Folk': '民谣', 'Hip-Hop': '嘻哈', 'Rap': '说唱',
    'Electronic': '电子', 'Jazz': '爵士', 'Cantopop': '粤语流行', 'Soundtrack': '原声',
}
CN_MONTH = ['一月', '二月', '三月', '四月', '五月', '六月',
            '七月', '八月', '九月', '十月', '十一月', '十二月']
CN_WD = ['周一', '周二', '周三', '周四', '周五', '周六', '周日']
CN_SEASON = {1: '寒冬', 2: '寒冬', 3: '初春', 4: '春末', 5: '初夏', 6: '盛夏',
             7: '盛夏', 8: '夏末', 9: '初秋', 10: '深秋', 11: '初冬', 12: '冬夜'}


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
        r['AL'] = conv((r.get('album') or '').split('/')[0].strip())
        r['MO'] = r['ts'].month
        # 完成度：优先用插件算好的，其次是 播放时长/总时长
        c = r.get('completion')
        if not isinstance(c, (int, float)) or c <= 0:
            d = r.get('durationMs') or 0
            c = min(1.0, (r.get('listenedMs') or 0) / d) if d else 0
        r['C'] = max(0.0, min(1.0, float(c or 0)))
        # 播放模式归一
        m = (r.get('listeningMode') or '').strip()
        if m:
            r['MODE'] = MODE_MAP.get(m, m)
        elif r.get('repeat') == 'One':
            r['MODE'] = '单曲循环'
        elif r.get('shuffle'):
            r['MODE'] = '随机播放'
        else:
            r['MODE'] = '顺序播放'
        g = (r.get('genre') or '').strip()
        r['G'] = GENRE_MAP.get(g, g) if g else ''
        try:
            r['Y'] = int(str(r.get('year') or '').strip())
        except Exception:
            r['Y'] = 0
        return r

    parsed = [parse(r) for r in rows]
    # 与原版口径一致：skipped（播了 5~30 秒就切走）不算一次播放，只用来算切走率；
    # crashed（上次异常退出留下的残缺记录）也排除，避免把半首当成一首；
    # provisional（正在播、还没回填的那一条）同样排除，否则“边听边生成”会多算一次。
    quick = [r for r in parsed if r.get('skipped') or r.get('crashed')]
    rows = [r for r in parsed if not (r.get('skipped') or r.get('crashed') or r.get('provisional'))]
    attempts = len(parsed)
    if not rows:
        return None
    plays = len(rows)
    seconds = sum(r['dur'] for r in rows)
    hours = seconds / 3600.0

    artists = Counter(r['A'] for r in rows)
    ah = defaultdict(float)
    for r in rows:
        ah[r['A']] += r['dur'] / 3600.0
    tracks = Counter((r['A'], r['T']) for r in rows)
    albums = Counter((r['A'], r['AL']) for r in rows if r['AL'])
    days = sorted({r['ts'].date() for r in rows})

    tdur = {}
    for r in rows:
        tdur.setdefault((r['A'], r['T']), r.get('durationMs') or r['dur'] * 1000)

    def track_rows(n):
        out = []
        for (a, t), c in tracks.most_common(n):
            out.append({'artist': a, 'title': t, 'plays': c,
                        'minutes': round(tdur[(a, t)] * c / 60000),
                        'album': next((r['AL'] for r in rows if r['A'] == a and r['T'] == t), '')})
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

    years = Counter(r['Y'] for r in rows if r['Y'])
    decades = Counter((y // 10 * 10) for y in years.elements() if 1900 <= y <= 2100)
    dated = [r for r in rows if r['Y']]
    newest = max(dated, key=lambda r: r['Y']) if dated else None
    oldest = min(dated, key=lambda r: r['Y']) if dated else None

    h1 = [r for r in rows if r['MO'] <= 7]
    h2 = [r for r in rows if r['MO'] >= 8]

    gen = Counter(r['G'] for r in rows if r['G'] and len(r['G']) >= 2)
    buckets = Counter()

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

    for r in rows:
        buckets[bucket(r['ts'].hour)] += 1

    completions = [r['C'] for r in rows]
    full = sum(1 for c in completions if c >= 0.9)
    heavy = sum(1 for c in completions if c >= 0.5)
    skipped = len(quick) + sum(1 for c in completions if 0 < c < 0.3)
    modes = Counter(r['MODE'] for r in rows)
    fmts = Counter((r.get('format') or '未知').upper() for r in rows if r.get('format'))
    sh = sum(1 for r in rows if r.get('shuffle'))
    seeks = sum(r.get('seekCount') or 0 for r in rows)
    vols = [r.get('volume') for r in rows if isinstance(r.get('volume'), int) and r['volume'] >= 0]

    first_seen_artist = {}
    for r in rows:
        first_seen_artist.setdefault(r['A'], r['ts'].date())

    lib_n = library_files()
    per_year = Counter(r['ts'].year for r in rows)

    # —— 热力图：按月 × 日 ——
    heat = []
    heat_year = days[0].year if scope != 'all' else rows[0]['ts'].year
    for m in range(1, 13):
        row = {'m': m, 'name': CN_MONTH[m - 1], 'cells': []}
        for d in range(1, 32):
            try:
                key = dt.date(heat_year, m, d)
            except Exception:
                row['cells'].append({'d': d, 'c': -1, 'wd': -1})   # 占位，保证 12×31 对齐
                continue
            c = dayc.get(key, 0)
            row['cells'].append({'d': d, 'c': c, 'wd': key.weekday()})
        row['total'] = sum(x['c'] for x in row['cells'] if x['c'] > 0)
        heat.append(row)

    # —— 每月歌手 TOP1（及前 3）——
    monthly_artist = []
    for m in range(1, 13):
        sub = [r for r in rows if r['MO'] == m]
        top = Counter(r['A'] for r in sub).most_common(3)
        monthly_artist.append({
            'm': m, 'name': CN_MONTH[m - 1], 'plays': len(sub),
            'top': [{'artist': a, 'plays': c} for a, c in top],
        })

    # —— 年度歌手的巅峰月 ——
    top_artist_name = artists.most_common(1)[0][0]
    ta_mon = Counter(r['MO'] for r in rows if r['A'] == top_artist_name)
    ta_peak_m, ta_peak_c = ta_mon.most_common(1)[0] if ta_mon else (0, 0)

    # —— 年度单曲初遇 & 陪伴天数 ——
    first_hear = []
    for (a, t), c in tracks.most_common(12):
        mine = [r for r in rows if r['A'] == a and r['T'] == t]
        f = mine[0]
        span = (mine[-1]['ts'].date() - f['ts'].date()).days + 1
        first_hear.append({
            'title': t, 'artist': a, 'plays': c,
            'first': str(f['ts'].date()), 'last': str(mine[-1]['ts'].date()),
            'days': span, 'season': CN_SEASON[f['MO']],
            'firstTime': f['ts'].strftime('%H:%M'),
        })

    # —— 音乐年龄 ——
    music_age = None
    weighted = [(r['Y'], r['dur']) for r in rows if r['Y']]
    if weighted:
        wsum = sum(w for _, w in weighted)
        avg_year = sum(y * w for y, w in weighted) / wsum if wsum else 0
        ref_year = dt.date.today().year if scope == 'all' else int(scope)
        music_age = {'avgYear': round(avg_year), 'age': round(ref_year - avg_year),
                     'covered': round(len(weighted) / plays * 100, 1)}

    # —— 新发行收听（发行年 == 报告年）——
    new_release = None
    if scope != 'all':
        ry = int(scope)
        fresh = [r for r in rows if r['Y'] == ry]
        if fresh:
            ft = Counter((r['A'], r['T']) for r in fresh).most_common(3)
            new_release = {'year': ry, 'plays': len(fresh),
                           'share': round(len(fresh) / plays * 100, 1),
                           'top': [{'artist': a, 'title': t, 'plays': c} for (a, t), c in ft]}

    # —— 深夜明细：每晚（0-6 点算前一晚）听了什么 ——
    night_rows = [r for r in rows if r['ts'].hour >= 23 or r['ts'].hour < 6]
    nights = defaultdict(list)
    for r in night_rows:
        d = r['ts'].date()
        if r['ts'].hour < 6:
            d = (r['ts'] - dt.timedelta(days=1)).date()
        nights[d].append(r)
    night_list = []
    for d, lst in sorted(nights.items(), key=lambda kv: -len(kv[1]))[:5]:
        night_list.append({
            'date': str(d),
            'count': len(lst),
            'start': lst[0]['ts'].strftime('%H:%M'),
            'end': lst[-1]['ts'].strftime('%H:%M'),
            'tracks': [{'title': r['T'], 'artist': r['A'], 'time': r['ts'].strftime('%H:%M')}
                       for r in lst[:6]],
        })

    # —— 一周情绪卡：每天的播放量 / 主导曲风 / 平均完成度 / 平均时长 ——
    weekday_cards = []
    for i in range(7):
        sub = [r for r in rows if r['ts'].weekday() == i]
        g = Counter(r['G'] for r in sub if r['G']).most_common(1)
        weekday_cards.append({
            'wd': CN_WD[i], 'plays': len(sub),
            'hours': round(sum(r['dur'] for r in sub) / 3600, 1),
            'genre': g[0][0] if g else '—',
            'completion': round(sum(r['C'] for r in sub) / len(sub) * 100, 1) if sub else 0,
        })

    # —— 关键词 / 听歌人格 ——
    keywords = []
    night_share = round(sum(hour.get(h, 0) for h in list(range(0, 6)) + [23]) / plays * 100, 1)
    genres_top = gen.most_common(1)
    g_top = genres_top[0][0] if genres_top else ''

    if music_age:
        if music_age['age'] >= 12:
            keywords.append({'k': '旧时光收藏家', 'd': '你的平均听歌年份是 %d 年，比今年早了约 %d 年'
                                                       % (music_age['avgYear'], music_age['age'])})
        elif music_age['age'] >= 4:
            keywords.append({'k': '经典派', 'd': '平均发行年份 %d 年，稳定地在旧歌里取暖'
                                                    % music_age['avgYear']})
        else:
            keywords.append({'k': '追新者', 'd': '平均发行年份 %d 年，几乎都在听当下的新歌'
                                                    % music_age['avgYear']})
    if night_share >= 15:
        keywords.append({'k': '夜行听众', 'd': '深夜时段占 %s%%，你有 %d 个夜晚在 23 点后还在放歌'
                                                 % (night_share, len(nights))})
    elif night_share <= 3:
        keywords.append({'k': '晚八点档', 'd': '深夜只占 %s%%，作息规律得像节目表' % night_share})
    if full / plays >= 0.6:
        keywords.append({'k': '整首派', 'd': '完整听完的比例 %s%%，你很少半途切歌'
                                                % round(full / plays * 100, 1)})
    elif skipped / max(1, attempts) >= 0.15:
        keywords.append({'k': '快切手', 'd': '有 %s%% 的播放不到三成就被切走，你在挑歌上很果断'
                                                % round(skipped / max(1, attempts) * 100, 1)})
    rep = modes.get('单曲循环', 0)
    if rep / plays >= 0.1:
        keywords.append({'k': '单曲循环体质', 'd': '%d 次播放是单曲循环，占 %s%%'
                                                  % (rep, round(rep / plays * 100, 1))})
    if g_top:
        keywords.append({'k': g_top + '主旋律', 'd': '播放量最高的曲风是%s' % g_top})
    focus = artists.most_common(1)
    if focus and focus[0][1] / plays >= 0.15:
        keywords.append({'k': '一人成军', 'd': '%s 一个人占了你 %s%% 的播放'
                                                % (focus[0][0], round(focus[0][1] / plays * 100, 1))})
    if len(days) >= 300:
        keywords.append({'k': '几乎每天都在听', 'd': '全年 %d 天有音乐，只空了 %d 天'
                                                       % (len(days), (days[-1] - days[0]).days + 1 - len(days))})

    busiest = dayc.most_common(5)

    return {
        'scope': scope,
        'year': scope,
        'generatedAt': dt.datetime.now().strftime('%Y-%m-%d %H:%M'),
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
        'first_play': rows[0]['ts'].strftime('%Y-%m-%d %H:%M'),
        'first_play_title': rows[0]['T'],
        'first_play_artist': rows[0]['A'],
        'last_play': rows[-1]['ts'].strftime('%Y-%m-%d %H:%M'),
        'library_files': lib_n,
        'library_coverage': round(len(tracks) / lib_n * 100, 1) if lib_n else 0,
        'avg_len_min': round(seconds / 60 / plays, 2),
        'avg_plays_per_track': round(plays / len(tracks), 2),
        'avg_per_day': round(plays / len(days), 1),
        'avg_hours_per_day': round(hours / len(days), 2),
        'top_artists': artist_rows(10),
        'top_artist': artist_rows(1)[0] if artists else None,
        'top_artist_peak_month': {'month': CN_MONTH[ta_peak_m - 1] if ta_peak_m else '—', 'plays': ta_peak_c},
        'top_tracks': track_rows(20),
        'top_albums': [{'album': al, 'artist': a, 'plays': c} for (a, al), c in albums.most_common(8)],
        'monthly': [{'m': m, 'plays': mon.get(m, 0), 'hours': round(monh.get(m, 0), 1)}
                    for m in range(1, 13)],
        'monthly_artist': monthly_artist,
        'heat': heat,
        'hourly': [hour.get(h, 0) for h in range(24)],
        'weekday': [wd.get(i, 0) for i in range(7)],
        'weekday_cards': weekday_cards,
        'day_buckets': dict(buckets),
        'genres': gen.most_common(8),
        'decades': sorted(decades.items()),
        'oldest': {'title': oldest['T'], 'artist': oldest['A'], 'year': oldest['Y']} if oldest else None,
        'newest': {'title': newest['T'], 'artist': newest['A'], 'year': newest['Y']} if newest else None,
        'music_age': music_age,
        'new_release': new_release,
        'busiest': [{'date': str(d), 'plays': c} for d, c in busiest],
        'streak': {'days': best, 'start': str(best_start), 'end': str(best_end)},
        'best_session': {'minutes': round(best_sess[0] / 60), 'start': best_sess[1].strftime('%Y-%m-%d %H:%M'),
                         'tracks': best_sess[2]},
        'best_day_repeat': {'date': str(best_day_repeat[0][0]), 'artist': best_day_repeat[0][1],
                            'title': best_day_repeat[0][2], 'times': best_day_repeat[1]},
        'night_share': night_share,
        'night_nights': len(nights),
        'night_list': night_list,
        'weekend_share': round((wd.get(5, 0) + wd.get(6, 0)) / plays * 100, 1),
        'h1': {'plays': len(h1), 'top': [{'artist': a, 'plays': c} for a, c in Counter(r['A'] for r in h1).most_common(5)]},
        'h2': {'plays': len(h2), 'top': [{'artist': a, 'plays': c} for a, c in Counter(r['A'] for r in h2).most_common(5)]},
        'unique_tracks_per_day': round(len(tracks) / len(days), 1),
        'completion': {
            'avg': round(sum(completions) / max(1, len(completions)) * 100, 1),
            'full_share': round(full / plays * 100, 1),
            'half_share': round(heavy / plays * 100, 1),
            'skip_share': round(skipped / max(1, attempts) * 100, 1),
            'quick_skips': len(quick),
            'attempts': attempts,
        },
        'modes': [{'name': k, 'plays': v, 'share': round(v / plays * 100, 1)}
                  for k, v in modes.most_common()],
        'formats': fmts.most_common(5),
        'shuffle_share': round(sh / plays * 100, 1),
        'avg_seeks': round(seeks / plays, 2),
        'avg_volume': round(sum(vols) / len(vols)) if vols else None,
        'per_year': [{'year': y, 'plays': c} for y, c in sorted(per_year.items())],
        'new_artists': len(first_seen_artist),
        'first_hear': first_hear,
        'keywords': keywords,
    }


def main():
    try:                                    # 插件是用 UTF-8 读我们的输出的，这里统一一下
        sys.stdout.reconfigure(encoding='utf-8')
    except Exception:
        pass
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    scope = (args[0] if args else str(dt.date.today().year)).strip().lower()
    rows = load(scope)
    if not rows:
        print('[MusicYearbook] 没有找到数据：' + scope + ' 的 plays.jsonl 为空或不存在')
        return 9002

    stats = build_stats(rows, scope)
    tpl = open(os.path.join(HERE, 'template.html'), encoding='utf-8').read()
    html = tpl.replace('/*__DATA__*/{}', json.dumps(stats, ensure_ascii=False))
    if '/*__DATA__*/' in html:
        print('[MusicYearbook] 模板占位符替换失败')
        return 2

    os.makedirs(OUT_DIR, exist_ok=True)
    name = 'all-years.html' if scope == 'all' else scope + '.html'
    dst = os.path.join(OUT_DIR, name)
    with open(dst, 'w', encoding='utf-8') as f:
        f.write(html)
    json.dump(stats, open(os.path.join(OUT_DIR, name.replace('.html', '.json')), 'w', encoding='utf-8'),
              ensure_ascii=False, indent=1)
    print('[MusicYearbook] %s → %s（%s 次播放 / %s 小时 / %s 位歌手）'
          % (scope, dst, stats['plays'], stats['hours'], stats['artists']))

    if '--open' in sys.argv:
        try:
            os.startfile(dst)
        except Exception as e:
            print('[MusicYearbook] 打开失败：%s' % e)
    return 0


if __name__ == '__main__':
    sys.exit(main())
