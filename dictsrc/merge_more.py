# -*- coding: utf-8 -*-
"""增量合并：现有dict.txt + 人名 + THUOCL + 成语 -> 新 dict.txt
THUOCL词频过高(千万级)，缩放(/1000或/100)并封顶，避免碾压现有常用词排序。"""
import io, re, os
from pypinyin import lazy_pinyin, Style

SRC = r"C:\Users\Administrator\Desktop\MyIME\src\ImeApp\dict.txt"
BACKUP = r"C:\Users\Administrator\Desktop\MyIME\src\ImeApp\dict_prev_597k.txt"
NAMES = r"C:\Users\Administrator\Desktop\MyIME\dictsrc\names.tsv"
D = r"C:\Users\Administrator\Desktop\MyIME\dictsrc"
OUT = SRC
H = re.compile(r'^[\u4e00-\u9fff]+$')

def read_text(p):
    raw = open(p, 'rb').read()
    for enc in ('utf-8', 'gbk', 'gb18030'):
        try:
            return raw.decode(enc)
        except Exception:
            continue
    return None

def py(w):
    return "".join(lazy_pinyin(w, style=Style.NORMAL))

data = {}  # (py,word)->freq

# 备份现有
if not os.path.exists(BACKUP):
    os.rename(SRC, BACKUP)

# 1) 现有
for line in io.open(BACKUP, encoding='utf-8'):
    p = line.rstrip('\n').split('\t')
    if len(p) < 3: continue
    data[(p[0], p[1])] = int(p[2])
print("现有", len(data), flush=True)

# 2) 人名
n = 0
for line in io.open(NAMES, encoding='utf-8'):
    p = line.rstrip('\n').split('\t')
    if len(p) < 3: continue
    key = (p[0], p[1]); f = int(p[2])
    if key not in data or f > data[key]:
        data[key] = f
    n += 1
print("人名加入", n, "data", len(data), flush=True)

# 3) THUOCL + 成语
thuocl = ['THUOCL_law.txt','THUOCL_medical.txt','THUOCL_food.txt','THUOCL_poem.txt',
          'THUOCL_animal.txt','THUOCL_IT.txt']
# law/medical/food/poem/animal/IT: /1000 cap 2000; chengyu: /100 cap 1500
for f in thuocl:
    text = read_text(os.path.join(D, f))
    if not text: print(f, "解码失败", flush=True); continue
    cnt = 0
    for line in text.splitlines():
        p = line.split('\t')
        if len(p) < 2: continue
        w = p[0].strip(); 
        if not H.match(w): continue
        try: freq = int(p[1])
        except Exception: continue
        nf = min(2000, freq // 1000)
        pp = py(w)
        if not pp: continue
        key = (pp, w)
        if key not in data or nf > data[key]:
            data[key] = nf
        cnt += 1
    print(f, cnt, "data", len(data), flush=True)

# 成语
text = read_text(os.path.join(D, 'THUOCL_chengyu.txt'))
cnt = 0
if text:
    for line in text.splitlines():
        p = line.split('\t')
        if len(p) < 2: continue
        w = p[0].strip()
        if not H.match(w): continue
        try: freq = int(p[1])
        except Exception: continue
        nf = min(1500, freq // 100)
        pp = py(w)
        if not pp: continue
        key = (pp, w)
        if key not in data or nf > data[key]:
            data[key] = nf
        cnt += 1
print("成语", cnt, "data", len(data), flush=True)

with io.open(OUT, 'w', encoding='utf-8') as f:
    for (py_, word), freq in data.items():
        f.write(f"{py_}\t{word}\t{freq}\n")

print("写完成 总词条", len(data), "文件", round(os.path.getsize(OUT)/1e6,2), "MB")
