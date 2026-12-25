using System;
using System.Collections.Generic;

namespace ImeCore.Engine;

/// <summary>
/// 打字模型 P(A|W) 的工程实现。
///
/// 文献口径：用户想打的是 W（一条合法拼音序列），实际敲出的是 A；A 由 W 经过
/// 插入 / 删除 / 替换 / 换位得到，每种操作有代价，P(A|W) ∝ exp(-cost(A→W))。
/// 微软的完整版本是从真实错误日志训练出的 2187 参数混淆矩阵（插入/删除/替换各 27×27×3）。
/// 本项目没有那种语料，所以用可解释的先验代替统计量：
///   换位      — QWERTY 上左右手交替时最常见，代价最低
///   删除      — 多打了一个键
///   邻键替换  — 手指偏移按到旁边的键
/// 这就是同一模型的无监督版本，参数含义明确、可复现，没有凭空捏造的系数。
///
/// 它不直接给候选打分 —— 那需要每个候选的拼音，而 Rime 的候选只返回文本。
/// 它生成"用户最可能想打的串"，再交给 Rime 判定是否成立，即在线拼写纠正。
/// </summary>
public static class TypingModel
{
    // 代价由文献中对错误分布的经验排序决定：换位 < 邻键 < 漏/多打
    private const double CostTranspose = 0.5;
    private const double CostAdjacentKey = 0.8;
    private const double CostDelete = 1.0;

    // QWERTY 物理相邻键（含左右手交界处），只收水平/斜向紧邻的键
    private static readonly Dictionary<char, string> AdjacentKeys = new()
    {
        ['q'] = "wa", ['w'] = "qeas", ['e'] = "wrsd", ['r'] = "etdf",
        ['t'] = "ryfg", ['y'] = "tugh", ['u'] = "yijh", ['i'] = "uokj",
        ['o'] = "iplk", ['p'] = "ol",
        ['a'] = "qwsz", ['s'] = "awedxz", ['d'] = "serfcx", ['f'] = "drtgvc",
        ['g'] = "ftyhbv", ['h'] = "gyujnb", ['j'] = "huikmn", ['k'] = "jiolm",
        ['l'] = "kop",
        ['z'] = "asx", ['x'] = "zsdc", ['c'] = "xdfv", ['v'] = "cfgb",
        ['b'] = "vghn", ['n'] = "bhjm", ['m'] = "njk",
    };

    /// <summary>一条纠正假设：把用户敲的串改成 Input，代价 Cost（越小越可能）。</summary>
    public readonly record struct Correction(string Input, double Cost);

    /// <summary>
    /// 生成"用户最可能想打的串"，按代价升序。只做单次编辑 —— 两次以上的编辑
    /// 组合爆炸且正确率骤降，文献里也是把多编辑放在候选重排阶段处理。
    /// </summary>
    public static List<Correction> Propose(string typed, int max = 12)
    {
        var output = new List<Correction>(max);
        if (string.IsNullOrEmpty(typed)) return output;
        // 太短没有纠正价值（Rime 自己就能兜），太长组合太多、延迟不可控
        if (typed.Length < 3 || typed.Length > 24) return output;

        var seen = new HashSet<string>(StringComparer.Ordinal) { typed };
        var all = new List<Correction>(96);

        for (int i = 0; i < typed.Length; i++)
        {
            // 换位：键序打反
            if (i + 1 < typed.Length && typed[i] != typed[i + 1])
            {
                var s = string.Concat(typed.AsSpan(0, i), typed.AsSpan(i + 1, 1), typed.AsSpan(i, 1), typed.AsSpan(i + 2));
                if (seen.Add(s)) all.Add(new Correction(s, CostTranspose));
            }

            // 删除：多敲了一个键（删完仍要够长才有意义）
            if (typed.Length - 1 >= 3)
            {
                var s = typed.Remove(i, 1);
                if (seen.Add(s)) all.Add(new Correction(s, CostDelete));
            }

            // 邻键替换：手指偏移
            if (AdjacentKeys.TryGetValue(typed[i], out var adj))
            {
                foreach (char n in adj)
                {
                    var s = string.Concat(typed.AsSpan(0, i), n.ToString(), typed.AsSpan(i + 1));
                    if (seen.Add(s)) all.Add(new Correction(s, CostAdjacentKey));
                }
            }
        }

        all.Sort((a, b) => a.Cost.CompareTo(b.Cost));
        for (int i = 0; i < all.Count && output.Count < max; i++) output.Add(all[i]);
        return output;
    }

    /// <summary>P(A|W) 的对数形式，供需要打分的地方使用（代价取负）。</summary>
    public static double LogProbability(double cost) => -cost;
}
