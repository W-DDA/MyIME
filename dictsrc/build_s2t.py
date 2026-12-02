# -*- coding: utf-8 -*-
"""从 CC-CEDICT 生成简体->繁体映射表 (src/ImeApp/s2t.txt)。

输出格式（UTF-8，制表符分隔，一行一条）：
    简体\t繁体
键长为 1 的是单字映射（按 CC-CEDICT 中的出现次数取多数），
键长 >= 2 的是词组覆盖（用于 发/髮、干/幹 这类逐字转换会错的词）。

词组覆盖只保留"逐字转换结果与正确繁体不同"且出现 >= 2 次的条目，
避免表过大影响加载时间。
"""
import gzip
import io
import re
from collections import Counter, defaultdict

GZ = r"C:\Users\Administrator\Desktop\MyIME\dictsrc\cedict.txt.gz"
OUT = r"C:\Users\Administrator\Desktop\MyIME\src\ImeApp\s2t.txt"
HAN = re.compile(r"^[\u4e00-\u9fff]+$")

char_pairs = defaultdict(Counter)
entries = []
with gzip.open(GZ, "rt", encoding="utf-8") as f:
    for line in f:
        if line.startswith("#"):
            continue
        parts = line.rstrip("\n").split()
        if len(parts) < 3:
            continue
        trad, simp = parts[0], parts[1]
        if not (HAN.match(trad) and HAN.match(simp)):
            continue
        if len(trad) != len(simp):
            continue
        # 简繁同形词也要收录：它带着"此词不该逐字转"的关键信息（如 方面 不能转成 方麵）
        entries.append((simp, trad))
        if simp == trad:
            continue
        for s, t in zip(simp, trad):
            if s != t:
                char_pairs[s][t] += 1

# 单字：取出现次数最多的繁体写法（同票时取先出现的）；
# 只出现一次的映射多半是词典里的异体孤例（法->灋、里->裏），丢掉让该字保持原样。
#
# 歧义字：若"同形词"证据（该字在 简繁同形 的词里出现的次数）不少于"需要转换"的次数，
# 说明这个字在多数词里并不转（面/系/只/台 这类），逐字转会大面积出错
# （方面->方麵、系统->係統）。这类字不设单字映射，只在词组覆盖里出现。
identity = Counter()
for simp, trad in entries:
    if simp == trad:
        for c in simp:
            identity[c] += 1

char_map = {}
for s, counter in char_pairs.items():
    best, cnt = max(counter.items(), key=lambda kv: (kv[1], -list(counter).index(kv[0])))
    if cnt < 2:
        continue
    if identity[s] >= cnt:      # 同形证据压过转换证据 -> 歧义字，交给词组覆盖
        continue
    char_map[s] = best

# 词组：逐字转不对的，收进覆盖表；同一词有多种繁体写法时优先"同形"写法
# （CC-CEDICT 里 面子 也收过 麵子 这种条目，同形优先可挡住它）
word_cands = defaultdict(Counter)
identity_words = set()
for simp, trad in entries:
    if simp == trad:
        if len(simp) >= 2:
            identity_words.add(simp)     # 词典说这个词简繁同形：任何转换覆盖都让位
        continue
    if len(simp) < 2:
        continue
    if "".join(char_map.get(c, c) for c in simp) != trad:
        word_cands[simp][trad] += 1

# 台湾正体优先：裏->裡（微软/OpenCC 都用裡），關系->關係
def taiwan(v):
    return v.replace("裏", "裡").replace("關系", "關係")

with io.open(OUT, "w", encoding="utf-8", newline="\n") as out:
    for simp, trad in sorted(char_map.items()):
        out.write(f"{simp}\t{taiwan(trad)}\n")
    kept = 0
    for simp, counter in sorted(word_cands.items()):
        if simp in identity_words:
            continue                      # 同形词：不设覆盖
        trad = max(counter.items(), key=lambda kv: kv[1])[0]
        trad = taiwan(trad)
        out.write(f"{simp}\t{trad}\n")
        kept += 1

print(f"chars={len(char_map)} words={kept} lines={len(char_map)+kept}")
print("samples:", "".join(char_map.get(c, c) for c in "汉字学习头发干杯"), "|",
      char_map.get("发"), char_map.get("干"), char_map.get("后"))

