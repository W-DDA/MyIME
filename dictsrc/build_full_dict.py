# -*- coding: utf-8 -*-
"""系统性完整扩库：现有78万 + THUOCL全部(成语/IT/法律/医学/食品/诗词/动物) + 人名 + 口语网络词表
-> 合并去重 -> 写 dict.txt -> 同步源码副本。"""
import io, re, os, glob
from pypinyin import lazy_pinyin, Style

DEP = r"C:\Users\Administrator\Desktop\MyIME\src\ImeApp\bin\Release\net11.0-windows\win-x64\dict.txt"
SRC = r"C:\Users\Administrator\Desktop\MyIME\src\ImeApp\dict.txt"
DICTSRC = r"C:\Users\Administrator\Desktop\MyIME\dictsrc"
THUOCL = os.path.join(DICTSRC, "THUOCL_*.txt")
NAMES = [os.path.join(DICTSRC, "names.tsv"), os.path.join(DICTSRC, "names2.tsv"),
         os.path.join(DICTSRC, "names3.tsv"), os.path.join(DICTSRC, "names4.tsv")]
SPOKEN = os.path.join(DICTSRC, "口语网络词表.txt")

HANZI = re.compile(r'^[\u4e00-\u9fff]+$')
def han(w): return bool(HANZI.match(w))
def topy(w): return "".join(lazy_pinyin(w, style=Style.NORMAL))

data = {}

def add(py, w, f):
    data[(py, w)] = max(data.get((py, w), 0), f)

# 1) 现有
n1 = 0
for line in io.open(DEP, encoding="utf-8"):
    p = line.rstrip("\n").split("\t")
    if len(p) < 3: continue
    py, w, f = p[0], p[1], int(p[2])
    if not han(w): continue
    add(py, w, f); n1 += 1
print("现有", n1, "total", len(data), flush=True)

# 2) THUOCL 全部
n2 = 0
for tf in sorted(glob.glob(THUOCL)):
    cnt = 0
    for line in io.open(tf, encoding="utf-8"):
        parts = line.strip().split()
        if not parts or not han(parts[0]): continue
        w = parts[0]
        f = int(parts[-1]) if parts[-1].isdigit() else 300
        py = topy(w)
        if not py: continue
        add(py, w, f); cnt += 1
    print("  THUOCL", os.path.basename(tf), cnt, flush=True)
    n2 += cnt
print("THUOCL合计", n2, flush=True)

# 3) 人名
n3 = 0
for nf in NAMES:
    if not os.path.exists(nf): continue
    for line in io.open(nf, encoding="utf-8"):
        parts = line.strip().split("\t") or line.strip().split()
        if not parts or not han(parts[0]): continue
        w = parts[0]
        py = topy(w)
        if not py: continue
        add(py, w, 300); n3 += 1
print("names", n3, flush=True)

# 4) 口语网络词
n4 = 0
for line in io.open(SPOKEN, encoding="utf-8"):
    parts = line.strip().split("\t") or line.strip().split()
    if not parts or not han(parts[0]): continue
    w = parts[0]
    f = int(parts[1]) if len(parts) > 1 and parts[1].isdigit() else 300
    py = topy(w)
    if not py: continue
    add(py, w, f); n4 += 1
print("口语网络词", n4, flush=True)

# 写部署 + 同步源码
out_txt = []
for (py, w), fr in data.items():
    out_txt.append("%s\t%s\t%d\n" % (py, w, fr))
for dst in (DEP, SRC):
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    with io.open(dst, "w", encoding="utf-8") as f:
        f.writelines(out_txt)
print("写完成 总词条", len(data), "size", round(os.path.getsize(DEP)/1e6, 2), "MB", flush=True)
