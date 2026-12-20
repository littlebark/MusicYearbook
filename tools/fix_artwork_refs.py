# -*- coding: utf-8 -*-
"""
清理媒体库里指向已删除“文件夹封面”的 artwork 路径记录。

背景：MusicBee 会把每首歌的封面来源路径写进 MusicBeeLibrary.mbl。
若某张文件夹图（如 Cover.jpg）被删，记录仍在，界面会继续显示它。
本脚本把这类路径改成等长的无效文件名，MusicBee 找不到就会回落到内嵌封面。

用法（必须先彻底退出 MusicBee）：
    python fix_artwork_refs.py            # 预演，只报告不改
    python fix_artwork_refs.py --apply    # 真正写入（自动备份）
"""
import os
import shutil
import sys
import time

MBL = r'Y:\PortableApps\MusicBee\我的音乐\MusicBeeLibrary.mbl'

# 要清理的路径（UTF-8 字节串），替换值必须与原文等长，避免破坏库结构
TARGETS = [
    (r'旧的音乐\Cover.jpg'.encode('utf-8'), r'旧的音乐\_gone.jpg'.encode('utf-8')),
    (r'旧的音乐\cover.jpg'.encode('utf-8'), r'旧的音乐\_gone.jpg'.encode('utf-8')),
    (r'旧的音乐\folder.jpg'.encode('utf-8'), r'旧的音乐\_gone_.jpg'.encode('utf-8')),
]


def mb_running():
    try:
        import subprocess
        out = subprocess.run(['tasklist', '/FI', 'IMAGENAME eq MusicBee.exe'],
                             capture_output=True, text=True).stdout
        return 'MusicBee.exe' in out
    except Exception:
        return False


def main():
    apply = '--apply' in sys.argv
    if apply and mb_running():
        print('MusicBee 还在运行，请先彻底退出（文件 > 退出），否则改动会被覆盖。')
        return 1
    if not os.path.exists(MBL):
        print('找不到媒体库：', MBL)
        return 2

    data = open(MBL, 'rb').read()
    total = 0
    for old, new in TARGETS:
        assert len(old) == len(new)
        n = data.count(old)
        if n:
            print('命中 %-32s %d 条' % (old.decode('utf-8'), n))
            data = data.replace(old, new)
            total += n
    print('合计', total, '条')

    if not total:
        print('没有需要清理的记录。')
        return 0
    if not apply:
        print('（预演模式，未写入。加 --apply 执行）')
        return 0

    bak = MBL + '.bak_' + time.strftime('%Y%m%d_%H%M%S')
    shutil.copy2(MBL, bak)
    open(MBL, 'wb').write(data)
    print('已写入。备份：', bak)
    print('现在重新打开 MusicBee，封面应回落为每首歌自己的内嵌图。')
    return 0


if __name__ == '__main__':
    sys.exit(main())
