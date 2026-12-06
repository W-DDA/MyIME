# -*- coding: utf-8 -*-
"""Build tone.txt: toneless pinyin group -> toned syllables (space separated).

Source: CC-CEDICT (contains numbered tones) joined with our frequency dictionary,
so each pinyin group is rendered the way its most frequent word is actually read.
Used by the composing box to show jin1tian1tian1qi4 as "jīn tiān tiān qì".
"""
import gzip
import re
import sys

ROOT = r"C:\Users\Administrator\Desktop\MyIME"
CEDICT = ROOT + r"\dictsrc\cedict.txt.gz"
DICT = ROOT + r"\src\ImeApp\bin\Release\net11.0-windows\win-x64\dict.txt"
OUT = ROOT + r"\src\ImeApp\tone.txt"

MARKS = {
    'a': 'āáǎà', 'e': 'ēéěè', 'i': 'īíǐì',
    'o': 'ōóǒò', 'u': 'ūúǔù', 'ü': 'ǖǘǚǜ',
}

HEAD = re.compile(r'^(\S+)\s+(\S+)\s+\[([^\]]+)\]')


def to_toned(syl):
    m = re.match(r'^([A-Za-z:]+)([1-5])$', syl)
    if not m:
        return None
    base, tone = m.group(1).lower(), int(m.group(2))
    base = base.replace('u:', 'ü').replace('v', 'ü')
    if tone == 5:
        return base
    low = base
    if 'a' in low:
        i = low.index('a')
    elif 'e' in low:
        i = low.index('e')
    elif 'ou' in low:
        i = low.index('o')
    else:
        idx = [low.rfind(c) for c in 'aeiouü' if c in low]
        if not idx:
            return base
        i = max(idx)
    ch = base[i]
    if ch not in MARKS:
        return base
    return base[:i] + MARKS[ch][tone - 1] + base[i + 1:]


def main():
    word_tone = {}
    with gzip.open(CEDICT, 'rt', encoding='utf-8') as f:
        for line in f:
            if line.startswith('#'):
                continue
            m = HEAD.match(line)
            if not m:
                continue
            trad, simp, py = m.group(1), m.group(2), m.group(3)
            syls = py.split()
            toned = [to_toned(s) for s in syls]
            if any(t is None for t in toned):
                continue
            joined = ' '.join(toned)
            for w in (simp, trad):
                if w not in word_tone:
                    word_tone[w] = joined

    best = {}
    with open(DICT, 'r', encoding='utf-8') as f:
        for line in f:
            p = line.rstrip('\n').split('\t')
            if len(p) < 3:
                continue
            py, word, freq = p[0], p[1], p[2]
            if not py.isascii():
                continue
            t = word_tone.get(word)
            if not t:
                continue
            try:
                fr = int(freq)
            except ValueError:
                continue
            cur = best.get(py)
            if cur is None or fr > cur[0]:
                best[py] = (fr, t)

    rows = [(py, fr, t) for py, (fr, t) in best.items() if fr >= 20]
    rows.sort(key=lambda r: r[0])
    with open(OUT, 'w', encoding='utf-8', newline='\n') as f:
        for py, fr, t in rows:
            f.write(py + '\t' + t + '\n')
    print('groups:', len(best), 'written:', len(rows))

    # Per-syllable fallback: the reading of the most frequent single char of that
    # syllable. Lets jintiantianqi (no whole-word tone entry) still render with tones.
    syl_best = {}
    with open(DICT, 'r', encoding='utf-8') as f:
        for line in f:
            p = line.rstrip('\n').split('\t')
            if len(p) < 3:
                continue
            py, word, freq = p[0], p[1], p[2]
            if len(word) != 1 or not py.isascii():
                continue
            t = word_tone.get(word)
            if not t or ' ' in t:
                continue
            try:
                fr = int(freq)
            except ValueError:
                continue
            cur = syl_best.get(py)
            if cur is None or fr > cur[0]:
                syl_best[py] = (fr, t)
    with open(OUT.replace('tone.txt', 'tone_syl.txt'), 'w', encoding='utf-8', newline='\n') as f:
        for py in sorted(syl_best):
            f.write(py + '\t' + syl_best[py][1] + '\n')
    print('syllables:', len(syl_best))

    # Word -> toned reading, limited to words our dictionary actually knows and to
    # length<=4 so the composing box can segment its best candidate (今天天气 -> 今天+天气).
    known = set()
    with open(DICT, 'r', encoding='utf-8') as f:
        for line in f:
            p = line.rstrip('\n').split('\t')
            if len(p) >= 2:
                known.add(p[1])
    words = {w: t for w, t in word_tone.items() if w in known and 1 <= len(w) <= 4}
    with open(OUT.replace('tone.txt', 'word_tone.txt'), 'w', encoding='utf-8', newline='\n') as f:
        for w in sorted(words):
            f.write(w + '\t' + words[w] + '\n')
    print('words:', len(words))


if __name__ == '__main__':
    main()