# -*- coding: utf-8 -*-
import io, os
SRC = r"C:\Users\Administrator\Desktop\MyIME\src\ImeApp\dict.txt"
data = {}
for line in io.open(SRC, encoding='utf-8'):
    p = line.rstrip('\n').split('\t')
    if len(p) < 3: continue
    data[(p[0], p[1])] = int(p[2])
added = 0
for f in (r"C:\Users\Administrator\Desktop\MyIME\dictsrc\names3.tsv",
          r"C:\Users\Administrator\Desktop\MyIME\dictsrc\names4.tsv"):
    for line in io.open(f, encoding='utf-8'):
        p = line.rstrip('\n').split('\t')
        if len(p) < 3: continue
        key = (p[0], p[1]); fq = int(p[2])
        if key not in data or fq > data[key]:
            data[key] = fq
            added += 1
with io.open(SRC, 'w', encoding='utf-8') as f:
    for (py_, word), freq in data.items():
        f.write(f"{py_}\t{word}\t{freq}\n")
print("names3+4新增", added, "总词条", len(data), "文件", round(os.path.getsize(SRC)/1e6,2), "MB")
