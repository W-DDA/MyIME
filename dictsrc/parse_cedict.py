# -*- coding: utf-8 -*-
"""从 CC-CEDICT 英汉词典提取纯中文词（专业词/地名/生僻词），转无声调拼音，增量合并进 dict.txt。"""
import gzip, io, re

SRC = r"C:\Users\Administrator\Desktop\MyIME\src\ImeApp\dict.txt"
GZ = r"C:\Users\Administrator\Desktop\MyIME\dictsrc\cedict.txt.gz"

def norm_pinyin(s):
    s = s.lower()
    s = re.sub(r'[0-9]', '', s)
    t = {'ǖ':'v','ǘ':'v','ǚ':'v','ǜ':'v','ü':'v',
         'ā':'a','á':'a','ǎ':'a','à':'a','ē':'e','é':'e','ě':'e','è':'e',
         'ī':'i','í':'i','ǐ':'i','ì':'i','ō':'o','ó':'o','ǒ':'o','ò':'o',
         'ū':'u','ú':'u','ǔ':'u','ù':'u'}
    s = ''.join(t.get(c, c) for c in s)
    return s.replace(' ', '')

H = re.compile(r'^[\u4e00-\u9fff]+$')  # 纯汉字词（排除数字/字母混入）

data = {}
for line in io.open(SRC, encoding='utf-8'):
    p = line.rstrip('\n').split('\t')
    if len(p) >= 3:
        data[(p[0], p[1])] = int(p[2])

added = 0
with gzip.open(GZ, 'rt', encoding='utf-8') as f:
    for line in f:
        if line.startswith('#'):
            continue
        parts = line.rstrip('\n').split()
        if len(parts) < 3:
            continue
        simp = parts[1]
        if not H.match(simp):
            continue
        if len(simp) < 2:
            continue
        m = re.search(r'\[(.*?)\]', line)
        if not m:
            continue
        pp = norm_pinyin(m.group(1))
        if not pp or len(pp) < 2:
            continue
        key = (pp, simp)
        if key not in data:
            data[key] = 30
            added += 1

with io.open(SRC, 'w', encoding='utf-8') as f:
    for (py_, word), fq in data.items():
        f.write(f"{py_}\t{word}\t{fq}\n")

print("cedict新增", added, "总词条", len(data))
