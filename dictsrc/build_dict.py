# -*- coding: utf-8 -*-
"""合并扩库：现有 + jieba(35万,pypinyin转拼音) + CC-CEDICT(12.5万,权威拼音) -> 新 dict.txt"""
import io, re, gzip
from collections import defaultdict
from pypinyin import lazy_pinyin, Style

SRC = r"C:\Users\Administrator\Desktop\MyIME\src\ImeApp\dict.txt"          # 现有
JIEBA = r"C:\Users\Administrator\Desktop\MyIME\dictsrc\jieba-0.42.1\jieba\dict.txt"
CEDICT = r"C:\Users\Administrator\Desktop\MyIME\dictsrc\cedict.txt.gz"
OUT = r"C:\Users\Administrator\Desktop\MyIME\src\ImeApp\dict.txt"

HANZI = re.compile(r'^[\u4e00-\u9fff]+$')

def han(w):
    return bool(HANZI.match(w))

# (py, word) -> freq
data = {}

# 1) 现有词库（保留真实词频，优先）
n1 = 0
for line in io.open(SRC, encoding='utf-8'):
    p = line.rstrip('\n').split('\t')
    if len(p) < 3: continue
    py, word, f = p[0], p[1], int(p[2])
    if not han(word): continue
    key = (py, word)
    if key not in data or f > data[key]:
        data[key] = f
    n1 += 1
print("现有加载", n1, "data", len(data), flush=True)

# 2) jieba（纯中文词，pypinyin 转拼音）
jwords = {}
for line in io.open(JIEBA, encoding='utf-8'):
    p = line.rstrip('\n').split()
    if len(p) < 2: continue
    w, f = p[0], int(p[1])
    if not han(w): continue
    if w not in jwords or f > jwords[w]:
        jwords[w] = f
print("jieba中文词", len(jwords), flush=True)

n2 = 0
for w, f in jwords.items():
    py = "".join(lazy_pinyin(w, style=Style.NORMAL))
    if not py: continue
    key = (py, w)
    if key not in data or f > data[key]:
        data[key] = f
    n2 += 1
print("jieba写入", n2, "data", len(data), flush=True)

# 3) CC-CEDICT（权威拼音，补词；无词频给中低频 300）
n3 = 0
for line in gzip.open(CEDICT, 'rt', encoding='utf-8'):
    if line.startswith('#') or not line.strip(): continue
    m = re.match(r'^(\S+)\s+\S+\s+\[([^\]]+)\]', line)
    if not m: continue
    word = m.group(1)
    if not han(word): continue
    py_raw = m.group(2)
    py = "".join(re.sub(r'[0-9]', '', s) for s in py_raw.lower().split())
    if not py: continue
    key = (py, word)
    if key not in data:
        data[key] = 300
    n3 += 1
print("CEDICT处理", n3, "data", len(data), flush=True)

# 写新词库
with io.open(OUT, 'w', encoding='utf-8') as f:
    for (py, word), freq in data.items():
        f.write(f"{py}\t{word}\t{freq}\n")

import os
print("写完成 总词条", len(data), "文件", round(os.path.getsize(OUT)/1e6, 2), "MB")
