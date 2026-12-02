using System.Collections.Generic;

namespace ImeCore.Engine;

/// <summary>
/// Legal pinyin syllable table (single syllables only).
/// When segmenting, the input is only cut into individual standard syllables; word-level Viterbi
/// then handles word grouping. This avoids mistaking multi-syllable phrases like
/// "beijing" / "woaibeijing" for a single syllable, which would break segmentation.
/// </summary>
public static class SyllableTable
{
    // Note: static fields initialize in textual order, so the array must be declared before the HashSet.
    private static readonly string[] BasicSyllables =
    {
        "a","ai","an","ang","ao","ba","bai","ban","bang","bao","bei","ben","beng","bi","bian","biao","bie","bin","bing","bo","bu",
        "ca","cai","can","cang","cao","ce","cen","ceng","cha","chai","chan","chang","chao","che","chen","cheng","chi","chong","chou","chu","chui","chun","chuo","ci","cong","cou","cu","cuan","cui","cun","cuo",
        "da","dai","dan","dang","dao","de","dei","deng","di","dian","diao","die","ding","diu","dong","dou","du","duan","dui","dun","duo",
        "e","ei","en","eng","er","fa","fan","fang","fei","fen","feng","fo","fou","fu",
        "ga","gai","gan","gang","gao","ge","gei","gen","geng","gong","gou","gu","gua","guai","guan","guang","gui","gun","guo",
        "ha","hai","han","hang","hao","he","hei","hen","heng","hong","hou","hu","hua","huai","huan","huang","hui","hun","huo",
        "ji","jia","jian","jiang","jiao","jie","jin","jing","jiong","jiu","ju","juan","jue","jun",
        "ka","kai","kan","kang","kao","ke","ken","keng","kong","kou","ku","kua","kuai","kuan","kuang","kui","kun","kuo",
        "la","lai","lan","lang","lao","le","lei","leng","li","lia","lian","liang","liao","lie","lin","ling","liu","long","lou","lu","luan","lun","luo","lv","lve",
        "ma","mai","man","mang","mao","me","mei","men","meng","mi","mian","miao","mie","min","ming","miu","mo","mou","mu",
        "na","nai","nan","nang","nao","ne","nei","nen","neng","ni","nian","niang","niao","nie","nin","ning","niu","nong","nou","nu","nuan","nuo","nv","nve",
        "o","ou","pa","pai","pan","pang","pao","pei","pen","peng","pi","pian","piao","pie","pin","ping","po","pou","pu",
        "qi","qia","qian","qiang","qiao","qie","qin","qing","qiong","qiu","qu","quan","que","qun",
        "ran","rang","rao","re","ren","reng","ri","rong","rou","ru","ruan","rui","run","ruo",
        "sa","sai","san","sang","sao","se","sen","seng","sha","shai","shan","shang","shao","she","shen","sheng","shi","shou","shu","shua","shuai","shuan","shuang","shui","shun","shuo","si","song","sou","su","suan","sui","sun","suo",
        "ta","tai","tan","tang","tao","te","teng","ti","tian","tiao","tie","ting","tong","tou","tu","tuan","tui","tun","tuo",
        "wa","wai","wan","wang","wei","wen","weng","wo","wu",
        "xi","xia","xian","xiang","xiao","xie","xin","xing","xiong","xiu","xu","xuan","xue","xun",
        "ya","yan","yang","yao","ye","yi","yin","ying","yo","yong","you","yu","yuan","yue","yun",
        "za","zai","zan","zang","zao","ze","zei","zen","zeng","zha","zhai","zhan","zhang","zhao","zhe","zhei","zhen","zheng","zhi","zhong","zhou","zhu","zhua","zhuai","zhuan","zhuang","zhui","zhun","zhuo","zi","zong","zou","zu","zuan","zui","zun","zuo"
    };

    private static readonly HashSet<string> Syllables = new(BasicSyllables);

    // Hash bucket of the legal syllables, so a char span can be tested without allocating a
    // substring -- the dictionary loader runs this millions of times at startup.
    private static readonly Dictionary<int, List<string>> ByHash = BuildByHash();

    private static Dictionary<int, List<string>> BuildByHash()
    {
        var d = new Dictionary<int, List<string>>(BasicSyllables.Length * 2);
        foreach (var s in BasicSyllables)
        {
            int h = SpanHash(s);
            (d.TryGetValue(h, out var list) ? list : d[h] = new List<string>()).Add(s);
        }
        return d;
    }

    private static int SpanHash(ReadOnlySpan<char> s)
    {
        unchecked
        {
            uint h = 2166136261;
            foreach (var c in s)
            {
                h ^= (uint)c;
                h *= 16777619;
            }
            return (int)h;
        }
    }

    /// <summary>Span version of <see cref="IsSyllable(string)"/>: no substring allocation.</summary>
    public static bool IsSyllable(ReadOnlySpan<char> s)
    {
        if (s.Length == 0 || s.Length > 6) return false;
        var bucket = ByHash.TryGetValue(SpanHash(s), out var list) ? list : null;
        if (bucket == null) return false;
        foreach (var cand in bucket)
            if (cand.Length == s.Length && cand.AsSpan().SequenceEqual(s))
                return true;
        return false;
    }

    /// <summary>The legal single syllables (all of them are drawn from the standard table).</summary>
    public static IReadOnlyCollection<string> All => Syllables;

    /// <summary>
    /// Add to the standard single-syllable set. Multi-syllable phrase pinyin (length &gt; 6) is
    /// never included; it only participates in word matching, not syllable segmentation.
    /// </summary>
    public static void BuildFromDict(IEnumerable<string> pinyins)
    {
        // Only add dictionary pinyin that is "already a standard single syllable"
        // (to avoid missing legal single syllables outside the hand-written table).
        foreach (var py in pinyins)
        {
            if (py.Length >= 1 && py.Length <= 6 && IsStandardSingle(py))
                Syllables.Add(py);
        }
    }

    private static bool IsStandardSingle(string s) => BasicSyllables.Contains(s);

    public static bool IsSyllable(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        return Syllables.Contains(s);
    }

    /// <summary>Whether s is a "prefix" of some legal syllable (an intermediate state while still composing pinyin).</summary>
    public static bool IsPrefix(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        foreach (var syl in Syllables)
            if (syl.StartsWith(s)) return true;
        return false;
    }
}
