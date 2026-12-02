using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ImeCore.Engine;

/// <summary>Candidate pools baked into the .bin at compile time.
/// Entries are stored as (groupId, wordIndex) integer references into the group table that precedes
/// them, so nothing is duplicated and the engine only has to resolve pointers on load instead of
/// recomputing every pool from scratch (which cost ~1.7 s of startup).</summary>
public sealed class DictIndexBlob
{
    /// <summary>Group ids whose pinyin splits fully into legal syllables (the prefix-index filter).</summary>
    public List<int> ValidGids = new();
    /// <summary>Single-letter character pool: prefix -> (groupId, wordIndex).</summary>
    public List<(string Prefix, int[] Pairs)> CharTop = new();
    /// <summary>One- and two-letter word pools: prefix -> (groupId, wordIndex).</summary>
    public List<(string Prefix, int[] Pairs)> PreTop = new();
    /// <summary>Jianpin index: initial-letter string -> (groupId, wordIndex).</summary>
    public List<(string Prefix, int[] Pairs)> Initials = new();
}

/// <summary>
/// Dictionary pre-compiler: converts the text dictionary into binary to speed up loading.
/// </summary>
public static class DictCompiler
{
    private const uint Magic = 0x44454D49; // "IMED"
    // v4: the .bin also carries the first-letter / jianpin candidate pools, precomputed at compile time.
    // v5: pool ordering gained a word-ordinal tiebreak so baked and rebuilt pools match exactly.
    // v6: jianpin entries keep the highest frequency across readings (order-independent).
    // v7: word lists inside a pinyin group sort ties by word ordinal (deterministic .bin order).
    private const int Version = 7;

    public static void EnsureCompiled(string txtPath, string binPath)
    {
        bool needCompile = true;

        if (File.Exists(binPath))
        {
            var binTime = File.GetLastWriteTimeUtc(binPath);
            var txtTime = File.GetLastWriteTimeUtc(txtPath);
            if (binTime >= txtTime)
            {
                try
                {
                    using var fs = File.OpenRead(binPath);
                    using var br = new BinaryReader(fs);
                    if (br.ReadUInt32() == Magic && br.ReadInt32() == Version)
                        needCompile = false;
                }
                catch { }
            }
        }

        if (needCompile)
            Compile(txtPath, binPath);
    }

