using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ImeCore.Engine;

/// <summary>
/// Dictionary pre-compiler: converts the text dictionary into binary to speed up loading.
/// </summary>
public static class DictCompiler
{
    private const uint Magic = 0x44454D49; // "IMED"
    private const int Version = 3;          // Bumped version; old .bin files are incompatible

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
            kv.Value.Sort((a, b) => b.Freq.CompareTo(a.Freq));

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
    }

    public static Dictionary<string, List<DictEntry>> Load(string binPath)
    {
        var result = new Dictionary<string, List<DictEntry>>();
        LoadInto(binPath, result);
        return result;
    }

    /// <summary>Fill an existing dictionary straight from the .bin -- no second copy, no per-word
    /// byte[] allocation (one whole-file buffer, decoded in place).</summary>
    public static void LoadInto(string binPath, Dictionary<string, List<DictEntry>> target)
    {
        if (!File.Exists(binPath))
            return;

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
        }
    }
}