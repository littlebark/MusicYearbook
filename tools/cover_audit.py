# -*- coding: utf-8 -*-
"""
封面体检（cover_audit.py）

扫整个曲库，把每首歌里嵌的封面取出来算哈希，用来发现：
  1. 同一张图被塞进了大量不相干的歌（批量打标签工具写错）
  2. 一首歌里带了两张以上封面（APIC 重复）
  3. 完全没有封面的歌（靠文件夹图兜底的那种）

用法：
    python cover_audit.py "Y:\Music"            # 只体检，打印报告
    python cover_audit.py "Y:\Music" --json out.json
"""
import hashlib
import json
import os
import sys
from collections import defaultdict

from mutagen import File as MutaFile

EXTS = {'.mp3', '.flac', '.ogg', '.oga', '.m4a', '.mp4', '.wma', '.ape', '.wav'}


def pictures(path):
    """返回 [(mime, size, md5), ...]，兼容 mp3/flac/ogg/m4a"""
    out = []
    try:
        f = MutaFile(path)
        if f is None:
            return out
        # ID3 (mp3) / MP4 (m4a) / FLAC / Ogg
        tags = getattr(f, 'tags', None)
        pics = []
        if tags is not None:
            if hasattr(tags, 'getall'):           # ID3
                pics = tags.getall('APIC')
                pics = [(p.mime, bytes(p.data)) for p in pics]
            elif 'covr' in tags:                   # MP4
                pics = [('image/jpeg', bytes(c)) for c in tags['covr']]
        if not pics and hasattr(f, 'pictures'):    # FLAC
            pics = [(p.mime, bytes(p.data)) for p in f.pictures]
        if not pics and tags is not None and 'metadata_block_picture' in tags:  # ogg
            import base64
            from mutagen.flac import Picture
            for item in tags['metadata_block_picture']:
                p = Picture(base64.b64decode(item))
                pics = pics + [(p.mime, bytes(p.data))]
        for mime, data in pics:
            out.append((mime or '?', len(data), hashlib.md5(data).hexdigest()))
    except Exception as e:
        out.append(('ERROR', 0, 'err:' + type(e).__name__))
    return out


def main():
    root = sys.argv[1] if len(sys.argv) > 1 else r'Y:\Music'
    files = []
    for dirpath, _dirs, names in os.walk(root):
        for n in names:
            if os.path.splitext(n)[1].lower() in EXTS:
                files.append(os.path.join(dirpath, n))
    files.sort()

    by_hash = defaultdict(list)     # 图片哈希 → 文件列表
    multi = []                      # 一首歌里多张图
    none_art = []                   # 无封面
    errors = []

    for i, p in enumerate(files, 1):
        pics = pictures(p)
        if not pics:
            none_art.append(p)
        if len(pics) > 1:
            multi.append((p, [(m, s, h[:8]) for m, s, h in pics]))
        for mime, size, h in pics:
            if h.startswith('err:'):
                errors.append((p, h))
                continue
            by_hash[h].append(p)
        if i % 500 == 0:
            print('  ...%d/%d' % (i, len(files)))

    print('\n=== 概况 ===')
    print('音频文件      :', len(files))
    print('无内嵌封面    :', len(none_art))
    print('带多张封面    :', len(multi))
    print('读取失败      :', len(errors))
    print('不同封面图片  :', len(by_hash))

    dup = sorted(((h, v) for h, v in by_hash.items() if len(v) > 1), key=lambda x: -len(x[1]))
    print('\n=== 一张图被多处复用（前 15 组）===')
    for h, v in dup[:15]:
        print('%3d 个文件  图%s  %s' % (len(v), h[:8], os.path.basename(v[0])))
        for q in v[:4]:
            print('        ', q.replace(root, '').lstrip('\\'))
        if len(v) > 4:
            print('         ...')

    if multi:
        print('\n=== 一首歌带多张封面（前 20 条）===')
        for p, pics in multi[:20]:
            print(' ', p.replace(root, '').lstrip('\\'), '→', len(pics), '张:', [x[1] for x in pics])

    if '--json' in sys.argv:
        out = sys.argv[sys.argv.index('--json') + 1]
        json.dump({
            'files': len(files),
            'no_art': none_art,
            'multi': [{'file': p, 'pics': pics} for p, pics in multi],
            'groups': [{'hash': h, 'files': v} for h, v in dup],
        }, open(out, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
        print('\n明细已写入', out)


if __name__ == '__main__':
    main()
