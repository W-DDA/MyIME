# -*- coding: utf-8 -*-
import io, os
SRC = r"C:\Users\Administrator\Desktop\MyIME\src\ImeApp\dict.txt"
N2 = r"C:\Users\Administrator\Desktop\MyIME\dictsrc\names2.tsv"
data = {}
for line in io.open(SRC, encoding='utf-8'):
    p = line.rstrip('\n').split('\t')
    if len(p) < 3: continue
    data[(p[0], p[1])] = int(p[2])
n = 0
for line in io.open(N2, encoding='utf-8'):
    p = line.rstrip('\n').split('\t')
    if len(p) < 3: continue
    key = (p[0], p[1]); f = int(p[2])
    if key not in data or f > data[key]:
        data[key] = f
    n += 1
with io.open(SRC, 'w', encoding='utf-8') as f:
    for (py_, word), freq in data.items():
        f.write(f"{py_}\t{word}\t{freq}\n")
print("names2加入", n, "总词条", len(data), "文件", round(os.path.getsize(SRC)/1e6,2), "MB")
