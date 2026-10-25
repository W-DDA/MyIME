using System;
using System.Collections.Generic;
using System.Text;

namespace ImeCore.Engine;

/// <summary>Shuangpin (double-pinyin) scheme.</summary>
public enum ShuangpinScheme
{
    /// <summary>Xiaohe Shuangpin (default).</summary>
    Xiaohe = 1,
    /// <summary>Microsoft Shuangpin (ing on the ';' key).</summary>
    Microsoft = 2,
    /// <summary>Sogou Shuangpin (same key layout as Microsoft; ing on the ';' key).</summary>
    Sogou = 3,
    /// <summary>Ziranma Shuangpin.</summary>
    Ziranma = 4,
}

/// <summary>
/// Shuangpin engine: compresses each syllable into two keys (initial key + final key),
/// supporting four schemes: Xiaohe / Microsoft / Sogou / Ziranma.
/// Key layout is derived from the official Rime implementations
/// (Xiaohe clover-flypy, Microsoft double_pinyin_mspy, Sogou shares the Microsoft table,
/// Ziranma double_pinyin_zrm).
/// Initials (all schemes): zh->v, ch->i, sh->u; other single-letter initials use themselves.
/// </summary>
public static class Shuangpin
{
    /// <summary>Per-scheme "final -> key". 'ü' is always written as u.</summary>
    private static readonly Dictionary<ShuangpinScheme, Dictionary<string, char>> FinalKey = BuildFinalKeys();

    // Single-letter initials
    private const string SingleInitials = "bpmfdtnlgkhjqxrywzs";

    private static Dictionary<ShuangpinScheme, Dictionary<string, char>> BuildFinalKeys()
    {
        var map = new Dictionary<ShuangpinScheme, Dictionary<string, char>>();
        map[ShuangpinScheme.Xiaohe] = new Dictionary<string, char>
        {
            ["a"] = 'a', ["o"] = 'o', ["e"] = 'e', ["i"] = 'i', ["u"] = 'u', ["ü"] = 'v',
            ["ai"] = 'd', ["ei"] = 'w', ["ao"] = 'c', ["ou"] = 'z',
            ["an"] = 'j', ["en"] = 'f', ["ang"] = 'h', ["eng"] = 'g',
            ["ia"] = 'x', ["ua"] = 'x', ["iao"] = 'n', ["ie"] = 'p', ["iu"] = 'q',
            ["in"] = 'b', ["ing"] = 'k', ["iong"] = 's', ["ian"] = 'm', ["iang"] = 'l',
            ["uo"] = 'o', ["uai"] = 'k', ["ui"] = 'v', ["un"] = 'y', ["uan"] = 'r', ["uang"] = 'l',
            ["ong"] = 's', ["üe"] = 't', ["ün"] = 'y',
        };
        map[ShuangpinScheme.Microsoft] = new Dictionary<string, char>
        {
            ["a"] = 'a', ["o"] = 'o', ["e"] = 'e', ["i"] = 'i', ["u"] = 'u',
            ["ai"] = 'l', ["ei"] = 'z', ["ao"] = 'k', ["ou"] = 'b',
            ["an"] = 'j', ["en"] = 'f', ["ang"] = 'h', ["eng"] = 'g', ["ong"] = 's', ["ing"] = ';',
            ["uo"] = 'o', ["ua"] = 'w', ["ia"] = 'w', ["uan"] = 'r', ["er"] = 'r',
            ["uai"] = 'y', ["ü"] = 'y', ["ui"] = 'v', ["un"] = 'p', ["ün"] = 'p',
            ["uang"] = 'd', ["iang"] = 'd', ["üe"] = 't',
            ["iu"] = 'q', ["ie"] = 'x', ["iao"] = 'c', ["ian"] = 'm', ["in"] = 'n', ["iong"] = 's',
        };
        map[ShuangpinScheme.Sogou] = new Dictionary<string, char>(map[ShuangpinScheme.Microsoft]);
        map[ShuangpinScheme.Ziranma] = new Dictionary<string, char>
        {
            ["a"] = 'a', ["o"] = 'o', ["e"] = 'e', ["i"] = 'i', ["u"] = 'u',
            ["ai"] = 'l', ["ei"] = 'z', ["ao"] = 'k', ["ou"] = 'b',
            ["an"] = 'j', ["en"] = 'f', ["ang"] = 'h', ["eng"] = 'g', ["ong"] = 's', ["iong"] = 's',
            ["ing"] = 'y', ["uai"] = 'y', ["ü"] = 'y', ["ua"] = 'w', ["ia"] = 'w',
            ["uan"] = 'r', ["er"] = 'r', ["üe"] = 't', ["ui"] = 'v',
            ["un"] = 'p', ["ün"] = 'p', ["uang"] = 'd', ["iang"] = 'd', ["uo"] = 'o',
            ["iu"] = 'q', ["ie"] = 'x', ["iao"] = 'c', ["ian"] = 'm', ["in"] = 'n',
        };
        return map;
    }

