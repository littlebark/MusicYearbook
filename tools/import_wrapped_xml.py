# -*- coding: utf-8 -*-
"""
把 MusicBeeWrapped 的 XML 历史（默认在 C 盘 %APPDATA%）转成 MusicYearbook 的 plays.jsonl。

用法：
    python import_wrapped_xml.py                 # 自动找 %APPDATA%\\MusicBee\\Plugins\\MusicBeeWrapped
    python import_wrapped_xml.py <wrapped目录>    # 指定目录
    python import_wrapped_xml.py <wrapped目录> --dry-run

行为：
  · 读取 <wrapped>/<年>/play_history.xml 与 play_history_backup.xml（都读，按 (playedAt,file) 去重）
  · 追加写入 <数据根>/<年>/plays.jsonl，与已有记录按 (playedAt,file) 去重，不覆盖不删旧数据
  · 数据根 = 本脚本目录的上一级（即便携版 AppData\\MusicYearbook）
"""
import glob
import json
import os
import sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
DATA_ROOT = os.path.dirname(HERE)

DEFAULT_WRAPPED = os.path.join(os.environ.get('APPDATA', ''), 'MusicBee', 'Plugins', 'MusicBeeWrapped')


def arg_value(name):
    for i, a in enumerate(sys.argv):
        if a == name and i + 1 < len(sys.argv):
            return sys.argv[i + 1]
        if a.startswith(name + '='):
            return a.split('=', 1)[1]
    return None


def norm(s):
    return (s or '').strip()


def to_record(el):
    g = lambda k: norm(el.findtext(k))
    played = g('PlayedAt')
    if not played:
        return None

    def num(k):
        v = g(k)
        try:
            return int(float(v))
        except Exception:
            return 0

    dur_ms = num('Duration')
    play_sec = num('PlayDuration')
    rec = {
        'playedAt': played,
        'file': g('FileUrl'),
        'title': g('Title'),
        'artist': g('Artist'),
        'albumArtist': g('AlbumArtist'),
        'album': g('Album'),
        'genre': g('Genre'),
        'year': g('Year'),
        'composer': '',
        'durationMs': dur_ms,
        'listenedMs': play_sec * 1000,
        'playDurationRaw': play_sec,
        'playlist': g('PlaylistName'),
        'listeningMode': g('ListeningMode'),
        'completion': round(min(1.0, play_sec * 1000.0 / dur_ms), 3) if dur_ms else 0,
        'source': 'import:wrapped-plugin',
    }
    return rec


def key(rec):
    """去重键：时间 + 文件名（只取 basename，避免全角/半角或路径深浅差异导致重复）"""
    f = (rec.get('file') or '').replace('/', '\\')
    base = f.rsplit('\\', 1)[-1] if f else (rec.get('title') or '')
    return (rec.get('playedAt') or '', base)


def ts(s):
    """粗略解析 ISO 时间，失败返回 None"""
    try:
        return __import__('datetime').datetime.fromisoformat((s or '').replace('Z', '+00:00'))
    except Exception:
        return None


def near_dup(rec, index, tol=5):
    """同一文件、开始时间相差 5 秒以内，视为同一场播放（防止本插件与 Wrapped 同时记录造成重复）"""
    base = key(rec)[1]
    t = ts(rec.get('playedAt'))
    if not t:
        return False
    for t2 in index.get(base, ()):
        if t2 and abs((t2 - t).total_seconds()) <= tol:
            return True
    return False


def build_index(rows):
    idx = {}
    for r in rows:
        base = key(r)[1]
        idx.setdefault(base, []).append(ts(r.get('playedAt')))
    return idx


def load_xml(path):
    out = []
    try:
        root = ET.parse(path).getroot()
    except Exception as e:
        print('  ! 解析失败 %s: %s' % (path, e))
        return out
    for el in root.iter('TrackPlay'):
        r = to_record(el)
        if r:
            out.append(r)
    return out


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--') and not a.startswith('Y:') and os.path.sep not in a]
    dry = '--dry-run' in sys.argv
    global DATA_ROOT
    root_arg = arg_value('--data-root')
    if root_arg:
        DATA_ROOT = root_arg
    src = args[0] if args else DEFAULT_WRAPPED
    if not os.path.isdir(src):
        print('[import] 没找到 Wrapped 数据目录：%s' % src)
        return 1

    print('[import] 源目录：%s' % src)
    print('[import] 数据根：%s' % DATA_ROOT)

    total_new = 0
    for year_dir in sorted(glob.glob(os.path.join(src, '2*'))):
        year = os.path.basename(year_dir)
        if not year.isdigit():
            continue
        files = sorted(glob.glob(os.path.join(year_dir, 'play_history*.xml')))
        if not files:
            continue
        incoming = []
        for f in files:
            got = load_xml(f)
            print('  · %s → %d 条' % (os.path.basename(f), len(got)))
            incoming.extend(got)

        # 源内部去重
        seen, uniq = set(), []
        for r in incoming:
            k = key(r)
            if k in seen:
                continue
            seen.add(k)
            uniq.append(r)

        dst = os.path.join(DATA_ROOT, year, 'plays.jsonl')
        existing = []
        if os.path.exists(dst):
            with open(dst, encoding='utf-8') as fh:
                for line in fh:
                    line = line.strip()
                    if line:
                        try:
                            existing.append(json.loads(line))
                        except Exception:
                            pass
        have = {key(r) for r in existing}
        idx = build_index(existing)
        add = []
        skipped_near = 0
        for r in uniq:
            if key(r) in have:
                continue
            if near_dup(r, idx):
                skipped_near += 1
                continue
            add.append(r)
        add.sort(key=lambda r: r.get('playedAt', ''))

        print('  = %s：XML 去重后 %d 条，已有 %d 条，新增 %d 条（另有 %d 条与已有记录开始时间相差 5 秒内，判为重复跳过）'
              % (year, len(uniq), len(existing), len(add), skipped_near))

        if not dry and add:
            os.makedirs(os.path.dirname(dst), exist_ok=True)
            if existing:
                # 已有文件：整体重写，按时间排序，保证顺序稳定
                merged = sorted(existing + add, key=lambda r: r.get('playedAt', ''))
                with open(dst, 'w', encoding='utf-8', newline='\n') as fh:
                    for r in merged:
                        fh.write(json.dumps(r, ensure_ascii=False) + '\n')
            else:
                with open(dst, 'w', encoding='utf-8', newline='\n') as fh:
                    for r in add:
                        fh.write(json.dumps(r, ensure_ascii=False) + '\n')
        total_new += len(add)

        # 字段覆盖率体检
        rows = existing + add
        if rows:
            def cov(k):
                return sum(1 for r in rows if norm(str(r.get(k) or ''))) / len(rows) * 100
            print('    覆盖率：year %.0f%% · genre %.0f%% · album %.0f%% · listeningMode %.0f%% · durationMs %.0f%%'
                  % (cov('year'), cov('genre'), cov('album'), cov('listeningMode'), cov('durationMs')))

    print('[import] 完成，共新增 %d 条%s' % (total_new, '（dry-run，未写入）' if dry else ''))
    return 0


if __name__ == '__main__':
    sys.exit(main())
