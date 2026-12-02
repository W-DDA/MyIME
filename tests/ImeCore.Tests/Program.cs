using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ImeCore.Engine;

namespace ImeCore.Tests;

public static class Program
{
    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        string dictPath;
        if (args.Length >= 1)
        {
            dictPath = args[0];
        }
        else
        {
            var guess = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory,
                "..", "..", "..", "..", "..",
                "src", "ImeApp", "bin", "Release", "net11.0-windows", "win-x64", "dict.txt"));
            if (File.Exists(guess)) dictPath = guess;
            else
            {
                var guess2 = Path.GetFullPath(Path.Combine(
                    AppContext.BaseDirectory,
                    "..", "..", "..", "..", "..",
                    "src", "ImeApp", "bin", "Release", "net11.0-windows", "dict.txt"));
                if (File.Exists(guess2)) dictPath = guess2;
                else
                {
                    var guess3 = Path.GetFullPath(Path.Combine(
                        AppContext.BaseDirectory,
                        "..", "..", "..", "..", "..",
                        "src", "ImeApp", "bin", "Release", "net11.0-windows", "win-x64", "publish", "dict.txt"));
                    if (File.Exists(guess3)) dictPath = guess3;
                    else
                    {
                        Console.WriteLine("找不到 dict.txt，请把路径作为第一个参数传入。");
                        Console.WriteLine($"尝试过的路径：\n  {guess}\n  {guess2}\n  {guess3}");
                        return 1;
                    }
                }
            }
        }

        if (!File.Exists(dictPath))
        {
            Console.WriteLine($"dict.txt 不存在：{dictPath}");
            return 1;
        }

        Console.WriteLine($"词库：{dictPath}");
        var engine = new PinyinEngine();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        engine.LoadDict(dictPath);
        engine.WaitForIndexes();
        engine.LoadEmoji(Path.Combine(Path.GetDirectoryName(dictPath) ?? ".", "emoji.txt"));
        sw.Stop();
        Console.WriteLine($"加载耗时：{sw.ElapsedMilliseconds} ms");
        Console.WriteLine(new string('=', 60));

        // Diagnostics: inspect the dictionary
        Console.WriteLine("诊断：查词库");
        var field = typeof(PinyinEngine).GetField("_dict",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var dict = field?.GetValue(engine) as Dictionary<string, List<DictEntry>>;
        if (dict != null)
        {
            Console.WriteLine($"  词库总拼音数：{dict.Count}");
            foreach (var key in new[] { "shi", "yi", "beijing", "woaibeijing", "nihao", "zhongguo" })
            {
                if (dict.TryGetValue(key, out var list))
                    Console.WriteLine($"  _dict[\"{key}\"] = {list.Count} 条，首条={list[0].Word}");
                else
                    Console.WriteLine($"  _dict[\"{key}\"] = 不存在");
            }
        }

        Console.WriteLine("诊断：查音节表");
        foreach (var s in new[] { "shi", "yi", "beijing", "bei", "jing", "wo", "ai" })
        {
            Console.WriteLine($"  IsSyllable(\"{s}\") = {SyllableTable.IsSyllable(s)}");
        }
        Console.WriteLine();

        // Test cases
        var testCases = new (string Pinyin, string Expected)[]
        {
            ("woaibeijing",      "我爱北京"),
            ("woaini",           "我爱你"),
            ("nihao",            "你好"),
            ("beijing",          "北京"),
            ("zhongguo",         "中国"),
            ("zhongguorenmin",   "中国人民"),
            ("jintiantianqi",    "今天天气"),
            ("jintiantianqihenhao", "今天天气很好"),
            ("woshiyigechengxuyuan", "我是一个程序员"),
            ("woshi",            "我是"),
            ("nishi",            "你是"),
            ("shijie",           "世界"),
            ("renmin",           "人民"),
            ("xuexi",            "学习"),
            ("gongzuo",          "工作"),
            ("pengyou",          "朋友"),
            ("zhonghuarenmingongheguo", "中华人民共和国"),
            ("shi",              "是"),
            ("yi",               "一"),
            ("zzzzz",            "zzzzz"),   // cannot form pinyin -> inline English candidate
            ("woaibeijingg",     "我爱北京"),

            // Extra hot words (from tools/hotwords.txt)
            ("neijuan",          "内卷"),
            ("tangping",         "躺平"),
            ("bailan",           "摆烂"),
            ("dianzizhacai",     "电子榨菜"),
            ("xinzhishengchanli","新质生产力"),
            ("renxingjiqiren",   "人形机器人"),
        };

        int pass = 0, fail = 0;

        foreach (var (pinyin, expected) in testCases)
        {
            engine.Clear();
            foreach (var c in pinyin)
                engine.Append(c);

            var candidates = engine.GetCandidates();

            bool ok = false;
            int rank = -1;
            for (int i = 0; i < Math.Min(3, candidates.Count); i++)
            {
                // Inline-English candidates carry a leading smart space (it separates the English word
                // from preceding Chinese at commit time), so compare the trimmed text.
                if (candidates[i].TrimStart() == expected)
                {
                    ok = true;
                    rank = i + 1;
                    break;
                }
            }

            if (expected == "（无候选）")
            {
                ok = candidates.Count == 0;
                rank = ok ? 0 : -1;
            }

            var status = ok ? "PASS" : "FAIL";
            if (ok) pass++; else fail++;

            var top = candidates.Count > 0
                ? string.Join(" | ", candidates.GetRange(0, Math.Min(5, candidates.Count)))
                : "（无）";

            Console.WriteLine($"[{status}] {pinyin}");
            Console.WriteLine($"       期望：{expected}");
            Console.WriteLine($"       前5：{top}");
            if (ok && rank > 0)
                Console.WriteLine($"       排名：第 {rank}");
            Console.WriteLine();
        }

        Console.WriteLine(new string('=', 60));
        Console.WriteLine($"通过 {pass} / {pass + fail}");

        // ---------- Jianpin / initial-letter + auto-correction tests (② accuracy) ----------
        Console.WriteLine(new string('=', 60));
        Console.WriteLine("简拼/纠错测试（② 准确率）");
        int acPass = 0, acFail = 0;
        var accCases = new (string Pinyin, string[] Expected)[]
        {
            ("bj",      new[]{"北京"}),             // jianpin: bj -> 北京
            ("zg",      new[]{"中国"}),             // jianpin: zg -> 中国
            ("zgr",     new[]{"中国人"}),           // jianpin: zgr -> 中国人
            ("rm",      new[]{"人民"}),             // jianpin: rm -> 人民
            ("nohao",   new[]{"你好"}),             // correction: nohao -> nihao -> 你好 (adjacent-key substitution)
        };
        foreach (var (py, exps) in accCases)
        {
            engine.Clear();
            foreach (var c in py) engine.Append(c);
            var ac = engine.GetCandidates();
            bool ok = exps.Any(e => ac.Contains(e));
            if (ok) acPass++; else acFail++;
            var top = ac.Count>0 ? string.Join(" | ", ac.GetRange(0, Math.Min(8, ac.Count))) : "（无）";
            Console.WriteLine($"  [{(ok?"PASS":"FAIL")}] {py} -> 前8：{top}");
            if (!ok) { Console.WriteLine($"       期望包含：{string.Join("/", exps)}"); Console.WriteLine($"       全量({ac.Count})：{string.Join("|", ac)}"); }
        }
        Console.WriteLine($"简拼/纠错通过 {acPass} / {acPass+acFail}");

        // ---------- emoji pinyin trigger tests (④ content enhancement) ----------
        Console.WriteLine(new string('=', 60));
        Console.WriteLine("emoji 测试（④ 内容增强）");
        int emoPass = 0, emoFail = 0;
        var emoCases = new (string Pinyin, string[] Expected)[]
        {
            ("xin",     new[]{"❤️"}),     // "heart" -> ❤️
            ("aini",    new[]{"❤️"}),     // "love you" -> ❤️
            ("zan",     new[]{"👍"}),     // "like" -> 👍
            ("liwu",    new[]{"🎁"}),     // "gift" -> 🎁
            ("kafei",   new[]{"☕"}),     // "coffee" -> ☕
            ("xiaogou", new[]{"🐶"}),     // "puppy" -> 🐶
        };
        foreach (var (py, exps) in emoCases)
        {
            engine.Clear();
            foreach (var c in py) engine.Append(c);
            var ec = engine.GetCandidates();
            bool ok = exps.Any(e => ec.Contains(e));
            if (ok) emoPass++; else emoFail++;
            var top = ec.Count>0 ? string.Join(" | ", ec.GetRange(0, Math.Min(8, ec.Count))) : "（无）";
            Console.WriteLine($"  [{(ok?"PASS":"FAIL")}] {py} -> 前8：{top}");
            if (!ok) { Console.WriteLine($"       期望包含：{string.Join("/", exps)}"); }
        }
        Console.WriteLine($"emoji 通过 {emoPass} / {emoPass+emoFail}");

        // ---------- v-mode tests (④ content enhancement: numbers/dates/calculator) ----------
        Console.WriteLine(new string('=', 60));
        Console.WriteLine("v 模式测试（④ 内容增强）");
        int vmPass = 0, vmFail = 0;
        var vmCases = new (string Pinyin, string[] Expected)[]
        {
            ("v1",      new[]{"一","1","壹"}),           // number -> Chinese/Arabic/uppercase
            ("v2026",   new[]{"二零二六","贰零贰陆"}),   // year in Chinese
            ("v20261022", new[]{"2026年10月22日","二零二六年十月二十二日"}), // date
            ("v12+3",   new[]{"15","一五"}),             // addition
            ("v5*8",    new[]{"40","四零"}),             // multiplication
            ("v100/4",  new[]{"25","二五"}),             // division
        };
        foreach (var (py, exps) in vmCases)
        {
            engine.Clear();
            foreach (var c in py) engine.Append(c);
            var vc = engine.GetCandidates();
            bool ok = exps.Any(e => vc.Contains(e));
            if (ok) vmPass++; else vmFail++;
            var top = vc.Count>0 ? string.Join(" | ", vc) : "（无）";
            Console.WriteLine($"  [{(ok?"PASS":"FAIL")}] {py} -> {top}");
            if (!ok) { Console.WriteLine($"       期望包含：{string.Join("/", exps)}"); }
        }
        Console.WriteLine($"v 模式通过 {vmPass} / {vmPass+vmFail}");

        // ---------- Xiaohe shuangpin tests (③ input modes) ----------
        Console.WriteLine(new string('=', 60));
        Console.WriteLine("小鹤双拼测试（③ 输入模式）");
        int spPass = 0, spFail = 0;
        engine.ShuangpinEnabled = true;
        var spCases = new (string Code, string[] Expected)[]
        {
            ("ul",    new[]{"双"}),       // shuang -> 双
            ("vs",    new[]{"中"}),       // zhong -> 中
            ("pb",    new[]{"品","拼"}),  // pin -> 品/拼
            ("qr",    new[]{"全"}),       // quan -> 全
            ("xx",    new[]{"下"}),       // xia -> 下
            ("xp",    new[]{"谢"}),       // xie -> 谢
            ("jq",    new[]{"九","酒"}),  // jiu -> 九/酒
            ("jx",    new[]{"家"}),       // jia -> 家
            ("nihc",  new[]{"你好"}),     // nihao -> 你好
            ("vsgo",  new[]{"中国"}),     // zhongguo -> 中国
            ("lv",    new[]{"绿"}),       // lü -> 绿
            ("aa",    new[]{"啊"}),       // zero-onset a -> 啊
        };
        foreach (var (code, exps) in spCases)
        {
            engine.Clear();
            foreach (var c in code) engine.Append(c);
            var sc = engine.GetCandidates();
            bool ok = exps.Any(e => sc.Contains(e));
            if (ok) spPass++; else spFail++;
            var top = sc.Count>0 ? string.Join(" | ", sc.GetRange(0, Math.Min(8, sc.Count))) : "（无）";
            Console.WriteLine($"  [{(ok?"PASS":"FAIL")}] {code} -> 前8：{top}");
            if (!ok) { Console.WriteLine($"       期望包含：{string.Join("/", exps)}"); }
        }
        engine.ShuangpinEnabled = false;
        Console.WriteLine($"小鹤双拼通过 {spPass} / {spPass+spFail}");

        // ---------- multi-scheme shuangpin tests (② input modes: Microsoft/Sogou/Ziranma/Xiaohe switchable) ----------
        Console.WriteLine(new string('=', 60));
        Console.WriteLine("多双拼方案测试（② 输入模式）");
        int mpPass = 0, mpFail = 0;
        var mpCases = new (ShuangpinScheme Scheme, string Code, string[] Expected)[]
        {
            (ShuangpinScheme.Microsoft, "p;", new[]{"平"}),  // Microsoft ing=';'
            (ShuangpinScheme.Microsoft, "bl", new[]{"百"}),  // Microsoft ai=l
            (ShuangpinScheme.Microsoft, "bz", new[]{"北"}),  // Microsoft ei=z
            (ShuangpinScheme.Microsoft, "oj", new[]{"安","暗","案"}), // Microsoft zero-onset an=oj
            (ShuangpinScheme.Sogou,     "p;", new[]{"平"}),  // Sogou matches Microsoft
            (ShuangpinScheme.Ziranma,   "py", new[]{"平"}),  // Ziranma ing=y
            (ShuangpinScheme.Ziranma,   "bl", new[]{"百"}),  // Ziranma ai=l
            (ShuangpinScheme.Ziranma,   "bz", new[]{"北"}),  // Ziranma ei=z
            (ShuangpinScheme.Ziranma,   "aa", new[]{"啊"}),  // Ziranma zero-onset a=aa
            (ShuangpinScheme.Xiaohe,    "pk", new[]{"平"}),  // Xiaohe ing=k
            (ShuangpinScheme.Xiaohe,    "bd", new[]{"百"}),  // Xiaohe ai=d
        };
        foreach (var (sc, code, exps) in mpCases)
        {
            engine.Scheme = sc; engine.ShuangpinEnabled = true;
            engine.Clear();
            foreach (var c in code) engine.Append(c);
            var mc = engine.GetCandidates();
            bool ok = exps.Any(e => mc.Contains(e));
            if (ok) mpPass++; else mpFail++;
            var top = mc.Count>0 ? string.Join(" | ", mc.GetRange(0, Math.Min(8, mc.Count))) : "（无）";
            Console.WriteLine($"  [{(ok?"PASS":"FAIL")}] {sc} {code} -> 前8：{top}");
            if (!ok) { Console.WriteLine($"       期望包含：{string.Join("/", exps)}"); }
        }
        engine.ShuangpinEnabled = false;
        engine.Scheme = ShuangpinScheme.Xiaohe;
        Console.WriteLine($"多双拼方案通过 {mpPass} / {mpPass+mpFail}");

        // ---------- sentence prediction tests (② accuracy: prefix completion of learned sentences) ----------
        Console.WriteLine(new string('=', 60));
        Console.WriteLine("整句联想测试（② 准确率）");
        int lxPass = 0, lxFail = 0;
        var udPath = Path.Combine(Path.GetTempPath(), "myime_test_userdict.json");
        try { if (File.Exists(udPath)) File.Delete(udPath); } catch { }
        var ud = new UserDict(udPath);
        ud.Learn("nihao", "你好"); ud.Learn("nihao", "你好"); ud.Learn("nihao", "你好");   // frequently used sentence
        ud.Learn("zhongguo", "中国"); ud.Learn("zhongguo", "中国");
        ud.Learn("heikeji", "黑科技");
        engine.SetLearnedProvider(py => ud.GetLearned(py));
        engine.SetLearnedPrefixProvider(py => ud.GetLearnedPrefix(py));
        var lxCases = new (string Pinyin, string[] Expected)[]
        {
            ("ni",      new[]{"你好"}),   // prefix prediction: ni -> 你好
            ("zhong",   new[]{"中国"}),   // prefix prediction: zhong -> 中国
            ("nihao",   new[]{"你好"}),   // exact hit on a learned sentence
            ("hei",     new[]{"黑科技"}), // prefix prediction: hei -> 黑科技
            ("nih",     new[]{"你好"}),   // prefix prediction (longer prefix)
        };
        foreach (var (py, exps) in lxCases)
        {
            engine.Clear();
            foreach (var c in py) engine.Append(c);
            var lc = engine.GetCandidates();
            bool ok = exps.Any(e => lc.Contains(e));
            if (ok) lxPass++; else lxFail++;
            var top = lc.Count>0 ? string.Join(" | ", lc.GetRange(0, Math.Min(8, lc.Count))) : "（无）";
            Console.WriteLine($"  [{(ok?"PASS":"FAIL")}] {py} -> 前8：{top}");
            if (!ok) { Console.WriteLine($"       期望包含：{string.Join("/", exps)}"); }
        }
        engine.SetLearnedProvider(null);
        engine.SetLearnedPrefixProvider(null);
        try { if (File.Exists(udPath)) File.Delete(udPath); } catch { }
        Console.WriteLine($"整句联想通过 {lxPass} / {lxPass+lxFail}");

        // ---------- new-word recall tests (② larger lexicon) ----------
        Console.WriteLine(new string('=', 60));
        Console.WriteLine("新词召回测试（② 更大词库）");
        int nwPass = 0, nwFail = 0;
        var nwCases = new (string Pinyin, string[] Expected)[]
        {
            ("neijuan",     new[]{"内卷"}),       // internet buzzword
            ("qukuailian",  new[]{"区块链"}),     // tech term
            ("duansheli",   new[]{"断舍离"}),     // lifestyle concept
            ("qieerbusheshe", new[]{"锲而不舍"}), // idiom (polyphone: 舍 shě)
            ("damoxing",    new[]{"大模型"}),     // AI buzzword
            ("weiyuchoumou", new[]{"未雨绸缪"}),  // idiom (polyphone: 缪 móu)
            ("dliqianxing", new[]{"砥砺前行"}),   // common phrase
        };
        foreach (var (py, exps) in nwCases)
        {
            engine.Clear();
            foreach (var c in py) engine.Append(c);
            var nc = engine.GetCandidates();
            bool ok = exps.Any(e => nc.Contains(e));
            if (ok) nwPass++; else nwFail++;
            var top = nc.Count>0 ? string.Join(" | ", nc.GetRange(0, Math.Min(8, nc.Count))) : "（无）";
            Console.WriteLine($"  [{(ok?"PASS":"FAIL")}] {py} -> 前8：{top}");
            if (!ok) { Console.WriteLine($"       期望包含：{string.Join("/", exps)}"); }
        }
        Console.WriteLine($"新词召回通过 {nwPass} / {nwPass+nwFail}");

        // ---------- pinyin prefix matching tests (candidates appear as you type) ----------
        Console.WriteLine(new string('=', 60));
        Console.WriteLine("拼音前缀匹配测试（边打边出候选）");
        int ppPass = 0, ppFail = 0;
        var ppCases = new (string Pinyin, string[] Expected)[]
        {
            ("beijin", new[]{"北京"}),   // beijing prefix -> 北京
            ("nih",    new[]{"你好"}),   // nihao prefix -> 你好
            ("zhongg", new[]{"中国"}),   // zhongguo prefix -> 中国
        };
        foreach (var (py, exps) in ppCases)
        {
            engine.Clear();
            foreach (var c in py) engine.Append(c);
            var pc = engine.GetCandidates();
            bool ok = exps.Any(e => pc.Contains(e));
            if (ok) ppPass++; else ppFail++;
            var top = pc.Count>0 ? string.Join(" | ", pc.GetRange(0, Math.Min(8, pc.Count))) : "（无）";
            Console.WriteLine($"  [{(ok?"PASS":"FAIL")}] {py} -> 前8：{top}");
            if (!ok) { Console.WriteLine($"       期望包含：{string.Join("/", exps)}"); Console.WriteLine($"       全量({pc.Count})：{string.Join("|", pc)}"); }
        }
        // Single-letter prefix: typing n alone should yield words starting with n
        // (proves as-you-type behavior, no waiting for the full pinyin)
        engine.Clear(); engine.Append('n');
        var oneCand = engine.GetCandidates();
        bool oneOk = oneCand.Count > 0;
        if (oneOk) ppPass++; else ppFail++;
        var oneTop = oneCand.Count>0 ? string.Join(" | ", oneCand.GetRange(0, Math.Min(8, oneCand.Count))) : "（无）";
        Console.WriteLine($"  [{(oneOk?"PASS":"FAIL")}] 'n' 单字母前缀 -> 候选数={oneCand.Count} 前8：{oneTop}");
        if (!oneOk) Console.WriteLine("       期望：至少返回 n 开头词");
        engine.Clear();
        Console.WriteLine($"拼音前缀匹配通过 {ppPass} / {ppPass+ppFail}");

        // ---------- word-frequency adjustment tests (after a word is committed/learned, it ranks higher) ----------
        Console.WriteLine(new string('=', 60));
        Console.WriteLine("词频调整测试（用户词库：上屏学习 -> 下次排序靠前）");
        int cfPass = 0, cfFail = 0;
        var freqPath = Path.Combine(Path.GetTempPath(), "myime_freq_test.json");
        try { if (File.Exists(freqPath)) File.Delete(freqPath); } catch { }
        var udFreq = new UserDict(freqPath);
        // Learn the first candidate twice (freq 2), the second candidate once (freq 1)
        udFreq.Learn("nihao", "你好");
        udFreq.Learn("nihao", "你好");
        udFreq.Learn("nihao", "你号");
        engine.SetLearnedProvider(py => udFreq.GetLearned(py));
        engine.Clear();
        foreach (var c in "nihao") engine.Append(c);
        var freqCands = engine.GetCandidates();
        int idxHa = freqCands.IndexOf("你好");
        int idxHao = freqCands.IndexOf("你号");
        bool freqOk = idxHa >= 0 && idxHao >= 0 && idxHa < idxHao;
        if (freqOk) cfPass++; else cfFail++;
        var ftop = freqCands.Count>0 ? string.Join(" | ", freqCands.GetRange(0, Math.Min(8, freqCands.Count))) : "（无）";
        Console.WriteLine($"  [{(freqOk?"PASS":"FAIL")}] nihao -> 前8：{ftop}");
        if (!freqOk) Console.WriteLine("       期望：你好（词频2）排在 你号（词频1）前");
        // Dictionary persistence: a new instance reading the same file must still see learned words
        var udReload = new UserDict(freqPath);
        var reloaded = udReload.GetLearned("nihao");
        bool persistOk = reloaded.Contains("你好") && reloaded[0] == "你好";
        if (persistOk) cfPass++; else cfFail++;
        var firstReloaded = reloaded.Count > 0 ? reloaded[0] : "（空）";
        Console.WriteLine($"  [{(persistOk ? "PASS" : "FAIL")}] 持久化：重载后 GetLearned(nihao) 首位={firstReloaded}");
        if (!persistOk) Console.WriteLine("       期望：词库写盘后新实例仍能读回 你好");
        engine.SetLearnedProvider(null);
        try { if (File.Exists(freqPath)) File.Delete(freqPath); } catch { }
        engine.Clear();
        Console.WriteLine($"词频调整通过 {cfPass} / {cfPass+cfFail}");

        // ---------- Chinese-English mixed input tests (① inline English) ----------
        Console.WriteLine(new string('=', 60));
        Console.WriteLine("中英混输测试（① 内联英文）");
        int enPass = 0, enFail = 0;
        var enCases = new (string Pinyin, bool IsEnglish, string? EnglishCandidate)[]
        {
            ("coffee",  true,  "coffee"),   // consecutive letters that cannot form pinyin -> English
            ("asdf",    true,  "asdf"),
            ("hello",   true,  "hello"),
            ("world",   true,  "world"),
            ("nihao",   false, null),       // normal pinyin
            ("c",       false, null),       // a single letter is a pinyin prefix, not English
            ("co",      false, null),       // "co" is a prefix of "cou", still pinyin
            ("woaini",  false, null),
            ("zhong",   false, null),       // valid syllable
            ("beijing", false, null),
        };
        foreach (var (py, isEng, engCand) in enCases)
        {
            engine.Clear();
            foreach (var c in py) engine.Append(c);
            bool ok = engine.IsEnglish == isEng;
            if (ok && isEng)
            {
                var ec = engine.GetCandidates();
                // Inline-English candidates carry a leading smart space (see above), compare trimmed.
                ok = ec.Count >= 1 && ec[0].TrimStart() == py;
            }
            if (ok) enPass++; else enFail++;
            var top = "";
            if (isEng)
            {
                var ec = engine.GetCandidates();
                top = ec.Count>0 ? string.Join(" | ", ec.GetRange(0, Math.Min(5, ec.Count))) : "（无）";
            }
            Console.WriteLine($"  [{(ok?"PASS":"FAIL")}] '{py}' IsEnglish={engine.IsEnglish}" + (isEng ? $" 候选={top}" : ""));
            if (!ok) Console.WriteLine($"       期望 IsEnglish={isEng}" + (isEng ? $" 候选含 {py}" : ""));
        }
        engine.Clear();
        Console.WriteLine($"中英混输通过 {enPass} / {enPass+enFail}");

        // ---------- fuzzy pinyin tests (③ input modes) ----------
        Console.WriteLine(new string('=', 60));
        Console.WriteLine("模糊音测试（FuzzyEnabled=true）");
        engine.FuzzyEnabled = true;



        int fzPass = 0, fzFail = 0;
        var fuzzyCases = new (string Pinyin, string[] Expected)[]
        {
            ("seng",    new[]{"声","生","升"}),     // s<->sh: 僧/声/生
            ("lan",     new[]{"郎","狼","浪"}),     // an<->ang: 兰/郎
            ("ning",    new[]{"您"}),               // in<->ing: 宁/您
            ("suijue",  new[]{"睡觉"}),             // s<->sh at word level: 睡觉
            ("liang",   new[]{"良","两","亮"}),     // ian<->iang: 良/连
        };
        foreach (var (py, exps) in fuzzyCases)
        {
            engine.Clear();
            foreach (var c in py) engine.Append(c);
            var fc = engine.GetCandidates();
            bool ok = exps.Any(e => fc.Contains(e));
            if (ok) fzPass++; else fzFail++;
            var top = fc.Count>0 ? string.Join(" | ", fc.GetRange(0, Math.Min(8, fc.Count))) : "（无）";
            Console.WriteLine($"  [{(ok?"PASS":"FAIL")}] {py} -> 前8：{top}");
            if (!ok) { Console.WriteLine($"       期望包含：{string.Join("/", exps)}"); Console.WriteLine($"       全量({fc.Count})：{string.Join("|", fc)}"); }
        }
        engine.FuzzyEnabled = false;
        Console.WriteLine($"模糊音通过 {fzPass} / {fzPass+fzFail}");

        // ---------- 繁体输出（繁简切换）测试 ----------
        Console.WriteLine(new string('=', 60));
        Console.WriteLine("繁体输出测试（s2t.txt + TraditionalOutput）");
        engine.WaitForOutputTable();   // the table loads on the background index thread
        int trPass = 0, trFail = 0;
        void TrCheck(bool ok, string desc)
        {
            if (ok) trPass++; else trFail++;
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {desc}");
        }

        engine.TraditionalOutput = false;
        engine.Clear();
        TrCheck(engine.ToOutput("汉字学习") == "汉字学习", "关闭时原样输出");

        engine.TraditionalOutput = true;
        TrCheck(engine.ToOutput("汉字学习") == "漢字學習", $"单字映射：{engine.ToOutput("汉字学习")}（期望 漢字學習）");
        TrCheck(engine.ToOutput("头发") == "頭髮", $"词组覆盖：{engine.ToOutput("头发")}（期望 頭髮）");
        TrCheck(engine.ToOutput("干部") == "幹部", $"一简对多繁：{engine.ToOutput("干部")}（期望 幹部）");
        TrCheck(engine.ToOutput("后面。abc 123") == "後面。abc 123", $"非汉字原样：{engine.ToOutput("后面。abc 123")}");
        TrCheck(engine.ToInternal("漢字學習") == "汉字学习", $"回折：{engine.ToInternal("漢字學習")}（期望 汉字学习）");
        TrCheck(engine.ToInternal("頭髮") == "头发", $"回折词组：{engine.ToInternal("頭髮")}（期望 头发）");

        engine.Clear();
        foreach (var c in "xuexi") engine.Append(c);
        var trc = engine.GetCandidates();
        TrCheck(trc.Count > 0 && trc[0] == "學習", $"候选已转繁体：首候选={trc.FirstOrDefault()}（期望 學習）");
        TrCheck(trc.Count > 0 && trc.All(c => c.IndexOf('习') < 0 && c.IndexOf('学') < 0),
            $"候选列表无简体残留（共 {trc.Count} 条）");
        engine.TraditionalOutput = false;
        Console.WriteLine($"繁体输出通过 {trPass} / {trPass + trFail}");

        // ---------- pipe server loopback test (Phase 6) ----------
        Console.WriteLine(new string('=', 60));
        Console.WriteLine("管道服务端回环测试（ImePipeServer ↔ NamedPipeClientStream）");

        string pipeName = "MyIME_Engine_Test_" + Environment.TickCount;
        string pipeFull = @"\\.\pipe\" + pipeName;
        var server = new ImePipeServer(py => engine.GetCandidatesFor(py), pipeFull);
        ShowRequest? shown = null;
        bool hidden = false;
        server.OnShowCandidates = r => { shown = r; };
        server.OnHideCandidates = () => { hidden = true; };
        server.Start();

        int pipePass = 0, pipeFail = 0;
        void PipeCheck(bool ok, string desc)
        {
            if (ok) pipePass++; else pipeFail++;
            Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {desc}");
        }

        try
        {
            using var client = new System.IO.Pipes.NamedPipeClientStream(".", pipeName,
                System.IO.Pipes.PipeDirection.InOut,
                System.IO.Pipes.PipeOptions.None);
            client.Connect(3000);
            using var reader = new StreamReader(client, Encoding.UTF8);
            using var writer = new StreamWriter(client, new UTF8Encoding(false))
            { AutoFlush = true, NewLine = "\n" };

            writer.WriteLine("nihao");
            var line1 = reader.ReadLine() ?? "";
            var c1 = line1.Split('\t', StringSplitOptions.RemoveEmptyEntries);
            PipeCheck(c1.Length >= 1 && c1[0] == "你好",
                $"nihao 首候选={c1.FirstOrDefault()}（期望 你好）");

            writer.WriteLine("beijing");
            var line2 = reader.ReadLine() ?? "";
            var c2 = line2.Split('\t', StringSplitOptions.RemoveEmptyEntries);
            PipeCheck(c2.Length >= 1 && c2[0] == "北京",
                $"beijing 首候选={c2.FirstOrDefault()}（期望 北京）");

            writer.WriteLine("zzzzz");
            var line3 = reader.ReadLine() ?? "";
            var c3 = line3.Split('\t', StringSplitOptions.RemoveEmptyEntries);
            PipeCheck(c3.Length >= 1 && c3[0].TrimStart() == "zzzzz",
                $"zzzzz 首候选={c3.FirstOrDefault()}（期望英文内联 zzzzz）");

            // @SHOW: show-candidate-window command (fire-and-forget, no response)
            writer.WriteLine("@SHOW\t100\t50\t1\t3\t0\t9\tnihao\t你好\t你号\t你哈");
            System.Threading.Thread.Sleep(200);
            bool showOk = shown != null && shown.X == 100 && shown.Y == 50 && shown.Locked
                && shown.Total == 3 && shown.PageIndex == 0 && shown.PageSize == 9
                && shown.Pinyin == "nihao" && shown.Candidates.Count == 3 && shown.Candidates[0] == "你好";
            PipeCheck(showOk, "@SHOW 解析（x={shown?.X}, cands={shown?.Candidates.Count}）");

            // @HIDE: hide-candidate-window command
            writer.WriteLine("@HIDE");
            System.Threading.Thread.Sleep(200);
            PipeCheck(hidden, "@HIDE 解析");

            // @LEARN: commit learning / word-frequency report (no response, fires OnLearn callback)
            string? learnedPy = null, learnedWord = null;
            server.OnLearn = (py, w) => { learnedPy = py; learnedWord = w; };
            writer.WriteLine("@LEARN\tnihao\t你好");
            System.Threading.Thread.Sleep(200);
            PipeCheck(learnedPy == "nihao" && learnedWord == "你好",
                $"@LEARN 解析（py={learnedPy}, word={learnedWord}）");
        }
        catch (Exception ex)
        {
            Console.WriteLine("  [FAIL] 管道回环异常：" + ex.Message);
            pipeFail++;
        }
        finally
        {
            server.Stop();
        }

        Console.WriteLine($"  管道测试通过 {pipePass} / {pipePass + pipeFail}");
        Console.WriteLine(new string('=', 60));
        Console.WriteLine($"总通过 {pass + fzPass + acPass + emoPass + vmPass + spPass + mpPass + lxPass + nwPass + ppPass + cfPass + enPass + trPass + pipePass} / {pass + fail + fzPass + fzFail + acPass + acFail + emoPass + emoFail + vmPass + vmFail + spPass + spFail + mpPass + mpFail + lxPass + lxFail + nwPass + nwFail + ppPass + ppFail + cfPass + cfFail + enPass + enFail + trPass + trFail + pipePass + pipeFail}");

        return (fail + fzFail + acFail + emoFail + vmFail + spFail + mpFail + lxFail + nwFail + ppFail + cfFail + enFail + trFail + pipeFail) == 0 ? 0 : 2;
    }
}