    /// <summary>Whether a scheme puts "ing" on the ';' key (Microsoft/Sogou);
    /// in that case ';' must be treated as a Shuangpin letter.</summary>
    public static bool UsesSemicolon(ShuangpinScheme s)
        => s == ShuangpinScheme.Microsoft || s == ShuangpinScheme.Sogou;

    /// <summary>Split a syllable into (initial, final); the initial is empty for zero-initial syllables.
    /// The final is normalized to u.</summary>
    public static (string Initial, string Final) SplitInitialFinal(string syl)
    {
        if (string.IsNullOrEmpty(syl)) return ("", "");
        if (syl.Length > 2 && (syl.StartsWith("zh") || syl.StartsWith("ch") || syl.StartsWith("sh")))
        {
            var fin = syl.Substring(2);
            return (syl.Substring(0, 2), NormalizeFinal(syl.Substring(0, 2), fin));
        }
        char c = syl[0];
        if (syl.Length > 1 && SingleInitials.Contains(c))
        {
            var init = c.ToString();
            return (init, NormalizeFinal(init, syl.Substring(1)));
        }
        return ("", NormalizeFinal("", syl));
    }

    private static string NormalizeFinal(string init, string fin)
    {
        if (fin == "v") return "ü";                       // The dictionary may use v for u
        if (init.Length == 1 && "jqxy".Contains(init) && fin == "u")
            return "ü";                                    // In ju/qu/xu/yu the u is actually u-umlaut
        return fin;
    }

    /// <summary>Encode a single syllable into a Shuangpin code (two keys). Returns empty string if it cannot be encoded.</summary>
    public static string EncodeSyllable(string syl, ShuangpinScheme scheme)
    {
        var fk = FinalKey[scheme];
        var (init, fin) = SplitInitialFinal(syl);
        if (fin.Length == 0) return "";
        char ik = init.Length == 0 ? '\0' : init switch
        {
            "zh" => 'v', "ch" => 'i', "sh" => 'u', _ => init[0],
        };

        if (ik == '\0')
        {
            // Zero-initial syllables (rules differ per scheme)
            if (scheme == ShuangpinScheme.Microsoft || scheme == ShuangpinScheme.Sogou)
            {
                // Prefix 'o' + final key (oa=a, oo=o, oe=e, ol=ai, oj=an, oh=ang, ok=ao, oz=ei, of=en, og=eng, or=er, ob=ou)
                if (!fk.TryGetValue(fin, out var mk)) return "";
                return "o" + mk;
            }
            // Xiaohe / Ziranma: single finals a/o/e are doubled; two-letter finals are kept as-is;
            // ang/eng use the first letter + final key
            if (fin == "a" || fin == "o" || fin == "e") return fin + fin;
            if (fin.Length == 2 && fin != "er") return fin;   // ai ei ao ou an en er(Xiaohe)…
            if (fin == "ang") return "ah";
            if (fin == "eng") return "eg";
            if (fin == "er") return "er";
            if (fk.TryGetValue(fin, out var zk)) return fin[0].ToString() + zk;
            return "";
        }

        if (!fk.TryGetValue(fin, out var fk2)) return "";
        return ik.ToString() + fk2;
    }

    /// <summary>Collect all syllables from a batch of pinyin keys (full pinyin strings, e.g. nihao) and build
    /// a "Shuangpin code -> syllable" decode table for the given scheme.</summary>
    public static Dictionary<string, string> BuildDecodeTable(IEnumerable<string> pinyinKeys, ShuangpinScheme scheme)
    {
        var decode = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in pinyinKeys)
        {
            var syls = FuzzyPinyin.SplitIntoSyllables(key);
            if (syls.Count == 0) continue;
            foreach (var s in syls)
            {
                if (s.Length == 0) continue;
                var code = EncodeSyllable(s, scheme);
                if (code.Length != 2) continue;
                decode.TryAdd(code, s);
            }
        }
        return decode;
    }

    /// <summary>Decode a Shuangpin code string into a full pinyin string;
    /// returns null if any pair fails to decode or the length is odd.</summary>
    public static string? Decode(string code, IReadOnlyDictionary<string, string> decodeTable)
    {
        if (code.Length == 0 || (code.Length & 1) != 0) return null;
        var sb = new StringBuilder();
        for (int i = 0; i < code.Length; i += 2)
        {
            if (!decodeTable.TryGetValue(code.Substring(i, 2), out var syl)) return null;
            sb.Append(syl);
        }
        return sb.ToString();
    }
}