    public static void Compile(string txtPath, string binPath)
    {
        if (!File.Exists(txtPath))
            return;

        var dict = new Dictionary<string, List<(string Word, int Freq)>>();

        foreach (var raw in File.ReadLines(txtPath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;

            var parts = line.Split('\t');
            if (parts.Length < 2) continue;

            var py = parts[0].Trim().ToLowerInvariant();
            var word = parts[1].Trim();
            if (py.Length == 0 || word.Length == 0) continue;

            int freq = 1;
            if (parts.Length >= 3 && int.TryParse(parts[2].Trim(), out var f))
                freq = f;

            if (!dict.TryGetValue(py, out var list))
                dict[py] = list = new List<(string, int)>();

            int idx = list.FindIndex(e => e.Word == word);
            if (idx >= 0)
            {
                if (freq > list[idx].Freq)
                    list[idx] = (word, freq);
            }
            else
            {
                list.Add((word, freq));
            }
        }

        var sorted = dict.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        foreach (var kv in sorted)
            kv.Value.Sort((a, b) =>
            {
                int c = b.Freq.CompareTo(a.Freq);
                return c != 0 ? c : string.CompareOrdinal(a.Word, b.Word);   // deterministic ties
            });

        var dir = Path.GetDirectoryName(binPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var fs = new FileStream(binPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        using var bw = new BinaryWriter(fs, Encoding.UTF8);

        bw.Write(Magic);
        bw.Write(Version);
        bw.Write(sorted.Count);

        foreach (var kv in sorted)
        {
            if (kv.Value.Count == 0)
                throw new InvalidDataException($"拼音组 '{kv.Key}' 是空的，词库数据异常");

            var pyBytes = Encoding.UTF8.GetBytes(kv.Key);

            bw.Write(pyBytes.Length);
            bw.Write(kv.Value.Count);
            bw.Write(pyBytes);

            foreach (var (word, freq) in kv.Value)
            {
                var wordBytes = Encoding.UTF8.GetBytes(word);
                bw.Write(wordBytes.Length);
                bw.Write(freq);
                bw.Write(wordBytes);
            }
        }

        WriteIndexes(bw, sorted);
    }

    // ---------------------------------------------------------------- compile-time index build

    private static void WriteIndexes(BinaryWriter bw,
                                     List<KeyValuePair<string, List<(string Word, int Freq)>>> sorted)
    {
        int groupCount = sorted.Count;
        var pairs = new (string Prefix, int[] Refs)[groupCount];

        // Validity: which groups' pinyin splits fully into syllables (same test the engine uses).
        var valid = new bool[groupCount];
        System.Threading.Tasks.Parallel.For(0, groupCount, g =>
            valid[g] = PinyinEngine.IsDecomposable(sorted[g].Key));

        var validGids = new List<int>();
        for (int g = 0; g < groupCount; g++)
            if (valid[g]) validGids.Add(g);

        // Character pool (single chars only) and word pools (1- and 2-letter prefixes).
        var charTop = new Dictionary<string, List<TopRef>>();
        var preTop = new Dictionary<string, List<TopRef>>();
        var initials = new Dictionary<string, List<TopRef>>();
        var initialsSeen = new Dictionary<string, HashSet<string>>();

        for (int g = 0; g < groupCount; g++)
        {
            var key = sorted[g].Key;
            var vals = sorted[g].Value;

            if (valid[g])
            {
                var p1 = key.Substring(0, 1);
                AddTop(charTop, p1, vals, g, PinyinEngine.CharTop, singleOnly: true);
                AddTop(preTop, p1, vals, g, PinyinEngine.TopOne, singleOnly: false);
                if (key.Length >= 2)
                    AddTop(preTop, key.Substring(0, 2), vals, g, PinyinEngine.TopTwo, singleOnly: false);
            }

            var abbr = FuzzyPinyin.InitialsFast(key);
            if (abbr.Length == 0) continue;
            if (!initials.TryGetValue(abbr, out var list))
            {
                list = new List<TopRef>(vals.Count);
                initials[abbr] = list;
                initialsSeen[abbr] = new HashSet<string>(vals.Count, StringComparer.Ordinal);
            }
            var seen = initialsSeen[abbr];
            for (int w = 0; w < vals.Count; w++)
            {
                var word = vals[w].Word;
                if (seen.Add(word))
                {
                    list.Add(new TopRef(vals[w].Freq, word, g, w));
                    continue;
                }
                // Same word under another reading: keep the highest frequency (order-independent).
                for (int j = 0; j < list.Count; j++)
                    if (list[j].Word == word)
                    {
                        if (vals[w].Freq > list[j].Score)
                            list[j] = new TopRef(vals[w].Freq, word, g, w);
                        break;
                    }
            }
        }

        foreach (var list in charTop.Values) list.Sort(TopRefOrder);
        foreach (var list in preTop.Values) list.Sort(TopRefOrder);
        foreach (var list in initials.Values) list.Sort(TopRefOrder);

        bw.Write(1);                       // index section marker
        bw.Write(validGids.Count);
        foreach (var g in validGids) bw.Write(g);

        WritePool(bw, charTop);
        WritePool(bw, preTop);
        WritePool(bw, initials);
    }

    /// <summary>One baked candidate: the reservoir of a pool entry (group id + word index in that group).</summary>
    private readonly struct TopRef
    {
        public readonly long Score;
        public readonly string Word;
        public readonly int Gid;
        public readonly int Wid;
        public TopRef(long score, string word, int gid, int wid)
        {
            Score = score; Word = word; Gid = gid; Wid = wid;
        }
    }

    /// <summary>Same total order the engine uses: score desc, then word ordinal.</summary>
    private static int TopRefOrder(TopRef a, TopRef b)
    {
        int c = b.Score.CompareTo(a.Score);
        return c != 0 ? c : string.CompareOrdinal(a.Word, b.Word);
    }

    private static void AddTop(Dictionary<string, List<TopRef>> idx, string prefix,
                               List<(string Word, int Freq)> vals, int gid, int top, bool singleOnly)
    {
        if (!idx.TryGetValue(prefix, out var list))
            idx[prefix] = list = new List<TopRef>();
        for (int w = 0; w < vals.Count; w++)
        {
            var word = vals[w].Word;
            if (singleOnly && word.Length != 1) continue;
            long score = vals[w].Freq + (word.Length > 1 ? 10000 : 0);   // == PinyinEngine.TopKey
            if (list.Count >= top && !PinyinEngine.Precedes(score, word, list[list.Count - 1].Score,
                                                            list[list.Count - 1].Word)) continue;
            int lo = 0, hi = list.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (PinyinEngine.Precedes(list[mid].Score, list[mid].Word, score, word)) lo = mid + 1;
                else hi = mid;
            }
            list.Insert(lo, new TopRef(score, word, gid, w));
            if (list.Count > top) list.RemoveAt(list.Count - 1);
        }
    }

    private static void WritePool(BinaryWriter bw, Dictionary<string, List<TopRef>> pool)
    {
        bw.Write(pool.Count);
        foreach (var kv in pool)
        {
            var prefixBytes = Encoding.UTF8.GetBytes(kv.Key);
            bw.Write(prefixBytes.Length);
            bw.Write(prefixBytes);
            bw.Write(kv.Value.Count);
            foreach (var e in kv.Value)
            {
                bw.Write(e.Gid);
                bw.Write(e.Wid);
            }
        }
    }

    // ---------------------------------------------------------------- loading

    public static Dictionary<string, List<DictEntry>> Load(string binPath)
    {
        var result = new Dictionary<string, List<DictEntry>>();
        LoadInto(binPath, result);
        return result;
    }

    /// <summary>Fill an existing dictionary straight from the .bin -- no second copy, no per-word
    /// byte[] allocation (one whole-file buffer, decoded in place).</summary>
    public static void LoadInto(string binPath, Dictionary<string, List<DictEntry>> target)
        => LoadAll(binPath, target, out _, out _);

    /// <summary>Load the groups plus the compile-time candidate pools.
    /// <paramref name="keys"/>/<paramref name="groups"/> are indexed by the group id used inside the
    /// pool references. Returns null when the file has no index section.</summary>
    public static DictIndexBlob? LoadAll(string binPath, Dictionary<string, List<DictEntry>> target,
                                         out List<string> keys, out List<List<DictEntry>> groups)
    {
        keys = new List<string>();
        groups = new List<List<DictEntry>>();
        if (!File.Exists(binPath))
            return null;

        var bytes = File.ReadAllBytes(binPath);
        int p = 0;

        uint magic = BitConverter.ToUInt32(bytes, p); p += 4;
        if (magic != Magic)
            throw new InvalidDataException("不是有效的词库二进制文件");
        int version = BitConverter.ToInt32(bytes, p); p += 4;
        if (version != Version)
            throw new InvalidDataException("词库版本不匹配");

        int groupCount = BitConverter.ToInt32(bytes, p); p += 4;
        target.EnsureCapacity(target.Count + groupCount);
        keys.Capacity = groupCount;
        groups.Capacity = groupCount;

        for (int g = 0; g < groupCount; g++)
        {
            int pyLen = BitConverter.ToInt32(bytes, p); p += 4;
            int wordCount = BitConverter.ToInt32(bytes, p); p += 4;
            if (pyLen <= 0 || wordCount <= 0)
                throw new InvalidDataException($"第 {g} 组数据异常：pyLen={pyLen} wordCount={wordCount}");

            var py = Encoding.UTF8.GetString(bytes, p, pyLen);
            p += pyLen;

            var list = new List<DictEntry>(wordCount);
            for (int i = 0; i < wordCount; i++)
            {
                int wLen = BitConverter.ToInt32(bytes, p); p += 4;
                int freq = BitConverter.ToInt32(bytes, p); p += 4;
                var word = Encoding.UTF8.GetString(bytes, p, wLen);
                p += wLen;
                list.Add(new DictEntry { Word = word, Frequency = freq });
            }

            target[py] = list;
            keys.Add(py);
            groups.Add(list);
        }

        if (p + 4 > bytes.Length)
            return null;                                    // legacy file without baked indexes
        if (BitConverter.ToInt32(bytes, p) != 1)
            return null;
        p += 4;

        var blob = new DictIndexBlob();
        int validCount = BitConverter.ToInt32(bytes, p); p += 4;
        blob.ValidGids.Capacity = validCount;
        for (int i = 0; i < validCount; i++)
        {
            blob.ValidGids.Add(BitConverter.ToInt32(bytes, p));
            p += 4;
        }
        ReadPool(bytes, ref p, blob.CharTop);
        ReadPool(bytes, ref p, blob.PreTop);
        ReadPool(bytes, ref p, blob.Initials);
        return blob;
    }

    private static void ReadPool(byte[] bytes, ref int p, List<(string Prefix, int[] Pairs)> into)
    {
        int count = BitConverter.ToInt32(bytes, p); p += 4;
        into.Capacity = count;
        for (int i = 0; i < count; i++)
        {
            int prefixLen = BitConverter.ToInt32(bytes, p); p += 4;
            var prefix = Encoding.UTF8.GetString(bytes, p, prefixLen); p += prefixLen;
            int pairCount = BitConverter.ToInt32(bytes, p); p += 4;
            var refs = new int[pairCount * 2];
            Buffer.BlockCopy(bytes, p, refs, 0, pairCount * 8);
            p += pairCount * 8;
            into.Add((prefix, refs));
        }
    }
}
