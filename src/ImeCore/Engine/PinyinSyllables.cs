using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ImeCore.Engine;

/// <summary>
/// 普通话无调音节表 + "这串能被合法音节覆盖多少"的判定。
///
/// 音节集合不写死在代码里，而是从当前词库的注音列抽取（词库每条都带 `词\tzhong guo\t权重`），
/// 首次抽取后缓存成纯文本，换词库就跟着换 —— 这样模型和词库永远同源。
///
/// 用途：区分"用户打错了"和"这串本来就是英文/本来合法"。
///   nihap        -> ni + ha(p 不合法)，覆盖率 0.8  => 打错了
///   nihao        -> ni + hao，覆盖率 1.0            => 合法，不许改
///   hello        -> h 不是音节，覆盖率 0，但有英文候选 => 英文，不许改
/// </summary>
public static class PinyinSyllables
{
    private static HashSet<string> _set = new(StringComparer.Ordinal);
    private static volatile bool _ready;

    /// <summary>音节表是否可用。未就绪时调用方一律按"合法"处理，宁可不纠错也不误伤。</summary>
    public static bool Ready => _ready;

    public static int Count => _set.Count;

    /// <summary>
    /// 加载音节表：优先读缓存；没有缓存就扫词库注音列并写缓存。
    /// 在后台线程调用，扫 15 MB 词库约 1-2 秒。
    /// </summary>
    public static void Load(string dictPath, string cachePath)
    {
        try
        {
            if (File.Exists(cachePath))
            {
                var set = new HashSet<string>(StringComparer.Ordinal);
                foreach (var line in File.ReadAllLines(cachePath, Encoding.UTF8))
                {
                    var t = line.Trim();
                    if (t.Length > 0) set.Add(t);
                }
                // 小于 100 个说明文件被截断或写坏，当作没有缓存
                if (set.Count > 100)
                {
                    _set = set;
                    _ready = true;
                    return;
                }
            }

            if (!File.Exists(dictPath)) return;
            var collected = new HashSet<string>(StringComparer.Ordinal);
            using (var reader = new StreamReader(dictPath, Encoding.UTF8))
            {
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    int tab = line.IndexOf('\t');
                    if (tab <= 0) continue;                       // 头部 yaml 行没有 tab
                    var rest = line.Substring(tab + 1);
                    int tab2 = rest.IndexOf('\t');
                    if (tab2 >= 0) rest = rest.Substring(0, tab2); // 去掉权重列
                    foreach (var syl in rest.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        collected.Add(syl.Trim());
                }
            }
            if (collected.Count <= 100) return;

            _set = collected;
            _ready = true;

            var dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllLines(cachePath, collected, new UTF8Encoding(false));
        }
        catch
        {
            // 音节表只是加分项，读失败就退化成"不纠错"，不能影响输入法本身
        }
    }

    /// <summary>
    /// 从左到右用动态规划求最长的"完全由合法音节组成"的前缀长度 / 总长。
    /// 1.0 表示整串都是合法拼音；小于 1 表示中间有切不开的片段，是错拼的信号。
    /// </summary>
    public static double Coverage(string typed)
    {
        if (!_ready || string.IsNullOrEmpty(typed)) return 1.0;
        int n = typed.Length;
        var reach = new bool[n + 1];
        reach[0] = true;
        int best = 0;
        for (int i = 1; i <= n; i++)
        {
            // 最长音节是 zhuang/chuang/shuang 共 6 个字母
            for (int len = 1; len <= 6 && len <= i; len++)
            {
                if (!reach[i - len]) continue;
                if (_set.Contains(typed.Substring(i - len, len)))
                {
                    reach[i] = true;
                    best = i;
                    break;
                }
            }
        }
        return best / (double)n;
    }

    /// <summary>整串是否完全由合法音节组成。</summary>
    public static bool IsFullPinyin(string typed) => Coverage(typed) >= 1.0;
}
