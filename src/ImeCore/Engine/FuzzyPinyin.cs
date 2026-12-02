using System;
using System.Collections.Generic;
using System.Text;

namespace ImeCore.Engine;

/// <summary>
/// Fuzzy Pinyin -- a standard feature of commercial input methods.
/// Expands one syllable into a set of fuzzy-equivalent syllables by "initial equivalence + final
/// equivalence" rules, so the engine can hit both the reading the user actually typed and common
/// confusable readings during dictionary lookup.
///
/// Equivalence rules (toggleable; controlled by the engine's FuzzyEnabled):
///   Initials: zh<->z, ch<->c, sh<->s, n<->l, f<->h, r<->l, g<->k
///   Finals  : an<->ang, en<->eng, in<->ing, uan<->uang, ian<->iang
/// e.g. Expand("nan") = {nan, nang, lan, lang}; Expand("seng") = {seng, sheng, sen}, etc.
/// </summary>
public static class FuzzyPinyin
{
    // Initials (longest first, so zh/ch/sh match first)
    private static readonly string[] Inits =
    {
        "zh", "ch", "sh", "b", "p", "m", "f", "d", "t", "n", "l",
        "g", "k", "h", "j", "q", "x", "r", "z", "c", "s", "y", "w"
    };

    // Initial equivalence groups (including self)
    private static readonly Dictionary<string, string[]> InitGroups = new()
    {
        ["z"]  = new[] { "z", "zh" },
        ["zh"] = new[] { "z", "zh" },
        ["c"]  = new[] { "c", "ch" },
        ["ch"] = new[] { "c", "ch" },
        ["s"]  = new[] { "s", "sh" },
        ["sh"] = new[] { "s", "sh" },
        ["n"]  = new[] { "n", "l" },
        ["l"]  = new[] { "n", "l" },
        ["f"]  = new[] { "f", "h" },
        ["h"]  = new[] { "f", "h" },
        ["r"]  = new[] { "r", "l" },
        ["g"]  = new[] { "g", "k" },
        ["k"]  = new[] { "g", "k" },
    };

    // Final equivalence groups (including self). Matched longest-first
    // (prefers ing/iang/uang/eng, etc.).
    private static readonly KeyValuePair<string, string[]>[] FinalGroups =
    {
        new("ing",  new[] { "in", "ing" }),
        new("iang", new[] { "ian", "iang" }),
        new("uang", new[] { "uan", "uang" }),
        new("ian",  new[] { "ian", "iang" }),
        new("uan",  new[] { "uan", "uang" }),
        new("ang",  new[] { "an", "ang" }),
        new("eng",  new[] { "en", "eng" }),
        new("an",   new[] { "an", "ang" }),
        new("en",   new[] { "en", "eng" }),
        new("in",   new[] { "in", "ing" }),
    };

    private static readonly Dictionary<string, string[]> FinalGroupsMap = BuildFinalMap();

    private static Dictionary<string, string[]> BuildFinalMap()
    {
        var m = new Dictionary<string, string[]>();
        foreach (var kv in FinalGroups)
            m[kv.Key] = kv.Value;
        return m;
    }

    /// <summary>
    /// Return the fuzzy-equivalent set of a single syllable (including itself),
    /// keeping only legal syllables. If it cannot be decomposed (not a single syllable),
    /// return only itself.
    /// </summary>
    public static List<string> Expand(string syllable)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(syllable)) return result;

        string init = "", fin = syllable;
        // Longest initial match first
        for (int k = 0; k < Inits.Length; k++)
        {
            if (syllable.StartsWith(Inits[k], StringComparison.Ordinal))
            {
                init = Inits[k];
                fin = syllable.Substring(Inits[k].Length);
                break;
            }
        }

        var inits = InitGroups.TryGetValue(init, out var ig) ? ig : new[] { init };
        // Final: longest-suffix match
        string fKey = fin;
        var finals = new[] { fin };
        foreach (var kv in FinalGroups)
        {
            if (fin.EndsWith(kv.Key, StringComparison.Ordinal))
            {
                fKey = kv.Key;
                finals = FinalGroupsMap[kv.Key];
                break;
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var i in inits)
        {
            foreach (var f in finals)
            {
                string cand = (i.Length > 0) ? i + f : f;
                // Only keep a candidate when both the current final and the fuzzy final are legal
                if (SyllableTable.IsSyllable(cand) && seen.Add(cand))
                    result.Add(cand);
            }
        }

        if (result.Count == 0)
            result.Add(syllable); // No fuzzy equivalent; keep the original syllable
        return result;
    }

    /// <summary>
    /// Initial-letter abbreviation of a pinyin string, computed without allocating a syllable list
    /// or substrings (same greedy longest-match as SplitIntoSyllables). Returns "" when the string
    /// cannot be fully split. Used by the startup index build, where the allocation-free path matters.
    /// </summary>
    public static string InitialsFast(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        int pos = 0, n = s.Length;
        var sb = new StringBuilder(8);
        while (pos < n)
        {
            int matched = 0;
            for (int len = Math.Min(6, n - pos); len >= 1; len--)
            {
                if (SyllableTable.IsSyllable(s.AsSpan(pos, len)))
                {
                    matched = len;
                    break;
                }
            }
            if (matched == 0) return "";
            sb.Append(s[pos]);
            pos += matched;
        }
        return sb.ToString();
    }

    /// <summary>
    /// Greedily split a pinyin string into a single-syllable sequence;
    /// returns empty if it cannot be fully split.
    /// </summary>
    public static List<string> SplitIntoSyllables(string s)
    {
        var syls = new List<string>();
        int pos = 0, n = s.Length;
        while (pos < n)
        {
            int matched = 0;
            // At most 6 characters per syllable; try longest first
            for (int len = Math.Min(6, n - pos); len >= 1; len--)
            {
                if (SyllableTable.IsSyllable(s.Substring(pos, len)))
                {
                    matched = len;
                    break;
                }
            }
            if (matched == 0)
                return new List<string>(); // Cannot split
            syls.Add(s.Substring(pos, matched));
            pos += matched;
        }
        return syls;
    }

    /// <summary>
    /// Return the fuzzy-variant set of a pinyin segment (single or multi syllable), including itself.
    /// Caps the variant count to prevent explosion.
    /// </summary>
    public static List<string> FuzzyVariants(string seg)
    {
        var syls = SplitIntoSyllables(seg);
        if (syls.Count == 0)
            return new List<string> { seg };

        var variants = new List<string> { "" };
        foreach (var syl in syls)
        {
            var opts = Expand(syl);
            var next = new List<string>();
            foreach (var v in variants)
                foreach (var o in opts)
                    if (next.Count < 128)
                        next.Add(v + o);
            variants = next;
            if (variants.Count == 0) break;
        }
        if (variants.Count == 0)
            return new List<string> { seg };
        return variants;
    }
}
