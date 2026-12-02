# -*- coding: utf-8 -*-
"""把 s2t.txt 里的词组覆盖裁剪到"我们词库里真有的词"，减小体积与加载耗时。"""
import io

S2T = r"C:\Users\Administrator\Desktop\MyIME\src\ImeApp\s2t.txt"
DICT = r"C:\Users\Administrator\Desktop\MyIME\src\ImeApp\dict.txt"

words = set()
with io.open(DICT, encoding="utf-8") as f:
    for line in f:
        p = line.rstrip("\n").split("\t")
        if len(p) >= 2:
            words.add(p[1])

chars, kept, dropped = [], [], 0
for line in io.open(S2T, encoding="utf-8"):
    line = line.rstrip("\n")
    if not line or line[0] == "#":
        continue
    k, v = line.split("\t")
    if len(k) == 1:
        chars.append((k, v))
    elif k in words:
        kept.append((k, v))
    else:
        dropped += 1

with io.open(S2T, "w", encoding="utf-8", newline="\n") as out:
    for k, v in chars:
        out.write(f"{k}\t{v}\n")
    for k, v in kept:
        out.write(f"{k}\t{v}\n")
print(f"chars={len(chars)} words={len(kept)} dropped={dropped} lines={len(chars)+len(kept)}")
