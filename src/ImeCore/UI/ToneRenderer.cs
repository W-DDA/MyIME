using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ImeCore.Engine;

namespace ImeCore.UI;

/// <summary>
/// Renders the composing pinyin string the way Microsoft Pinyin does: with tone marks on each
/// syllable and apostrophes between them (jintiantianqi -> jīn'tiān'tiān'qì).
///
/// Three tiers, most accurate first:
///   1. the exact input string is a known word's reading      (tone.txt)
///   2. the best candidate segments into words we know        (word_tone.txt)
///   3. every syllable falls back to its most common reading  (tone_syl.txt)
/// Tier 2 is what keeps 今天天气 right even though the whole string is not a dictionary word.
/// </summary>
public static class ToneRenderer
{
    private static readonly object Gate = new();
    private static bool _loaded;
    private static Dictionary<string, string>? _whole;
    private static Dictionary<string, string>? _word;
    private static Dictionary<string, string>? _syl;

    private static void Ensure()
    {
        if (_loaded) return;
        lock (Gate)
        {
            if (_loaded) return;
            var dir = AppContext.BaseDirectory;
            _whole = Load(Path.Combine(dir, "tone.txt"));
            _word = Load(Path.Combine(dir, "word_tone.txt"));
            _syl = Load(Path.Combine(dir, "tone_syl.txt"));
            _loaded = true;
        }
    }

    /// <summary>Longest-match syllable split using the tone_syl table's key set (no fuzzy-pinyin dependency).</summary>
    private static List<string> SplitSyllables(string pinyin)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(pinyin)) return result;
        if (_syl == null || _syl.Count == 0)
        {
            for (int k = 0; k < pinyin.Length; k++) result.Add(pinyin[k].ToString());
            return result;
        }

        int i = 0;
        while (i < pinyin.Length)
        {
            int take = 0;
            int max = Math.Min(6, pinyin.Length - i);
            for (int len = max; len >= 1; len--)
            {
                if (_syl.ContainsKey(pinyin.Substring(i, len))) { take = len; break; }
            }
            if (take == 0) take = 1;
            result.Add(pinyin.Substring(i, take));
            i += take;
        }
        return result;
    }

    private static Dictionary<string, string>? Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in File.ReadLines(path, Encoding.UTF8))
            {
                int tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                d[line[..tab]] = line[(tab + 1)..];
            }
            return d;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Tone-annotated form of <paramref name="pinyin"/>, or the input unchanged when it is
    /// not plain ascii pinyin. <paramref name="bestCandidate"/> is the current first candidate and is
    /// used to pick the right reading for polyphones.</summary>
    public static string Render(string pinyin, string? bestCandidate)
    {
        if (string.IsNullOrEmpty(pinyin) || !IsPinyinLetters(pinyin)) return pinyin;
        Ensure();

        if (_whole != null && _whole.TryGetValue(pinyin, out var whole))
            return Spaced(whole);

        int need = SplitSyllables(pinyin).Count;
        if (need > 0 && !string.IsNullOrEmpty(bestCandidate))
        {
            var seg = Segment(bestCandidate);
            if (seg != null && SplitSyllables(Stripped(seg)).Count == need)
                return Spaced(seg);
        }

        if (_syl != null)
        {
            var syls = SplitSyllables(pinyin);
            if (syls.Count > 0)
            {
                var sb = new List<string>(syls.Count);
                foreach (var s in syls)
                    sb.Add(_syl.TryGetValue(s, out var t) ? t : s);
                return string.Join("'", sb);
            }
        }
        return pinyin;
    }

    /// <summary>Longest-match segmentation of a Chinese candidate into known words, each replaced by
    /// its toned reading. Returns null as soon as a run cannot be resolved.</summary>
    private static string? Segment(string text)
    {
        if (_word == null) return null;
        var parts = new List<string>(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            string? hit = null;
            for (int len = Math.Min(4, text.Length - i); len >= 1; len--)
            {
                var w = text.Substring(i, len);
                if (_word.TryGetValue(w, out var t)) { hit = t; i += len; break; }
            }
            if (hit == null) return null;
            parts.Add(hit);
        }
        return string.Join(" ", parts);
    }

    private static string Stripped(string withTones)
    {
        var sb = new StringBuilder(withTones.Length);
        foreach (var ch in withTones)
        {
            if (ch == ' ' || ch == '\'') continue;
            var plain = Strip(ch);
            if (plain != '\0') sb.Append(plain);
        }
        return sb.ToString();
    }

    private static readonly Dictionary<char, char> ToneToBase = new()
    {
        ['ā'] = 'a', ['á'] = 'a', ['ǎ'] = 'a', ['à'] = 'a',
        ['ē'] = 'e', ['é'] = 'e', ['ě'] = 'e', ['è'] = 'e',
        ['ī'] = 'i', ['í'] = 'i', ['ǐ'] = 'i', ['ì'] = 'i',
        ['ō'] = 'o', ['ó'] = 'o', ['ǒ'] = 'o', ['ò'] = 'o',
        ['ū'] = 'u', ['ú'] = 'u', ['ǔ'] = 'u', ['ù'] = 'u',
        ['ǖ'] = 'v', ['ǘ'] = 'v', ['ǚ'] = 'v', ['ǜ'] = 'v', ['ü'] = 'v',
    };

    // Plain letters pass through unchanged; only the accented vowels need mapping back.
    private static char Strip(char c) => ToneToBase.TryGetValue(c, out var b) ? b : c;

    /// <summary>Microsoft shows syllables separated by apostrophes; our tables store spaces.</summary>
    private static string Spaced(string toned) => toned.Replace(' ', '\'');

    private static bool IsPinyinLetters(string s)
    {
        foreach (var c in s) if (!(c >= 'a' && c <= 'z')) return false;
        return true;
    }
}