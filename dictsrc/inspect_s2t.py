# -*- coding: utf-8 -*-
"""检查若干字符的繁体候选分布，评估"取多数"的质量。"""
import gzip
import re
from collections import Counter, defaultdict

GZ = r"C:\Users\Administrator\Desktop\MyIME\dictsrc\cedict.txt.gz"
H = re.compile("^[\\u4e00-\\u9fff]+$")
c = defaultdict(Counter)
for line in gzip.open(GZ, "rt", encoding="utf-8"):
    if line.startswith("#"):
        continue
    p = line.split()
    if len(p) < 3:
        continue
    t, s = p[0], p[1]
    if len(t) != len(s) or not H.match(t) or not H.match(s):
        continue
    if s == t:
        continue
    for a, b in zip(s, t):
        if a != b:
            c[a][b] += 1

for ch in "法系只里面干发后丑台":
    print(ch, c[ch].most_common(5))
