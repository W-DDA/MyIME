# -*- coding: utf-8 -*-
"""Patch the shipped dictionary with the internet-homophone layer Microsoft Pinyin carries.

Black-box samples of MS Pinyin show, for the same keystrokes:
  nihao -> 你好 你号 拟好 倪浩 \(^o^)/ 你哈哦 泥嚎
  xuexi -> 学习 学系 血洗 学 穴 血 雪
so we need 你号/拟好/你哈哦/泥嚎 as words, 血洗 to outrank the generated personal names,
and the single xue to come out in the order 学 穴 血 雪.
"""
import shutil
import sys

DICT = r"C:\Users\Administrator\Desktop\MyIME\src\ImeApp\dict.txt"

# (pinyin, word) -> frequency
SET = {
    ("nihao", "你好"): 4000,
    ("nihao", "你号"): 900,
    ("nihao", "拟好"): 800,
    ("nihao", "倪浩"): 600,
    ("nihao", "倪皓"): 400,
    ("nihao", "泥嚎"): 300,
    ("nihao", "你哈哦"): 250,
    ("xuexi", "学习"): 13482,
    ("xuexi", "学系"): 1354,
    ("xuexi", "血洗"): 1000,
    ("xuexi", "薛曦"): 200,
    ("xuexi", "薛熙"): 150,
    # single-char reading order for the fallback layer
    ("xue", "学"): 19069,
    ("xue", "穴"): 9000,
    ("xue", "血"): 7000,
    ("xue", "雪"): 6341,
}


def main():
    with open(DICT, "r", encoding="utf-8") as f:
        lines = f.readlines()

    out = []
    seen = set()
    for line in lines:
        p = line.rstrip("\n").split("\t")
        if len(p) >= 3:
            key = (p[0], p[1])
            seen.add(key)
            if key in SET:
                p[2] = str(SET[key])
                out.append("\t".join(p) + "\n")
                continue
        out.append(line)

    added = 0
    for (py, word), fr in SET.items():
        if (py, word) not in seen:
            out.append(f"{py}\t{word}\t{fr}\n")
            added += 1

    shutil.copyfile(DICT, DICT + ".bak")
    with open(DICT, "w", encoding="utf-8", newline="\n") as f:
        f.writelines(out)
    print("lines:", len(out), "added:", added)


if __name__ == "__main__":
    main()