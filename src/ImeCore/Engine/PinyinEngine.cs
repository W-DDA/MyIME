using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ImeCore.Engine;

public class PinyinEngine
{
    // Built-in common collocations (cold-start prediction seed): word A -> word B that often follows it
    // Domain adaptation: programming-terms dictionary (pinyin -> coding word), preferred in code context
    // (e.g. bianliang -> "variable" rather than the common homophone bianliang)
    private static readonly Dictionary<string, string[]> CodeTerms = new()
    {
        { "bianliang", new[]{"变量"} },
        { "hanshu", new[]{"函数"} },
        { "zifuchuan", new[]{"字符串"} },
        { "shuzu", new[]{"数组"} },
        { "leixing", new[]{"类型"} },
        { "biancheng", new[]{"编程"} },
        { "bianyi", new[]{"编译"} },
        { "chengxu", new[]{"程序"} },
        { "suanfa", new[]{"算法"} },
        { "shuju", new[]{"数据"} },
        { "duixiang", new[]{"对象"} },
        { "fangfa", new[]{"方法"} },
        { "jicheng", new[]{"继承"} },
        { "duotai", new[]{"多态"} },
        { "jiekou", new[]{"接口"} },
        { "mozu", new[]{"模块"} },
        { "daoru", new[]{"导入"} },
        { "shuchu", new[]{"输出"} },
        { "shuru", new[]{"输入"} },
        { "tiaoshi", new[]{"调试"} },
        { "zujian", new[]{"组件"} },
        { "cunchu", new[]{"存储"} },
        { "suoyin", new[]{"索引"} },
        { "huancun", new[]{"缓存"} },
        { "neicun", new[]{"内存"} },
        { "xitong", new[]{"系统"} },
    };

    // Code-context signal words: if any of these (Chinese or English) appears in preceding context,
    // we treat the user as writing code
    private static readonly HashSet<string> CodeSignals = new(StringComparer.OrdinalIgnoreCase)
    {
        "python","java","c","c++","c#","js","javascript","code","coding","bug","fix","debug",
        "def","class","int","float","var","function","return","print","if","for","while",
        "import","from","void","main","new","null","true","false","id","url","api","http",
        "代码","编程","程序","函数","变量","调试","编译","报错","数据","算法","接口","组件","模块",
    };

    // Common English / programming words: must not be mistaken for Japanese
    // (protects the inlined English segments of smart Chinese-English mixed input).
    // Also serves as the English-segment lexicon for smart mixed input: the whole string is split
    // probabilistically into "Chinese pinyin segments + English words".
    private static readonly HashSet<string> CommonEnglish = new(StringComparer.OrdinalIgnoreCase)
    {
        // Programming / IT / network
        "python","code","java","html","http","https","url","api","css","linux","windows",
        "file","open","save","new","edit","view","help","test","data","name","type","user",
        "id","ok","yes","no","top","end","start","stop","run","build","make","git","doc",
        "github","google","baidu","qq","wechat","whatsapp","word","excel","ppt","pdf",
        "app","web","site","mail","cloud","server","client","node","sql","db","json","xml",
        "php","kotlin","swift","ruby","perl","docker","kubernetes","ide","chrome","edge",
        "firefox","safari","android","ios","mac","typescript","javascript","react","vue",
        "angular","spring","flask","django","tensorflow","pytorch","sdk","cli","gui","ui",
        "bug","fix","debug","prod","dev","beta","release","update","download","upload",
        "login","logout","sign","register","account","email","phone","mobile","computer",
        "laptop","printer","mouse","keyboard","screen","display","network","wifi","bluetooth",
        "usb","folder","directory","copy","paste","cut","delete","rename","move","search",
        "find","print","quit","back","next","cancel","confirm","reset","default","custom",
        "theme","color","font","bold","italic","underline","align","center","left","right",
        // Common everyday English
        "hello","world","thank","thanks","please","sorry","okay","great","good","bad","nice",
        "love","like","time","today","tomorrow","yesterday","morning","night","home","work",
        "school","city","country","people","money","number","address","story","music",
        "movie","book","food","water","coffee","tea","apple","banana","orange","milk","bread",
        "friend","family","happy","sad","easy","hard","fast","slow","big","small","long","short",
    };

    /// <summary>Polyphone syllable map: syllable -> alternative readings
    /// (used by pinyin-graph correction so that typing the main reading still finds words with other readings).</summary>
    private static readonly Dictionary<string, string[]> PolyphoneSyllables = new()
    {
        { "chang", new[] { "zhang" } },   // long/grow
        { "chong", new[] { "zhong" } },   // heavy/repeat
        { "xing", new[] { "hang" } },     // row/travel
        { "cang", new[] { "zang" } },     // hide/store
        { "jiao", new[] { "xiao" } },     // teach/feel
        { "le", new[] { "yue" } },        // happy/music
        { "bei", new[] { "bai" } },       // north/back
        { "shuo", new[] { "shui" } },     // speak
        { "di", new[] { "de" } },         // of
        { "qu", new[] { "ju" } },         // song/bend
        { "cheng", new[] { "sheng" } },   // ride/multiply
        { "jia", new[] { "gu" } },        // fake/holiday
        { "mei", new[] { "mo" } },        // not have
        { "dou", new[] { "du" } },        // all/capital
        { "xue", new[] { "xie" } },       // blood
        { "zhao", new[] { "zhuo", "zhe" } }, // touch/aspect
    };

    /// <summary>Whether we are currently in a code context (the last preceding word is a code signal word).</summary>
    private bool IsCodeContext()
    {
        if (_context.Count == 0) return false;
        return CodeSignals.Contains(_context[^1]);
    }

    private static readonly (string A, string B)[] SeedBigrams =
    {
        ("我","们"), ("我","的"), ("我","是"), ("我","想"), ("我","爱"), ("我","要"),
        ("你","好"), ("你","们"), ("你","的"), ("你","是"), ("你","在"),
        ("他","们"), ("她","们"), ("它","们"),
        ("今","天"), ("明","天"), ("昨","天"),
        ("工","作"), ("学","习"), ("生","活"), ("朋","友"), ("家","里"),
        ("不","是"), ("不","要"), ("不","想"), ("不","知"),
        ("一","个"), ("一","些"), ("一","起"),
        ("很","好"), ("很","多"), ("很","久"),
        ("有","些"), ("这","个"), ("那","个"),
        ("什","么"), ("怎","么"), ("为","什么"), ("可","以"),
        ("做","什么"), ("去","哪里"), ("在","这里"),
        ("没","有"), ("想","要"), ("看","见"), ("听","到"),
        ("时","间"), ("问","题"), ("办","法"), ("东","西"),
        // --- Extended: common verb-object / contextual collocations, so typical "context-based
        // prioritization" works out of the box ---
        ("吃","苹果"), ("吃","饭"), ("吃","东西"), ("吃","水果"), ("吃","西瓜"),
        ("喝","水"), ("喝","茶"), ("喝","咖啡"), ("喝","牛奶"), ("喝","酒"),
        ("去","北京"), ("去","上海"), ("去","学校"), ("去","公司"), ("去","上班"),
        ("看","电影"), ("看","电视"), ("看","视频"), ("看","书"), ("看","手机"),
        ("写","代码"), ("写","作业"), ("写","文章"), ("写","报告"), ("写","字"),
        ("打","电话"), ("打","游戏"), ("打","球"), ("打","字"), ("打","卡"),
        ("坐","车"), ("坐","飞机"), ("坐","地铁"), ("买","东西"), ("买","菜"),
        ("玩","游戏"), ("玩","手机"), ("喜欢","你"), ("喜欢","吃"), ("喜欢","去"),
        ("想","你"), ("想","吃"), ("想","去"), ("想","看"), ("想","要"),
        ("爱","你"), ("爱","吃"), ("爱","学习"),
        ("真","的"), ("非常","好"), ("特别","好"), ("真的","好"), ("真","开心"),
        ("我","喜欢"), ("我","吃"), ("我","去"), ("我","在"), ("我","有"),
        ("你","喜欢"), ("你","吃"), ("你","去"), ("你","说"), ("你","做"),
        ("他","喜欢"), ("他","去"), ("他","说"), ("他","做"),
        ("我们","一起"), ("我们","去"), ("我们","可以"), ("一起","去"), ("一起","吃"), ("一起","玩"),
        ("今天","天气"), ("明天","早上"), ("明天","晚上"), ("早上","好"), ("晚上","好"),
        ("天气","真好"), ("天气","真好"), ("天气","好"), ("天气","不错"), ("谢谢","你"), ("再见","明天"),
        ("喜欢","苹果"), ("喜欢","西瓜"), ("爱","吃"), ("最爱","吃"),
    };

    // AI context-association seed: committed word -> related phrases/emoji
    // (exclusive: semantic association, distinct from pinyin-triggered emoji)
    private static readonly (string Word, string[] Assoc)[] SeedAssocs =
    {
        ("开心", new[]{"😂","哈哈","真开心"}), ("高兴", new[]{"😄","太好了"}),
        ("难过", new[]{"😢","别难过","加油"}), ("伤心", new[]{"😭"}),
        ("哈哈", new[]{"😂","😄"}), ("谢谢", new[]{"🙏","不客气"}),
        ("爱你", new[]{"❤️"}), ("晚安", new[]{"🌙","做个好梦"}),
        ("生日快乐", new[]{"🎂","🎉"}), ("新年", new[]{"🎉","🧧"}),
        ("加油", new[]{"💪","你可以的"}), ("真棒", new[]{"👍"}),
        ("好", new[]{"👍"}), ("棒", new[]{"👍"}),
        ("吃饭", new[]{"🍚","好吃"}), ("睡觉", new[]{"😴","晚安"}),
        ("工作", new[]{"💪","加油","辛苦"}), ("学习", new[]{"📚","进步"}),
        ("朋友", new[]{"👫","一起"}), ("家", new[]{"🏠"}), ("天气", new[]{"☀️","🌧️"}),
    };

    // Japanese gojuon romaji -> kana (exclusive Chinese-English-Japanese mixed input:
    // typing romaji directly outputs kana)
    private static readonly Dictionary<string, string> KanaMap = new()
    {
        ["a"]="あ",["i"]="い",["u"]="う",["e"]="え",["o"]="お",
        ["ka"]="か",["ki"]="き",["ku"]="く",["ke"]="け",["ko"]="こ",
        ["sa"]="さ",["shi"]="し",["su"]="す",["se"]="せ",["so"]="そ",
        ["ta"]="た",["chi"]="ち",["tsu"]="つ",["te"]="て",["to"]="と",
        ["na"]="な",["ni"]="に",["nu"]="ぬ",["ne"]="ね",["no"]="の",
        ["ha"]="は",["hi"]="ひ",["fu"]="ふ",["he"]="へ",["ho"]="ほ",
        ["ma"]="ま",["mi"]="み",["mu"]="む",["me"]="め",["mo"]="も",
        ["ya"]="や",["yu"]="ゆ",["yo"]="よ",
        ["ra"]="ら",["ri"]="り",["ru"]="る",["re"]="れ",["ro"]="ろ",
        ["wa"]="わ",["wo"]="を",["n"]="ん",
        ["ga"]="が",["gi"]="ぎ",["gu"]="ぐ",["ge"]="げ",["go"]="ご",
        ["za"]="ざ",["ji"]="じ",["zu"]="ず",["ze"]="ぜ",["zo"]="ぞ",
        ["da"]="だ",["de"]="で",["do"]="ど",
        ["ba"]="ば",["bi"]="び",["bu"]="ぶ",["be"]="べ",["bo"]="ぼ",
        ["pa"]="ぱ",["pi"]="ぴ",["pu"]="ぷ",["pe"]="ぺ",["po"]="ぽ",
        ["kya"]="きゃ",["kyu"]="きゅ",["kyo"]="きょ",
        ["sha"]="しゃ",["shu"]="しゅ",["sho"]="しょ",
        ["cha"]="ちゃ",["chu"]="ちゅ",["cho"]="ちょ",
        ["nya"]="にゃ",["nyu"]="にゅ",["nyo"]="にょ",
        ["hya"]="ひゃ",["hyu"]="ひゅ",["hyo"]="ひょ",
        ["rya"]="りゃ",["ryu"]="りゅ",["ryo"]="りょ",
        ["ja"]="じゃ",["ju"]="じゅ",["jo"]="じょ",
    };

    // Common Japanese words: romaji -> Japanese (direct lookup, takes precedence over kana conversion)
    private static readonly Dictionary<string, string> JapanWords = new()
    {
        ["arigatou"]="ありがとう", ["arigato"]="ありがとう",
        ["konnichiwa"]="こんにちは", ["konbanwa"]="こんばんは",
        ["sayounara"]="さようなら", ["sayonara"]="さようなら",
        ["hai"]="はい", ["iie"]="いいえ",
        ["sumimasen"]="すみません", ["gomennasai"]="ごめんなさい",
        ["oishii"]="おいしい", ["kawaii"]="かわいい",
        ["sugoi"]="すごい", ["kakkoii"]="かっこいい",
        ["itadakimasu"]="いただきます", ["gochisousama"]="ごちそうさま",
        ["nihongo"]="日本語", ["nihon"]="日本",
        ["toukyou"]="東京", ["osaka"]="大阪",
        ["watashi"]="私", ["anata"]="あなた",
        ["sakura"]="桜", ["sushi"]="寿司",
        ["sensei"]="先生", ["gakusei"]="学生",
        ["genki"]="元気", ["arigatougozaimasu"]="ありがとうございます",
    };

    private readonly Dictionary<string, List<DictEntry>> _dict = new();
    // Custom phrases: type a short abbreviation (e.g. dz/sj) to commit a long text in one key.
    // One abbreviation may map to multiple phrases, sorted by usage frequency (recently used floats up).
    // Stored in %APPDATA%\MyIME\phrases.txt, format: abbreviation\tphrase[\tfreq]
    private readonly Dictionary<string, List<PhraseEntry>> _phrases = new(StringComparer.OrdinalIgnoreCase);
    private sealed class PhraseEntry { public string Text = ""; public int Freq; }
    // Prefix index: bucketed by pinyin first letter. A full trie blows up memory with 780k words
    // (~900 MB); bucketing is a memory-lightweight approach --
    // typing a single letter only walks that first-letter bucket (~30k instead of 780k),
    // lookup is O(bucket size). Memory only holds references to pinyin keys.
    private readonly Dictionary<char, List<string>> _pyByFirst = new();
    // Prefix Top pre-index: the first 1-2 letters (e.g. m/wo/ni) directly store the Top8 words.
    // Typing one/two letters (the most common case) yields words O(1) without walking the bucket.
    // Tiny memory footprint (a few hundred prefixes x Top8 references).
    private readonly Dictionary<string, List<DictEntry>> _preTop = new();
    // Single-character pool per first letter: typing one letter behaves like MS Pinyin --
    // every character whose pinyin starts with that letter, ordered by frequency,
    // so a single "d" spans many pages instead of a couple of word hits.
    private readonly Dictionary<string, List<DictEntry>> _charTop = new();
    // Jianpin / first-letter index: initial-letter string -> word (e.g. bj -> "Beijing"). Built from the dictionary.
    private Dictionary<string, List<(string Word, int Freq)>> _initials = new();
    private volatile bool _initialsReady;
    private readonly Dictionary<string, string> _locked = new();
    private readonly Dictionary<string, List<(string Emoji, int Freq)>> _emoji = new();
    private readonly Dictionary<string, List<(string Face, int Freq)>> _kaomoji = new();
    private Dictionary<string, string> _spDecode = new();
    private readonly List<char> _buffer = new();

    private Func<string, List<string>>? _learnedProvider;
    private Func<string, List<string>>? _learnedPrefixProvider;
    // Personal misspelling memory: read (correct standard word for a pinyin) and write (record a misspelling)
    private Func<string, List<string>>? _misspellProvider;
    private Action<string, string>? _misspellStore;
    // Word -> all its pinyin readings (used to detect whether the user mistyped).
    // Built on a background thread after load, then published by an atomic reference swap,
    // so startup never waits for it and readers never see a half-built table.
    private Dictionary<string, List<string>> _wordToPinyin = new();
    private volatile bool _wordToPinyinReady;
    // Background index build (word -> pinyin); callers that need it synchronously can WaitForIndexes().
    private System.Threading.Tasks.Task? _indexTask;
    // Context sentence prediction: window of recently committed words (learns 2-gram / 3-gram word pairs)
    private readonly List<string> _context = new();
    private readonly Dictionary<string, Dictionary<string, int>> _bigram = new();
    // 3-gram: last two preceding words (key "a|b") -> following word -> count (stronger context prediction)
    private readonly Dictionary<string, Dictionary<string, int>> _trigram = new();
    // AI emoji/phrase association: preceding word -> related phrases/emoji
    private readonly Dictionary<string, List<string>> _ctxAssoc = new();

    // Candidate cap: MS Pinyin pages through a whole syllable's homophones (dozens of pages).
    // 240 keeps ~26 pages at 9 per page while still returning fast over the pipe.
    private const int MaxCandidates = 240;
    private const int TopK = 8;
    // Depth of the first-1/2-letter pre-index. One letter needs a deep character pool (MS Pinyin
    // offers dozens of pages for a single syllable/initial); two letters prefer words.
    // internal: the dictionary compiler bakes these pools into the .bin, so both sides must agree.
    internal const int CharTop = 220;   // single characters per first letter
    internal const int TopOne = 240;    // words per single letter
    internal const int TopTwo = 160;    // words per two-letter prefix
    private const int TopRest = 24;    // words for prefixes of 3+ letters

    // Per-word segmentation penalty (roughly log(total dictionary entries)).
    // Makes "whole words preferred" -- splitting into single chars costs N extra penalties,
    // so phrases/sentences form naturally.
    private const double WordPenalty = 11.0;

    // Multi-char word bonus: +2 per extra character. Compensates for the dictionary's inflated
    // single-character frequencies (stats are by char frequency, not word frequency),
    // which otherwise makes "sum of split-char frequencies > whole word"; this keeps phrases like
    // "today/weather" reliably ahead of spurious char-by-char splits.
    private const double CharBonus = 2.0;



    public string Buffer => new string(_buffer.ToArray());
    public bool IsComposing => _buffer.Count > 0;

    public PinyinEngine()
    {
        // Cold start: inject built-in common collocations so prediction works out of the box
        // (the user's committed-word sequence keeps reinforcing them)
        foreach (var (a, b) in SeedBigrams)
        {
            if (!_bigram.TryGetValue(a, out var m)) _bigram[a] = m = new Dictionary<string, int>();
            m.TryGetValue(b, out var c);
            m[b] = c + 1;
        }
        // Cold start: inject context associations (word -> phrases/emoji)
        foreach (var (w, assoc) in SeedAssocs)
        {
            if (!_ctxAssoc.TryGetValue(w, out var list)) _ctxAssoc[w] = list = new List<string>();
            foreach (var a in assoc) if (!list.Contains(a)) list.Add(a);
        }
        // Load the custom phrase table
        LoadPhrases();
    }

    /// <summary>Load the custom phrase table (%APPDATA%\MyIME\phrases.txt, one entry per line:
    /// abbreviation\tphrase[\tfreq]; lines starting with '#' are comments).</summary>
    public void LoadPhrases()
    {
        try
        {
            var dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyIME");
            var path = System.IO.Path.Combine(dir, "phrases.txt");
            if (!File.Exists(path)) return;
            foreach (var line in File.ReadAllLines(path))
            {
                var t = line.Trim();
                if (t.Length == 0 || t.StartsWith('#')) continue;
                var parts = t.Split('\t');
                if (parts.Length < 2) continue;
                var key = parts[0].Trim();
                var text = parts[1].Trim();
                if (key.Length == 0 || text.Length == 0) continue;
                int freq = parts.Length >= 3 && int.TryParse(parts[2], out var f) ? f : 1;
                if (!_phrases.TryGetValue(key, out var list)) _phrases[key] = list = new List<PhraseEntry>();
                list.Add(new PhraseEntry { Text = text, Freq = freq });
            }
        }
        catch { }
    }

    /// <summary>Write the custom phrase table back to disk (including usage frequencies),
    /// so the settings panel can read it and it can be shared across processes.</summary>
    public void SavePhrases()
    {
        try
        {
            var dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyIME");
            Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, "phrases.txt");
            var lines = new List<string> { "# MyIME 自定义短语（简称<TAB>短语<TAB>频率）" };
            foreach (var kv in _phrases)
                foreach (var p in kv.Value)
                    lines.Add(kv.Key + "\t" + p.Text + "\t" + p.Freq);
            File.WriteAllLines(path, lines);
        }
        catch { }
    }

    /// <summary>Whether the current buffer is classified as an "inlined English" run
    /// (a letter string that cannot form any pinyin prefix).</summary>
    public bool IsEnglish => _isEnglish;
    private bool _isEnglish;

    /// <summary>Whether fuzzy pinyin is enabled (confusable readings such as zh/z, n/l, in/ing). Off by default.</summary>
    public bool FuzzyEnabled { get; set; }
    /// <summary>Smart Chinese-English mixed-input toggle (probabilistic splitting of the whole string,
    /// e.g. wozaixiepython -> "I am writing python"). On by default.</summary>
    public bool MixedZhEnEnabled { get; set; } = true;
    /// <summary>Local-only mode (privacy): when on, forbids all network requests
    /// (cloud input / AI) -- input content never leaves this machine.
    /// Reserved: any future network call on the engine side must check this toggle.</summary>
    public bool LocalOnly { get; set; }
    public bool ShuangpinEnabled { get; set; }
    public bool JianpinEnabled { get; set; } = true;   // Jianpin / initial-letter abbreviation (bj -> "Beijing"), configurable

    /// <summary>Traditional Chinese output (繁简切换): candidates are emitted in traditional form.
    /// The table is s2t.txt next to dict.txt (built from CC-CEDICT); when it is missing the toggle is a no-op.</summary>
    public bool TraditionalOutput { get; set; }
    private readonly Dictionary<char, char> _s2tChar = new();
    private readonly Dictionary<string, string> _s2tWord = new(StringComparer.Ordinal);
    private readonly Dictionary<char, char> _t2sChar = new();
    private readonly Dictionary<string, string> _t2sWord = new(StringComparer.Ordinal);
    private int _s2tMaxKey = 2;
    private int _t2sMaxKey = 2;
    private readonly System.Threading.ManualResetEventSlim _s2tLoaded = new(false);

    /// <summary>Block until the simplified-to-traditional table has been loaded (background).
    /// Only needed when the 繁简 toggle is on; returns false on timeout.</summary>
    public bool WaitForOutputTable(int timeoutMs = 5000) => _s2tLoaded.Wait(timeoutMs);

    /// <summary>Current Shuangpin scheme. Switching it rebuilds the decode table (requires LoadDict first).</summary>
    private ShuangpinScheme _scheme = ShuangpinScheme.Xiaohe;
    public ShuangpinScheme Scheme
    {
        get => _scheme;
        set
        {
            if (_scheme == value) return;
            _scheme = value;
            if (_dict.Count > 0)
                _spDecode = Shuangpin.BuildDecodeTable(_dict.Keys, _scheme);
        }
    }

    /// <summary>Whether the current Shuangpin scheme puts "ing" on the ';' key (MS/Sogou)
    /// -- used for key routing and buffer acceptance.</summary>
    public bool UsesSemicolonKey => ShuangpinEnabled && Shuangpin.UsesSemicolon(_scheme);

    public void SetLearnedProvider(Func<string, List<string>> provider)
    {
        _learnedProvider = provider;
    }

    /// <summary>Sentence-association provider: given a pinyin prefix, returns learned sentences/collocations
    /// that start with it (ordered by usage count, descending).</summary>
    public void SetLearnedPrefixProvider(Func<string, List<string>> provider)
    {
        _learnedPrefixProvider = provider;
    }

    /// <summary>Misspelling memory: read provider (correct standard word for a pinyin) and
    /// write store (record one misspelling).</summary>
    public void SetMisspellStore(Func<string, List<string>> provider, Action<string, string> store)
    {
        _misspellProvider = provider;
        _misspellStore = store;
    }

    public void LoadDict(string txtPath)
    {
        if (!File.Exists(txtPath)) return;
        var binPath = System.IO.Path.ChangeExtension(txtPath, ".dict.bin");

        var swAll = System.Diagnostics.Stopwatch.StartNew();
        var marks = new System.Collections.Generic.List<(string Stage, long Ms)>();
        void Mark(string stage) { marks.Add((stage, swAll.ElapsedMilliseconds)); }

        DictIndexBlob? blob = null;
        List<string> gids = new();
        List<List<DictEntry>> groups = new();
        try
        {
            if (Environment.GetEnvironmentVariable("MYIME_FORCE_TEXT_DICT") == "1")
                throw new InvalidOperationException("MYIME_FORCE_TEXT_DICT=1");
            DictCompiler.EnsureCompiled(txtPath, binPath);
            blob = DictCompiler.LoadAll(binPath, _dict, out gids, out groups);
        }
        catch (Exception ex)
        {
            try
            {
                var logDir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "MyIME");
                Directory.CreateDirectory(logDir);
                File.AppendAllText(
                    System.IO.Path.Combine(logDir, "dict-error.log"),
                    $"{DateTime.Now:HH:mm:ss.fff} {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n\n");
            }
            catch { }
            LoadDictFromText(txtPath);
        }
        Mark("bin");

        // Shuangpin decode table only maps a two-letter code to a single syllable, so it is built from
        // the syllable set -- iterating all 468k dictionary keys just to re-split them cost ~4.7 s.
        _spDecode = Shuangpin.BuildDecodeTable(SyllableTable.All, _scheme);
        Mark("shuangpin");

        // Candidate pools: reading them back from the .bin is a pointer resolution pass (~0.2 s);
        // rebuilding them from the dictionary cost ~1.7 s. Only the text fallback path pays that.
        bool usedBaked = blob != null && MaterializeIndexes(blob, gids, groups);
        Mark(usedBaked ? "indexes(baked)" : "indexes(built)");
        if (!usedBaked)
        {
            BuildFirstLetterIndex();
            Mark("prefix");
            BuildInitialsIndex();
            Mark("indexes");
        }
        // Simplified -> traditional table (s2t.txt beside dict.txt) for the 繁简 output toggle.
        // Loaded on the background index thread: the toggle is off by default, and a 繁体 user
        // waits for it explicitly via WaitForOutputTable() instead of every startup paying for it.
        string? s2tPath = null;
        try { s2tPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(txtPath) ?? "", "s2t.txt"); } catch { }

        _indexTask = System.Threading.Tasks.Task.Run(() =>
        {
            // s2t first: it is small and simplified mode needs the reverse table to fold the
            // traditional duplicates out of its own candidates, so it must not wait behind the
            // (slow) word->pinyin index.
            try { if (s2tPath != null) LoadS2T(s2tPath); }
            catch { }
            Mark("s2t(background)");
            _s2tLoaded.Set();
            BuildWordToPinyin();
            Mark("word2py(background)");
        });

        if (Environment.GetEnvironmentVariable("MYIME_LOAD_TIMING") == "1")
        {
            try
            {
                long prev = 0;
                var sb = new System.Text.StringBuilder();
                foreach (var (stage, ms) in marks)
                {
                    sb.AppendLine($"{stage,-10} {ms,6} ms  (+{ms - prev} ms)");
                    prev = ms;
                }
                sb.AppendLine($"{"total",-10} {swAll.ElapsedMilliseconds,6} ms");
                File.WriteAllText(System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyIME", "load-timing.txt"),
                    sb.ToString(), System.Text.Encoding.UTF8);
            }
            catch { }
        }
    }

    /// <summary>Block until the background index build finishes (used by tests and by any caller
    /// that needs misspelling detection immediately after load). Returns false on timeout.</summary>
    public bool WaitForIndexes(int timeoutMs = 30000)
    {
        var t = _indexTask;
        if (t == null) return true;
        try { return t.Wait(timeoutMs); }
        catch { return false; }
    }

    /// <summary>Load the kaomoji lexicon (pinyin\tkaomoji\tweight). Separate from emoji because
    /// Microsoft places a face at a fixed slot near the top of page 1 (nihao -> ... ｢\(^o^)/｣),
    /// not behind the whole candidate list.</summary>
    public void LoadKaomoji(string txtPath)
    {
        if (!File.Exists(txtPath)) return;
        var temp = new Dictionary<string, List<(string, int)>>();
        foreach (var raw in File.ReadLines(txtPath))
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var parts = raw.Split('\t');
            if (parts.Length < 3) continue;
            var py = parts[0].Trim();
            var face = parts[1].Trim();
            if (py.Length == 0 || face.Length == 0) continue;
            int freq = int.TryParse(parts[2].Trim(), out var f) ? f : 1;
            if (!temp.TryGetValue(py, out var list)) { list = new List<(string, int)>(); temp[py] = list; }
            list.Add((face, freq));
        }
        foreach (var kv in temp)
            kv.Value.Sort((a, b) => b.Item2.CompareTo(a.Item2));
        _kaomoji.Clear();
        foreach (var kv in temp) _kaomoji[kv.Key] = kv.Value;
    }

    /// <summary>Dictionary frequency of a word under an exact pinyin reading, 0 when unknown.</summary>
    private int FreqOf(string py, string word)
    {
        if (word == null) return 0;
        if (!_dict.TryGetValue(py, out var list)) return 0;
        foreach (var e in list)
            if (e.Word == word) return e.Frequency;
        return 0;
    }

    /// <summary>Fold a user-learned word into a candidate tier: words the dictionary already has get a
    /// boost instead of replacing their frequency, so one slip on the number keys cannot bury the
    /// real word (learning 尼号 three times must not push 你好 off the top). Words the dictionary
    /// lacks still enter, at the boost value.</summary>
    private static void MergeLearned(List<DictEntry> exact, List<DictEntry> others, string word)
    {
        const int Boost = 500;
        for (int i = 0; i < exact.Count; i++)
            if (exact[i].Word == word)
            {
                exact[i] = new DictEntry { Word = word, Frequency = exact[i].Frequency + Boost };
                return;
            }
        for (int i = 0; i < others.Count; i++)
            if (others[i].Word == word)
            {
                others[i] = new DictEntry { Word = word, Frequency = others[i].Frequency + Boost };
                return;
            }
        exact.Add(new DictEntry { Word = word, Frequency = Boost });
    }

    /// <summary>Load the emoji lexicon (pinyin\temoji\tweight).</summary>
    public void LoadEmoji(string txtPath)
    {
        if (!File.Exists(txtPath)) return;
        var temp = new Dictionary<string, List<(string, int)>>();
        foreach (var raw in File.ReadLines(txtPath))
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var parts = raw.Split('\t');
            if (parts.Length < 3) continue;
            var py = parts[0].Trim();
            var emo = parts[1].Trim();
            if (py.Length == 0 || emo.Length == 0) continue;
            int freq = int.TryParse(parts[2].Trim(), out var f) ? f : 1;
            if (!temp.TryGetValue(py, out var list)) { list = new List<(string, int)>(); temp[py] = list; }
            list.Add((emo, freq));
        }
        foreach (var kv in temp)
            kv.Value.Sort((a, b) => b.Item2.CompareTo(a.Item2));
        _emoji.Clear();
        foreach (var kv in temp) _emoji[kv.Key] = kv.Value;
    }

    /// <summary>Load the simplified-to-traditional table (s2t.txt: "简体\t繁体" per line, key length 1 = character,
    /// key length >= 2 = word override for ambiguous characters such as 发/髮, 干/幹).
    /// Also builds the reverse table so committed traditional text can be folded back for the n-gram context.</summary>
    public void LoadS2T(string txtPath)
    {
        if (!File.Exists(txtPath)) return;
        var chars = new Dictionary<char, char>(4096);
        var words = new Dictionary<string, string>(20000, StringComparer.Ordinal);
        int maxKey = 2;
        foreach (var raw in File.ReadLines(txtPath))
        {
            var line = raw.Trim();
            if (line.Length < 3 || line[0] == '#') continue;
            var tab = line.IndexOf('\t');
            if (tab <= 0) continue;
            var k = line.Substring(0, tab);
            var v = line.Substring(tab + 1);
            if (k.Length == 1 && v.Length == 1) chars[k[0]] = v[0];
            else if (k.Length >= 2 && v.Length >= 2)
            {
                words[k] = v;
                if (k.Length > maxKey) maxKey = k.Length;
            }
        }
        _s2tChar.Clear(); _s2tWord.Clear();
        foreach (var kv in chars) _s2tChar[kv.Key] = kv.Value;
        foreach (var kv in words) _s2tWord[kv.Key] = kv.Value;
        _s2tMaxKey = Math.Min(maxKey, 8);

        // Reverse direction: first writer wins, so the dominant traditional reading folds back to the
        // canonical simplified character (發/髮 -> 发, 幹/乾 -> 干).
        _t2sChar.Clear(); _t2sWord.Clear();
        foreach (var kv in _s2tChar) if (!_t2sChar.ContainsKey(kv.Value)) _t2sChar[kv.Value] = kv.Key;
        int maxRev = 2;
        foreach (var kv in _s2tWord)
        {
            if (!_t2sWord.ContainsKey(kv.Value)) _t2sWord[kv.Value] = kv.Key;
            if (kv.Value.Length > maxRev) maxRev = kv.Value.Length;
        }
        _t2sMaxKey = Math.Min(maxRev, 8);
    }

    /// <summary>Greedy longest-match conversion: word overrides first, single characters otherwise.</summary>
    private static string GreedyConvert(string s, Dictionary<string, string> words, Dictionary<char, char> chars, int maxKey)
    {
        var sb = new System.Text.StringBuilder(s.Length + 4);
        int i = 0;
        while (i < s.Length)
        {
            bool matched = false;
            if (words.Count > 0)
            {
                int top = Math.Min(maxKey, s.Length - i);
                for (int len = top; len >= 2; len--)
                {
                    if (words.TryGetValue(s.Substring(i, len), out var w))
                    {
                        sb.Append(w); i += len; matched = true; break;
                    }
                }
            }
            if (matched) continue;
            char c = s[i];
            sb.Append(chars.TryGetValue(c, out var t) ? t : c);
            i++;
        }
        return sb.ToString();
    }

    /// <summary>Convert an internal (simplified) string to the output form the user configured.</summary>
    public string ToOutput(string s)
    {
        if (!TraditionalOutput || string.IsNullOrEmpty(s) || _s2tChar.Count == 0) return s;
        return GreedyConvert(s, _s2tWord, _s2tChar, _s2tMaxKey);
    }

    /// <summary>Fold an output string back to the internal (simplified) form, so learned context and
    /// n-gram statistics stay in one alphabet regardless of the output mode.</summary>
    public string ToInternal(string s)
    {
        if (string.IsNullOrEmpty(s) || _t2sChar.Count == 0) return s;
        return GreedyConvert(s, _t2sWord, _t2sChar, _t2sMaxKey);
    }

    /// <summary>Apply the output form to a candidate list, dropping duplicates the conversion created.</summary>
    private List<string> ToOutputList(List<string> list)
    {
        if (list.Count == 0) return list;
        if (!TraditionalOutput)
        {
            // Simplified output: the dictionary also carries traditional forms (學習/國語/關係...).
            // Microsoft Pinyin never offers both, so fold a traditional-only candidate back to its
            // simplified form and let the existing (already offered) simplified entry win.
            if (_t2sChar.Count == 0) return list;
            var folded = new List<string>(list.Count);
            var seen0 = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in list)
            {
                var f = ToInternal(s);
                if (seen0.Add(f)) folded.Add(f);
            }
            return folded;
        }
        if (_s2tChar.Count == 0) return list;
        var outp = new List<string>(list.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in list)
        {
            var t = ToOutput(s);
            if (seen.Add(t)) outp.Add(t);
        }
        return outp;
    }

    /// <summary>Word -&gt; all its pinyin readings (for misspelling detection and context prediction).</summary>
    private void BuildWordToPinyin()
    {
        var map = new Dictionary<string, List<string>>(_dict.Count, StringComparer.Ordinal);
        foreach (var kv in _dict)
            foreach (var e in kv.Value)
            {
                if (!map.TryGetValue(e.Word, out var pys))
                    map[e.Word] = pys = new List<string>(2);   // most words carry one or two readings
                if (!pys.Contains(kv.Key)) pys.Add(kv.Key);
            }
        _wordToPinyin = map;       // atomic swap: readers see either nothing or a complete table
        _wordToPinyinReady = true;
    }

    /// <summary>Build the Jianpin / first-letter index: maps the initial-letter string of each entry's pinyin to the word.</summary>
    private void BuildInitialsIndex()
    {
        var pairs = new System.Collections.Generic.KeyValuePair<string, List<DictEntry>>[_dict.Count];
        int n = 0;
        foreach (var kv in _dict) pairs[n++] = kv;
        // Chunked over cores: each worker builds a private (prefix -> words) table and they are
        // merged at the end. Single-threaded this pass cost ~2.2 s of the startup budget.
        int chunks = Math.Clamp(Environment.ProcessorCount, 1, 8);
        var parts = new Dictionary<string, List<(string Word, int Freq)>>[chunks];
        System.Threading.Tasks.Parallel.For(0, chunks, c =>
        {
            int lo = (int)((long)n * c / chunks);
            int hi = (int)((long)n * (c + 1) / chunks);
            var table = new Dictionary<string, List<(string Word, int Freq)>>();
            // Dedupe per initials string with a set: the old List.Exists scan was quadratic
            // (the "y" group alone holds thousands of words) and cost seconds at startup.
            var seen = new Dictionary<string, HashSet<string>>();
            for (int i = lo; i < hi; i++)
            {
                var kv = pairs[i];
                var initials = InitialsOf(kv.Key);
                if (initials.Length == 0) continue;
                if (!table.TryGetValue(initials, out var list))
                {
                    // Pre-size with the group's own word count: avoids the 4/8/16... growth ladder on
                    // the big groups (y- and shi- hold thousands of words each).
                    list = new List<(string, int)>(kv.Value.Count);
                    table[initials] = list;
                    seen[initials] = new HashSet<string>(kv.Value.Count, StringComparer.Ordinal);
                }
                var keys = seen[initials];
                foreach (var e in kv.Value)
                {
                    if (keys.Add(e.Word))
                    {
                        list.Add((e.Word, e.Frequency));
                        continue;
                    }
                    // Same word under another reading: keep the highest frequency so the result does
                    // not depend on which group happened to be visited first.
                    for (int j = 0; j < list.Count; j++)
                        if (list[j].Word == e.Word)
                        {
                            if (e.Frequency > list[j].Freq) list[j] = (e.Word, e.Frequency);
                            break;
                        }
                }
            }
            foreach (var kv in table)
                kv.Value.Sort(CompareFreqThenWord);
            parts[c] = table;
        });

        var merged = new Dictionary<string, List<(string Word, int Freq)>>();
        foreach (var part in parts)
            foreach (var kv in part)
            {
                if (!merged.TryGetValue(kv.Key, out var dst))
                {
                    merged[kv.Key] = kv.Value;
                    continue;
                }
                // Same initials string reached from two chunks: concatenate, dedupe by word, re-rank.
                var have = new Dictionary<string, int>(dst.Count, StringComparer.Ordinal);
                for (int i = 0; i < dst.Count; i++) have[dst[i].Word] = i;
                foreach (var e in kv.Value)
                {
                    if (have.TryGetValue(e.Word, out var pos))
                    {
                        if (e.Freq > dst[pos].Freq) dst[pos] = e;
                        continue;
                    }
                    have[e.Word] = dst.Count;
                    dst.Add(e);
                }
                dst.Sort(CompareFreqThenWord);
            }
        _initials = merged;          // atomic swap
        _initialsReady = true;
    }

    /// <summary>Take the initial-letter abbreviation of a pinyin string
    /// (split into syllables and take the first letter of each).</summary>
    private static string InitialsOf(string pinyin) => FuzzyPinyin.InitialsFast(pinyin);

    // QWERTY neighboring keys (used for auto-correction)
    private static readonly Dictionary<char, string> Neighbors = new()
    {
        ['q'] = "wa", ['w'] = "qesa", ['e'] = "wsrd", ['r'] = "etdf", ['t'] = "ryfg",
        ['y'] = "tugh", ['u'] = "yihj", ['i'] = "uojk", ['o'] = "ipkl", ['p'] = "ol",
        ['a'] = "qwsz", ['s'] = "adwexz", ['d'] = "sefcx", ['f'] = "drgvc", ['g'] = "ftbhv",
        ['h'] = "gyjnb", ['j'] = "hukmn", ['k'] = "jilm", ['l'] = "kop",
        ['z'] = "asx", ['x'] = "zsdc", ['c'] = "xdfv", ['v'] = "cfgb", ['b'] = "vghn",
        ['n'] = "bhjm", ['m'] = "njk",
    };

    // Phonetically confusable pairs (common mistypings of initials/finals and front/back nasals):
    // used by the exclusive smart correction (phonetic-variant generation)
    private static readonly (string From, string To)[] SoundPairs =
    {
        ("zh","z"), ("z","zh"),
        ("ch","c"), ("c","ch"),
        ("sh","s"), ("s","sh"),
        ("n","l"), ("l","n"),
        ("r","l"),
        ("h","f"), ("f","h"),
        ("an","ang"), ("ang","an"),
        ("en","eng"), ("eng","en"),
        ("in","ing"), ("ing","in"),
        ("un","ong"), ("ong","un"),
        ("uan","uang"), ("uang","uan"),
    };

    // ---------- v mode (digits / date / calculator) ----------
    private static readonly string[] _cnDigit = { "零","一","二","三","四","五","六","七","八","九" };
    private static readonly string[] _cnUpper = { "零","壹","贰","叁","肆","伍","陆","柒","捌","玖" };

    private static string ToChineseDigits(string s)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var ch in s)
            sb.Append(ch >= '0' && ch <= '9' ? _cnDigit[ch - '0'] : ch);
        return sb.ToString();
    }
    private static string ToUpperDigits(string s)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var ch in s)
            sb.Append(ch >= '0' && ch <= '9' ? _cnUpper[ch - '0'] : ch);
        return sb.ToString();
    }
    private static string ToChineseNumber(int n)
    {
        if (n <= 9) return _cnDigit[n];
        if (n <= 19) return n == 10 ? "十" : "十" + _cnDigit[n - 10];
        int ten = n / 10, one = n % 10;
        var s = _cnDigit[ten] + "十";
        if (one > 0) s += _cnDigit[one];
        return s;
    }
    private static string FormatDate(string body)   // yyyyMMdd -> e.g. 2026-10-22 (Chinese calendar format)
    {
        if (body.Length != 8) return body;
        int y = int.Parse(body.Substring(0, 4));
        int m = int.Parse(body.Substring(4, 2));
        int d = int.Parse(body.Substring(6, 2));
        return $"{y}年{m}月{d}日";
    }
    private static string FormatDateChinese(string body)  // yyyyMMdd -> full Chinese numeral date
    {
        if (body.Length != 8) return "";
        int y = int.Parse(body.Substring(0, 4));
        int m = int.Parse(body.Substring(4, 2));
        int d = int.Parse(body.Substring(6, 2));
        return ToChineseDigits(y.ToString()) + "年" + ToChineseNumber(m) + "月" + ToChineseNumber(d) + "日";
    }
    private static string TryCalc(string expr)   // simple arithmetic: v12+3 -> 15
    {
        string op = ""; int idx = -1;
        foreach (var o in new[] { '+', '-', '*', '/' })
        {
            int i = expr.IndexOf(o);
            if (i > 0) { op = o.ToString(); idx = i; break; }
        }
        if (op.Length == 0 || idx <= 0 || idx >= expr.Length - 1) return "";
        if (!int.TryParse(expr.Substring(0, idx), out var a)) return "";
        if (!int.TryParse(expr.Substring(idx + 1), out var b)) return "";
        switch (op)
        {
            case "+": return (a + b).ToString();
            case "-": return (a - b).ToString();
            case "*": return (a * b).ToString();
            case "/": return b == 0 ? "" : (a / (double)b).ToString("0.##");
        }
        return "";
    }
    private List<string> VModeCandidates(string py)
    {
        var res = new List<string>();
        var body = py.Substring(1);
        if (body.Length == 0) return res;
        if (body.All(char.IsDigit))
        {
            res.Add(body);
            var cn = ToChineseDigits(body);
            if (!res.Contains(cn)) res.Add(cn);
            var up = ToUpperDigits(body);
            if (!res.Contains(up)) res.Add(up);
            if (body.Length == 8)
            {
                var d1 = FormatDate(body);
                if (!res.Contains(d1)) res.Add(d1);
                var d2 = FormatDateChinese(body);
                if (d2.Length > 0 && !res.Contains(d2)) res.Add(d2);
            }
            return res;
        }
        var calc = TryCalc(body);
        if (calc.Length > 0)
        {
            res.Add(calc);
            var calcCn = ToChineseDigits(calc);
            if (!res.Contains(calcCn)) res.Add(calcCn);
        }
        return res;
    }

    /// <summary>Phonetic-variant generation: apply single-step phonetic swaps (initials/finals,
    /// front/back nasals) to a pinyin string, keeping only variants that split fully into syllables
    /// and differ from the original. Exclusive smart correction (candidates appear even on mistyped pinyin).</summary>
    private List<string> SoundVariants(string py)
    {
        if (py.Length < 3 || py.Length > 9) return new List<string>();
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (from, to) in SoundPairs)
        {
            if (py.Contains(from))
            {
                var v = py.Replace(from, to);
                if (v != py && CanDecompose(v)) set.Add(v);
            }
            if (py.Contains(to))
            {
                var v = py.Replace(to, from);
                if (v != py && CanDecompose(v)) set.Add(v);
            }
        }
        return set.ToList();
    }

    /// <summary>Adjacent-key auto-correction: try single-letter swaps to neighboring keys on the buffer;
    /// any dictionary hits become correction results. Only called when there are no candidates.</summary>
    private List<string> AutoCorrectCandidates(string py)
    {
        var result = new List<string>();
        int n = py.Length;
        if (n < 3 || n > 8) return result;   // Too short risks false corrections; too long causes combinatorial explosion
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var scored = new List<(string Word, int Freq)>();

        for (int pos = 0; pos < n; pos++)
        {
            if (!Neighbors.TryGetValue(py[pos], out var nb)) continue;
            foreach (var ch in nb)
            {
                var variant = py.Substring(0, pos) + ch + py.Substring(pos + 1);
                if (variant == py || seen.Contains(variant)) continue;
                seen.Add(variant);
                // Only accept corrections that split fully into legal syllables;
                // this kills noise from dropped illegal tails
                if (!CanDecompose(variant)) continue;
                foreach (var e in GetDictWords(variant))
                {
                    if (!scored.Exists(x => x.Word == e.Word))
                        scored.Add((e.Word, e.Frequency));
                }
            }
        }

        // Sort by word frequency descending: high-frequency corrections (e.g. nihao -> "hello") float to the top
        scored.Sort((a, b) => b.Freq.CompareTo(a.Freq));
        for (int i = 0; i < scored.Count && i < 8; i++)
            result.Add(scored[i].Word);
        return result;
    }

    private void LoadDictFromText(string path)
    {
        var temp = new Dictionary<string, List<(string Word, int Freq)>>();
        foreach (var raw in File.ReadLines(path))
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
            if (!temp.TryGetValue(py, out var list))
                temp[py] = list = new List<(string, int)>();
            int idx = list.FindIndex(e => e.Word == word);
            if (idx >= 0)
            {
                if (freq > list[idx].Freq) list[idx] = (word, freq);
            }
            else list.Add((word, freq));
        }
        foreach (var kv in temp)
        {
            var entries = new List<DictEntry>(kv.Value.Count);
            foreach (var (word, freq) in kv.Value)
                entries.Add(new DictEntry { Word = word, Frequency = freq });
            entries.Sort((a, b) =>
            {
                int c = b.Frequency.CompareTo(a.Frequency);
                return c != 0 ? c : string.CompareOrdinal(a.Word, b.Word);   // deterministic ties
            });
            _dict[kv.Key] = entries;
        }
    }

    public void Lock(string pinyin, string word)
        => _locked[pinyin.ToLowerInvariant()] = word;

    /// <summary>Reported when the user commits text, for the exclusive smart-correction memory:
    /// if pinyin is not word's standard reading (the user mistyped), record a misspelling (pinyin -> word);
    /// next time pinyin is typed, word is pulled to the front directly.</summary>
    public void LearnOnCommit(string pinyin, string word)
    {
        var py = pinyin.ToLowerInvariant();
        if (py.Length == 0 || word.Length == 0 || _misspellStore == null) return;
        // Out-of-dictionary words (user-coined new words) are not judged as misspellings, to avoid noise
        if (!_wordToPinyinReady || !_wordToPinyin.TryGetValue(word, out var pys)) return;
        if (pys.Contains(py)) return;   // It is already the standard pinyin, so not a misspelling
        _misspellStore(py, word);
    }

    /// <summary>Called on every committed text (keeps the context window + learns 2-gram / 3-gram word pairs),
    /// for sentence prediction.</summary>
    public void ReportCommit(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        // 繁简输出 mode: candidates were emitted in traditional form; fold back so the learned
        // n-gram / context statistics keep a single alphabet (simplified, as the dictionary is).
        if (TraditionalOutput) text = ToInternal(text);
        if (_context.Count >= 2)
        {
            var prev = _context[^1];
            var prev2 = _context[^2];
            if (prev != text)   // Don't re-learn the same word committed consecutively
            {
                if (!_bigram.TryGetValue(prev, out var m)) _bigram[prev] = m = new Dictionary<string, int>();
                m.TryGetValue(text, out var c);
                m[text] = c + 1;
                // 3-gram: last two preceding words -> current word
                var tkey = prev2 + "|" + prev;
                if (!_trigram.TryGetValue(tkey, out var t)) _trigram[tkey] = t = new Dictionary<string, int>();
                t.TryGetValue(text, out var tc);
                t[text] = tc + 1;
            }
        }
        else if (_context.Count > 0)
        {
            var prev = _context[^1];
            if (prev != text)
            {
                if (!_bigram.TryGetValue(prev, out var m)) _bigram[prev] = m = new Dictionary<string, int>();
                m.TryGetValue(text, out var c);
                m[text] = c + 1;
            }
        }
        _context.Add(text);
        if (_context.Count > 16) _context.RemoveAt(0);   // Window 16 (was 8)

        // Custom phrases: when committed text matches a phrase, bump its frequency and write back
        // (recently used floats to the top)
        BumpPhrase(text);
    }

    /// <summary>Phrase usage counter: if committed text matches a phrase, bump its frequency and persist it.</summary>
    private void BumpPhrase(string text)
    {
        bool bumped = false;
        foreach (var list in _phrases.Values)
        {
            foreach (var p in list)
            {
                if (string.Equals(p.Text, text, StringComparison.Ordinal))
                {
                    p.Freq++;
                    bumped = true;
                }
            }
        }
        if (bumped) SavePhrases();
    }

    /// <summary>The most recently committed text (carried as context for AI cloud association).</summary>
    public string LastCommittedText => _context.Count > 0 ? _context[^1] : "";

    /// <summary>Context prediction: prefer the 3-gram (last two preceding words), fall back to the
    /// 2-gram (last word); only pick strong following words whose pinyin starts with the current input.</summary>
    private List<string> ContextPredictions(string fullPy)
    {
        var result = new List<string>();
        if (_context.Count == 0 || fullPy.Length == 0) return result;
        if (_context.Count >= 2)
        {
            var tkey = _context[^2] + "|" + _context[^1];
            if (_trigram.TryGetValue(tkey, out var ts) && ts.Count > 0)
            {
                foreach (var kv in ts.OrderByDescending(x => x.Value))
                {
                    var word = kv.Key;
                    if (!_wordToPinyinReady || !_wordToPinyin.TryGetValue(word, out var pys)) continue;
                    foreach (var p in pys)
                        if (p.StartsWith(fullPy, StringComparison.Ordinal))
                        {
                            result.Add(word);
                            break;
                        }
                    if (result.Count >= 3) break;
                }
                if (result.Count > 0) return result;   // 3-gram hits take priority
            }
        }
        var last = _context[^1];
        if (!_bigram.TryGetValue(last, out var nexts) || nexts.Count == 0) return result;
        foreach (var kv in nexts.OrderByDescending(x => x.Value))
        {
            var word = kv.Key;
            if (!_wordToPinyinReady || !_wordToPinyin.TryGetValue(word, out var pys)) continue;
            foreach (var p in pys)
                if (p.StartsWith(fullPy, StringComparison.Ordinal))
                {
                    result.Add(word);
                    break;
                }
            if (result.Count >= 3) break;
        }
        return result;
    }

    public void LoadLocks(IReadOnlyDictionary<string, string> locks)
    {
        foreach (var kv in locks)
            _locked[kv.Key.ToLowerInvariant()] = kv.Value;
    }

    public void Append(char c)
    {
        if (c >= 'A' && c <= 'Z') c = (char)(c + 32);
        if (c >= 'a' && c <= 'z') { _buffer.Add(c); RecomputeEnglish(); return; }
        // Shuangpin (MS/Sogou): ';' is the "ing" key, accepted as a Shuangpin letter
        if (c == ';' && UsesSemicolonKey) { _buffer.Add(c); RecomputeEnglish(); return; }
        // v mode: when the buffer starts with v, additionally accept digits and arithmetic operators
        if (_buffer.Count > 0 && _buffer[0] == 'v'
            && ((c >= '0' && c <= '9') || c == '+' || c == '-' || c == '*' || c == '/'))
            _buffer.Add(c);
        RecomputeEnglish();
    }

    public void Backspace()
    {
        if (_buffer.Count > 0) _buffer.RemoveAt(_buffer.Count - 1);
        RecomputeEnglish();
    }

    public void Clear()
    {
        _buffer.Clear();
        _isEnglish = false;
    }

    private string FullPinyin()
    {
        var py = Buffer;
        return ShuangpinEnabled ? (Shuangpin.Decode(py, _spDecode) ?? py) : py;
    }

    /// <summary>Refresh the "inlined English" flag based on the current buffer (decoded full pinyin).</summary>
    private void RecomputeEnglish()
    {
        if (_buffer.Count == 0) { _isEnglish = false; return; }
        var py = Buffer;
        // v mode (digits/date/calculator) is not treated as English; empty buffer does not count
        if (!ShuangpinEnabled && py[0] == 'v') { _isEnglish = false; return; }
        _isEnglish = !CanFormPinyin(FullPinyin());
    }

    /// <summary>Smart Chinese-English mixed input (multilingual DAG + Viterbi approximation): the whole
    /// string is matched simultaneously against Chinese pinyin segments and English word segments.
    /// Greedy splitting -- wherever an English word (>=3 letters) hits, cut an English segment; the rest
    /// accumulates as Chinese segments; each Chinese segment runs sentence-level Viterbi conversion,
    /// English segments restore the original casing, and a smart space (Han/Latin spacing) is inserted at
    /// Chinese-English boundaries.
    /// Example: wozaixiepython -> "I am writing python"; pythonzai -> "python is at";
    /// wo python xie -> "I python write".
    /// Pure Chinese input (e.g. nihao) has no English segment, produces no mixed candidate, and is never
    /// hijacked by English.</summary>
    private List<string> MixedZhEnCandidates(string py)
    {
        var outList = new List<string>();
        if (py.Length < 4) return outList;
        var lower = py.ToLowerInvariant();

        // Greedy split: match an English word segment anywhere (>=3 letters, longest match wins);
        // everything else is a Chinese segment
        var parts = new List<(string text, bool eng)>();
        int i = 0, n = py.Length;
        while (i < n)
        {
            string? bestEng = null;
            int bestLen = 0;
            foreach (var en in CommonEnglish)
            {
                if (en.Length < 3 || i + en.Length > n) continue;
                if (en.Length > bestLen &&
                    string.Compare(lower, i, en, 0, en.Length, StringComparison.Ordinal) == 0)
                { bestEng = en; bestLen = en.Length; }
            }
            if (bestEng != null)
            {
                if (parts.Count > 0 && parts[^1].eng)
                { var t = parts[^1]; t.text += bestEng; parts[^1] = t; }
                else parts.Add((bestEng, true));
                i += bestLen;
            }
            else
            {
                int j = i;
                while (j < n)
                {
                    bool isEngStart = false;
                    foreach (var en in CommonEnglish)
                        if (en.Length >= 3 && j + en.Length <= n &&
                            string.Compare(lower, j, en, 0, en.Length, StringComparison.Ordinal) == 0)
                        { isEngStart = true; break; }
                    if (isEngStart) break;
                    j++;
                }
                if (j > i)
                {
                    if (parts.Count > 0 && !parts[^1].eng)
                    { var t = parts[^1]; t.text += py.Substring(i, j - i); parts[^1] = t; }
                    else parts.Add((py.Substring(i, j - i), false));
                    i = j;
                }
                else { parts.Add((py.Substring(i, 1), false)); i++; }   // Fallback: single-character Chinese segment
            }
        }

        // Only generate a mixed candidate when there is at least one English segment
        // (pure Chinese input is never hijacked by English)
        if (!parts.Any(p => p.eng)) return outList;

        // Process each segment: English segments restore original casing; Chinese segments run sentence Viterbi
        var zhList = new List<string>();
        var typeList = new List<bool>();
        foreach (var p in parts)
        {
            if (p.eng)
            {
                zhList.Add(RestoreCase(py, p.text));
                typeList.Add(true);
            }
            else
            {
                if (p.text.Length == 0) { zhList.Add(""); typeList.Add(false); continue; }
                string zhFull = ShuangpinEnabled ? (Shuangpin.Decode(p.text, _spDecode) ?? p.text) : p.text;
                if (!CanFormPinyin(zhFull)) return outList;
                var sent = SentenceCandidates(zhFull);
                if (sent.Count == 0) return outList;
                zhList.Add(sent[0]);
                typeList.Add(false);
            }
        }

        // Concatenate: add a space at Chinese-English boundaries (Han/Latin spacing)
        var sb = new System.Text.StringBuilder();
        for (int k = 0; k < zhList.Count; k++)
        {
            if (k > 0 && typeList[k - 1] != typeList[k]) sb.Append(' ');
            sb.Append(zhList[k]);
        }
        if (sb.Length > 0) outList.Add(sb.ToString());
        return outList;
    }

    /// <summary>Restore an English word's casing from the user's raw keystrokes:
    /// all-caps -> PYTHON; initial-cap -> Python; otherwise lowercase.</summary>
    private static string RestoreCase(string py, string eng)
    {
        int idx = py.IndexOf(eng, StringComparison.OrdinalIgnoreCase);
        if (idx < 0 || idx + eng.Length > py.Length) return eng.ToLowerInvariant();
        bool allUpper = true, firstUpper = false;
        for (int k = idx; k < idx + eng.Length; k++)
        {
            if (char.IsLower(py[k])) allUpper = false;
            if (k == idx && char.IsUpper(py[k])) firstUpper = true;
        }
        if (allUpper) return eng.ToUpperInvariant();
        if (firstUpper) return char.ToUpperInvariant(eng[0]) + eng.Substring(1);
        return eng.ToLowerInvariant();
    }

    /// <summary>Whether a string of characters can form pinyin (splits fully into syllables,
    /// or the remaining tail is a legal syllable prefix).</summary>
    private static bool CanFormPinyin(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        int n = s.Length;
        var seg = new bool[n + 1];
        seg[0] = true;
        for (int i = 1; i <= n; i++)
            for (int len = 1; len <= Math.Min(6, i); len++)
                if (seg[i - len] && SyllableTable.IsSyllable(s.Substring(i - len, len)))
                {
                    seg[i] = true;
                    break;
                }
        if (seg[n]) return true;
        // The tail may be a "prefix" of some legal syllable (still composing pinyin)
        for (int j = 0; j < n; j++)
            if (seg[j])
            {
                var tail = s.Substring(j);
                if (tail.Length <= 6 && SyllableTable.IsPrefix(tail)) return true;
            }
        return false;
    }

    /// <summary>Query candidates for an arbitrary pinyin string (does not touch the current input buffer;
    /// used by the TSF pipe server).</summary>
    public List<string> GetCandidatesFor(string pinyin)
    {
        var saved = _buffer.ToArray();
        _buffer.Clear();
        _buffer.AddRange(pinyin);
        var result = GetCandidatesCore();
        _buffer.Clear();
        _buffer.AddRange(saved);
        return ToOutputList(result);
    }

    /// <summary>Candidates in the configured output form (traditional when the 繁简 toggle is on).</summary>
    public List<string> GetCandidates() => ToOutputList(GetCandidatesCore());

    private List<string> GetCandidatesCore()
    {
        var py = Buffer;
        // Shuangpin mode: decode the buffer (Shuangpin code) into full pinyin for
        // dictionary / sentence / Jianpin / emoji lookup
        var fullPy = ShuangpinEnabled ? (Shuangpin.Decode(py, _spDecode) ?? py) : py;
        var result = new List<string>();
        bool strongHit = false;
        if (py.Length == 0) return result;

        // Refresh the "inlined English" flag (the pipe direct-query GetCandidatesFor also goes through here)
        RecomputeEnglish();

        // 0) v mode (digits / date / calculator) -- enters when input starts with v
        // (disabled in Shuangpin mode, to avoid hijacking the zh code)
        if (!ShuangpinEnabled && py.Length >= 2 && py[0] == 'v')
        {
            foreach (var c in VModeCandidates(py))
            {
                AddUnique(result, c);
                if (result.Count >= MaxCandidates) return result;
            }
            return result;
        }

        // 0.2) Custom phrases: type an abbreviation to commit a long text in one key
        // (user-defined, pinned to top with highest priority, sorted by usage frequency --
        // recently used floats up)
        if (_phrases.TryGetValue(py, out var phraseList))
        {
            var ordered = phraseList.OrderByDescending(p => p.Freq).ToList();
            foreach (var p in ordered)
            {
                AddUnique(result, p.Text);
                strongHit = true;
                if (result.Count >= MaxCandidates) break;
            }
            if (result.Count >= MaxCandidates) return result;
        }

        // 0.3) Exclusive Chinese-English-Japanese mixed input: a full hit on a Japanese word
        // (kawaii/sushi/arigatou) -> prioritize it directly;
        //      only a prefix match, or the buffer contains Japanese feature sounds -> offer Japanese only when
        //      it "cannot form pinyin" or "pinyin has no strong hit", so that strong pinyin words like
        //      shi(am)/kou(mouth) are not hijacked by kana.
        if (!ShuangpinEnabled && py.Length >= 3 && LooksJapanese(py))
        {
            var lower = py.ToLowerInvariant();
            bool fullHit = JapanWords.ContainsKey(lower);
            bool prefixHit = false;
            foreach (var k in JapanWords.Keys)
                if (k.StartsWith(lower, StringComparison.Ordinal)) { prefixHit = true; break; }
            if (fullHit || ((prefixHit || !CanFormPinyin(fullPy)) && !HasStrongDictHit(fullPy)))
            {
                var jp = JapaneseCandidates(py);
                if (jp.Count > 0)
                {
                    foreach (var c in jp)
                    {
                        AddUnique(result, c);
                        if (result.Count >= MaxCandidates) break;
                    }
                    if (result.Count > 0)
                    {
                        strongHit = true;
                        // A full Japanese-word hit returns immediately without mixing pinyin;
                        // prefix/feature-sound hits keep going through pinyin (both are offered)
                        if (fullHit) return result;
                    }
                }
            }
        }

        // 0.5) Exclusive: context sentence prediction -- the strongly associated following word of the
        //      last committed word, pinned to the top.
        //      Example: after committing "I", typing m -> directly predicts the plural suffix
        //      (we/us); after "today", typing t -> predicts "day".
        foreach (var w in ContextPredictions(fullPy))
        {
            AddUnique(result, w);
            strongHit = true;
            if (result.Count >= MaxCandidates) return result;
        }

        // 0.6) Exclusive: smart Chinese-English mixed input -- probabilistic splitting of the whole
        //      string into "Chinese pinyin segments + English words"
        //      Example: wozaixiepython -> "I am writing python"; niupython -> "awesome python"
        if (MixedZhEnEnabled && py.Length >= 4 && py[0] != 'v')
        {
            foreach (var m in MixedZhEnCandidates(py))
            {
                AddUnique(result, m);
                strongHit = true;
                if (result.Count >= MaxCandidates) return result;
            }
        }

        // 0.7) Exclusive: multi-char Jianpin priority (MS-style pinning) -- e.g.
        //      "no problem" -> wtbd, "LOL I'm dying" -> xswl, "don't know" -> bzd.
        //      Fully matched multi-char Jianpin words (length >=3) are inserted near the front of the
        //      candidate list, beating w/t/b/d single-character splits;
        //      3-6 letter Jianpin covers 2-5 char words. Single/double-char Jianpin still goes through section 5.
        if (JianpinEnabled && fullPy.Length >= 3 && fullPy.Length <= 6)
        {
            if (_initialsReady && _initials.TryGetValue(fullPy, out var abbr))
            {
                var multi = abbr.Where(x => x.Word.Length >= 3).ToList();
                if (multi.Count > 0)
                {
                    // Jianpin ties are ranked by "word frequency + preceding context (Bigram)" combined:
                    // context collocations float to the top (MS-style)
                    // Example: after "this", typing wtbd -> "no problem" outranks other expansions
                    var prev = _context.Count > 0 ? _context[^1] : "";
                    var ranked = multi
                        .Select(x => (Word: x.Word, Score: x.Freq + TransScore(prev, x.Word) * 2500.0))
                        .OrderByDescending(x => x.Score)
                        .ToList();
                    int at = 0;
                    foreach (var (w, _) in ranked)
                    {
                        if (result.Contains(w)) continue;
                        result.Insert(at++, w);
                        strongHit = true;
                    }
                    if (result.Count >= MaxCandidates) return result;
                }
            }
        }

        // 1) User-locked words
        if (_locked.TryGetValue(py, out var lockedWord) && lockedWord.Length > 0)
        {
            AddUnique(result, lockedWord);
            strongHit = true;
        }

        // 1.5) Exclusive: personal misspelling memory -- if the user previously mistyped this pinyin and
        //      corrected to a standard word, offer it first
        //      (e.g. if the user often types zongguo but wants "China", then every zongguo pins "China" to top)
        if (_misspellProvider != null)
        {
            foreach (var w in _misspellProvider(py))
            {
                AddUnique(result, w);
                strongHit = true;
                if (result.Count >= MaxCandidates) return result;
            }
        }

        // 1.6) Domain adaptation: in a code context, prefer programming terms
        // (bianliang -> "variable" rather than the common homophone)
        if (IsCodeContext() && CodeTerms.TryGetValue(fullPy, out var codeWords))
        {
            foreach (var w in codeWords)
            {
                AddUnique(result, w);
                strongHit = true;
                if (result.Count >= MaxCandidates) return result;
            }
        }

        // 2) Words the user has learned that the dictionary does not know (a genuinely new word).
        //    Learned words that the dictionary already has are only *boosted* inside the tiers, so a
        //    habit of picking 尼号 three times cannot push 你号/拟好 off their places.
        if (_learnedProvider != null)
        {
            _dict.TryGetValue(py, out var known);
            foreach (var w in _learnedProvider(py))
            {
                if (known != null && known.Exists(x => x.Word == w)) continue;
                AddUnique(result, w);
                strongHit = true;
                if (result.Count >= MaxCandidates) return result;
            }
        }

        // 2.5) Sentence association: when the current pinyin is a prefix of a learned sentence,
        // complete that sentence / common collocation. Words the dictionary already has are not
        // repeated here: an exact-key hit would otherwise list 尼号 (3 picks) above 你号 again.
        if (_learnedPrefixProvider != null && fullPy.Length >= 2)
        {
            _dict.TryGetValue(fullPy, out var knownP);
            foreach (var w in _learnedPrefixProvider(fullPy))
            {
                if (knownP != null && knownP.Exists(x => x.Word == w)) continue;
                AddUnique(result, w);
                strongHit = true;
                if (result.Count >= MaxCandidates) return result;
            }
        }

        // 3.1) Exclusive: phonetic-confusion correction -- when a high-frequency word from a phonetic
        //      variant is "markedly higher than the current pinyin hit (>2x)", offer it first.
        //      Example: zongguo (hits low-freq homophone) -> "China" (zhongguo, high-freq) inserted at front;
        //               nai (hits mid-freq words) -> "come" (lai, high-freq) inserted ahead.
        //      If the current input already hits a higher-frequency word
        //      (e.g. shi->"is" is far above phonetic si's "four/dead"), do not correct -- zero noise.
        //      New rule: never rewrite a pinyin that already forms an exact dictionary phrase.
        //      nishi must stay 你是 instead of being "corrected" to 尼斯 (a nisi reading) just
        //      because 尼斯 happens to carry a bigger raw frequency number.
        bool hasExactPhrase = false;
        if (_dict.TryGetValue(fullPy, out var exactHits))
            foreach (var e in exactHits)
                if (e.Word.Length >= 2) { hasExactPhrase = true; break; }
        if (!ShuangpinEnabled && !hasExactPhrase)
        {
            var dictWords = GetDictWords(fullPy);
            int curTop = dictWords.Count > 0 ? dictWords[0].Frequency : 0;
            foreach (var v in SoundVariants(py))
            {
                var w = GetDictWords(v);
                if (w.Count > 0 && w[0].Frequency >= 800 && w[0].Frequency > curTop * 2)
                {
                    AddUnique(result, w[0].Word);
                    strongHit = true;
                }
                // Dynamic long/short-sentence correction (sentence-level): phonetic variants also run
                // sentence Viterbi.
                // Example: zhonggou (typo on gou) -> variant zhongguo; if the whole-sentence "China" is
                // markedly high-frequency, pin it ahead.
                // Penalty threshold (same as single-word): the variant high-freq word must be >2x the
                // original; otherwise it is treated as noise and not corrected. The original candidate
                // is always kept further down.
                var vSent = SentenceCandidates(v);
                if (vSent.Count > 0)
                {
                    var wv = GetDictWords(v);
                    int vTop = wv.Count > 0 ? wv[0].Frequency : 0;
                    if (vTop >= 800 && vTop > curTop * 2)
                    {
                        AddUnique(result, vSent[0]);
                        strongHit = true;
                    }
                }
            }
        }

        // 3) Dictionary entries directly hit by the whole pinyin (e.g. shi -> is/time/market...;
        //    when fuzzy pinyin is on, confusable readings are merged in)
        foreach (var e in GetDictWords(fullPy))
        {
            AddUnique(result, e.Word);
            strongHit = true;
            if (result.Count >= MaxCandidates) return result;
        }

        // 4) Word-level Viterbi sentence candidates
        foreach (var s in SentenceCandidates(fullPy))
        {
            AddUnique(result, s);
            if (result.Count >= MaxCandidates) break;
        }

        // 4.5) MS-style single-character fallback layer: after whole words, offer the most frequent
        //      single chars of the FIRST syllable (xuexi -> 学习|学系|学|穴|血|雪). Without it the tail
        //      of the first page was filled with rare two-char names (薛曦/薛熙) instead of usable chars.
        if (!ShuangpinEnabled && fullPy.Length >= 2)
        {
            var syls = FuzzyPinyin.SplitIntoSyllables(fullPy);
            if (syls.Count >= 2)
            {
                var chars = new List<string>(4);
                foreach (var e in GetDictWords(syls[0]))
                {
                    if (e.Word.Length != 1) continue;
                    if (chars.Contains(e.Word)) continue;
                    chars.Add(e.Word);
                    if (chars.Count >= 4) break;
                }
                // Two syllables means a short word: Microsoft puts these right after its few whole-word
                // candidates (xuexi -> 学习 学系 血洗 学 穴 血 雪), so slide them in at position 3 instead
                // of appending behind a long tail of rare two-char names.
                // Microsoft fills the page with singles only when interesting whole words run out: xuexi has
                // three words and then 学 穴 血 雪, while nihao has six and shows none. "Interesting"
                // is decided by frequency -- 谑戏 (30) is not worth a slot, 倪浩 (600) is.
                bool wordsRunOut = result.Count <= 3 || FreqOf(fullPy, result[3]) < 400;
                if (chars.Count > 0 && wordsRunOut)
                {
                    if (syls.Count == 2) result.InsertRange(Math.Min(3, result.Count), chars);
                    else result.AddRange(chars);
                }
            }
        }

        // 4.6) Kaomoji slot: Microsoft keeps one face near the top of the first page for chattier
        //      syllables (nihao -> 你好 你号 拟好 倪浩 \(^o^)/ ...). Only inserted when the pinyin has
        //      a dedicated entry, and never ahead of the first four real candidates.
        if (_kaomoji.TryGetValue(fullPy, out var faces) && faces.Count > 0)
        {
            int at = Math.Min(4, result.Count);
            var add = new List<string>(2);
            foreach (var (face, _) in faces)
            {
                if (result.Contains(face) || add.Contains(face)) continue;
                add.Add(face);
                if (add.Count >= 2) break;
            }
            result.InsertRange(at, add);
        }

        // 5) Jianpin / initial letters (e.g. bj -> "Beijing", zg -> "China") -- for short/medium-short input
        //    (toggleable); multi-char Jianpin is already pinned at 0.7
        if (JianpinEnabled && fullPy.Length >= 2 && fullPy.Length <= 6)
        {
            if (_initialsReady && _initials.TryGetValue(fullPy, out var abbr))
            {
                foreach (var (w, _) in abbr)
                {
                    AddUnique(result, w);
                    strongHit = true;
                    if (result.Count >= MaxCandidates) return result;
                }
            }
        }

        // 5.5) emoji triggered by pinyin (e.g. xin -> ❤️) -- appended after ordinary words
        if (_emoji.TryGetValue(fullPy, out var emoList))
        {
            foreach (var (emo, _) in emoList)
            {
                AddUnique(result, emo);
                if (result.Count >= MaxCandidates) return result;
            }
        }

        // 5.55) Exclusive: AI context association -- phrases/emoji related to the preceding word
        //      (semantic association), placed before pinyin-prefix association so it stays reachable on
        //      the first few pages (one-key commit).
        //      Example: after committing "happy", typing x -> 😂/haha right after ordinary candidates;
        //      after "thanks" -> 🙏/you are welcome.
        foreach (var a in ContextAssociations(fullPy))
        {
            AddUnique(result, a);
            if (result.Count >= MaxCandidates) break;
        }

        // 5.6) Pinyin-prefix association: when the buffer is a prefix of some longer full pinyin,
        //      append words that start with it, achieving "candidates appear as you type"
        //      (type n -> common n-initial chars, type wo -> "I am"/"I love"...).
        //      Always appended after existing candidates (as associative supplement);
        //      full hits still rank first.
        if (fullPy.Length >= 1)
        {
            foreach (var w in PrefixCandidates(fullPy))
            {
                AddUnique(result, w);
                if (result.Count >= MaxCandidates) break;
            }
        }

        // 6) Auto-correction (adjacent keys) -- only when there are no candidates at all
        if (!ShuangpinEnabled && result.Count == 0)
        {
            foreach (var w in AutoCorrectCandidates(py))
            {
                AddUnique(result, w);
                strongHit = true;
                if (result.Count >= MaxCandidates) return result;
            }
        }

        // 6.5) Exclusive: phonetic-confusion correction already ran before whole-string decomposition
        // (see 3.1); not repeated here.

        // 7) Chinese-English-Japanese mixed input: lock/learned/whole-string dictionary/Jianpin/
        // correction all have no strong hit, and the buffer cannot form pinyin
        if (_isEnglish && py.Length >= 2 && !strongHit)
        {
            // 7.1) Exclusive: Japanese mixed input -- only when it looks Japanese (romaji features /
            //      dictionary hit) do we directly output Japanese words/kana
            //      (e.g. arigatou -> ありがとう);
            //      otherwise it is plain English (e.g. python), so it goes through inlined-English with
            //      an automatic space, preventing English words from being hijacked by kana
            if (LooksJapanese(py))
            {
                var jp = JapaneseCandidates(py);
                if (jp.Count > 0)
                {
                    result.Clear();
                    result.AddRange(jp);
                }
                else
                {
                    result.Clear();
                    result.Add(" " + py);   // Inlined English: leading space separates it from Chinese
                }
            }
            else
            {
                result.Clear();
                result.Add(" " + py);   // Inlined English: leading space separates it from Chinese
                                        // (smart space auto-added by Chinese-English mixed input)
            }
        }

        return result;
    }

    private static void AddUnique(List<string> list, string s)
    {
        if (!list.Contains(s)) list.Add(s);
    }

    /// <summary>AI context association: phrases/emoji related to the last preceding word
    /// (emoji are offered directly; phrases require a pinyin-prefix match).</summary>
    private List<string> ContextAssociations(string fullPy)
    {
        var result = new List<string>();
        if (_context.Count == 0) return result;
        var last = _context[^1];
        if (!_ctxAssoc.TryGetValue(last, out var assocs) || assocs.Count == 0) return result;
        foreach (var a in assocs)
        {
            bool isEmoji = a.Any(ch => char.IsSurrogate(ch));   // Contains a surrogate pair -> emoji
            if (isEmoji) result.Add(a);
            else if (_wordToPinyinReady && _wordToPinyin.TryGetValue(a, out var pys))
            {
                foreach (var p in pys)
                    if (p.StartsWith(fullPy, StringComparison.Ordinal)) { result.Add(a); break; }
            }
        }
        return result;
    }

    /// <summary>Greedy romaji splitting to kana (covers the gojuon basics, including yoon).</summary>
    private string RomajiToKana(string romaji)
    {
        var sb = new System.Text.StringBuilder();
        int i = 0;
        while (i < romaji.Length)
        {
            bool matched = false;
            for (int len = 3; len >= 1; len--)
            {
                if (i + len > romaji.Length) continue;
                var seg = romaji.Substring(i, len);
                if (KanaMap.TryGetValue(seg, out var k))
                {
                    sb.Append(k);
                    i += len;
                    matched = true;
                    break;
                }
            }
            if (!matched) i++;   // Skip unknown characters
        }
        return sb.ToString();
    }

    /// <summary>Whether a romaji string "looks like a Japanese word": it matches a common Japanese
    /// word prefix, or contains a Japanese feature syllable.
    /// Prevents ordinary pinyin / mistypes from being hijacked by kana conversion
    /// (e.g. zongguo should not become ぞんぐお).</summary>
    private bool LooksJapanese(string py)
    {
        var lower = py.ToLowerInvariant();
        if (CommonEnglish.Contains(lower)) return false;
        foreach (var k in JapanWords.Keys)
            if (k.StartsWith(lower, StringComparison.Ordinal)) return true;
        string[] features =
        {
            "shi","chi","tsu","tou","shou","sou","ou","kka","kko","kku",
            "nni","nna","nno","nnu","ddu","ssu","jji","ii","uwa",
            "nya","rya","kya","gya","bya","pya","nyo","ryo","kyo","gya"
        };
        foreach (var f in features)
            if (lower.Contains(f)) return true;
        return false;
    }

    /// <summary>Japanese mixed-input candidates: romaji -> common Japanese words (direct lookup + prefix)
    /// plus kana conversion.</summary>
    private List<string> JapaneseCandidates(string py)
    {
        var result = new List<string>();
        var lower = py.ToLowerInvariant();
        if (JapanWords.TryGetValue(lower, out var w))
            result.Add(w);
        foreach (var kv in JapanWords)
            if (kv.Key.StartsWith(lower, StringComparison.Ordinal) && !result.Contains(kv.Value))
                result.Add(kv.Value);
        var kana = RomajiToKana(lower);
        if (kana.Length > 0 && !result.Contains(kana))
            result.Add(kana);
        if (result.Count > 8) result = result.GetRange(0, 8);
        return result;
    }

    /// <summary>
    /// Pinyin-prefix candidates: walk the dictionary and find all words whose "full pinyin starts
    /// with the current buffer", taking the Top by word frequency descending.
    /// Achieves candidates-as-you-type (type n -> words starting with ni/na/nen...).
    /// </summary>
    /// <summary>Word-level prefix association: type n -> common n-initial chars,
    /// type wo -> "I am"/"I love"... .
    /// The first 1-2 letters go through the pre-index O(1); longer prefixes go through first-letter
    /// bucket StartsWith filtering (the range is already small).</summary>
    private List<string> PrefixCandidates(string py)
    {
        if (py.Length == 0) return new List<string>();
        if (py.Length == 1)
        {
            // One letter = characters first (我/为/问/...), then words starting with it -- MS Pinyin's
            // single-letter behaviour, and deep enough to fill many pages.
            var one = new List<string>(CharTop + TopOne);
            if (_charTop.TryGetValue(py, out var chars))
                foreach (var e in chars) one.Add(e.Word);
            if (_preTop.TryGetValue(py, out var pre))
                foreach (var e in pre)
                    if (e.Word.Length > 1) one.Add(e.Word);
            return one;
        }
        if (py.Length == 2)
        {
            if (_preTop.TryGetValue(py, out var top))
            {
                // Probabilistic prediction: directly return candidates ranked by
                // "word frequency + multi-char bonus" (no fixed char/word tiering)
                var r = new List<string>(top.Count);
                foreach (var e in top) r.Add(e.Word);
                return r;
            }
            return new List<string>();
        }
        if (!_pyByFirst.TryGetValue(py[0], out var keys))
            return new List<string>();
        var scored = new List<(string Word, int Freq)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var k in keys)
        {
            if (!k.StartsWith(py, StringComparison.Ordinal)) continue;
            foreach (var e in _dict[k])
            {
                if (seen.Add(e.Word)) scored.Add((e.Word, e.Frequency));
            }
        }
        scored.Sort((a, b) => b.Freq.CompareTo(a.Freq));
        var result = new List<string>();
        for (int i = 0; i < scored.Count && i < TopRest; i++)
            result.Add(scored[i].Word);
        return result;
    }

    /// <summary>Build the prefix index: (1) bucket by first letter (for long prefixes),
    /// (2) Top pre-index for the first 1-2 letters (for single/double letters).</summary>
    /// <summary>Jianpin pool ordering: frequency desc, word ordinal asc (deterministic across builds).</summary>
    private static int CompareFreqThenWord((string Word, int Freq) a, (string Word, int Freq) b)
    {
        int c = b.Freq.CompareTo(a.Freq);
        return c != 0 ? c : string.CompareOrdinal(a.Word, b.Word);
    }

    /// <summary>Diagnostic: order-sensitive signature of the built candidate indexes. Loading the
    /// baked pools from the .bin and rebuilding them from the dictionary must yield the same value.</summary>
    public string IndexSignature()
    {
        ulong h = 1469598103934665603UL;
        void Mix(string s)
        {
            foreach (var c in s) { h ^= c; h *= 1099511628211UL; }
            h ^= 0xFFFFUL; h *= 1099511628211UL;
        }
        void MixPool(Dictionary<string, List<DictEntry>> pool)
        {
            var keys = new List<string>(pool.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (var k in keys)
            {
                Mix(k);
                foreach (var e in pool[k]) Mix(e.Word);
            }
        }
        MixPool(_charTop);
        MixPool(_preTop);
        var abbrKeys = new List<string>(_initials.Keys);
        abbrKeys.Sort(StringComparer.Ordinal);
        foreach (var k in abbrKeys)
        {
            Mix(k);
            foreach (var (word, _) in _initials[k]) Mix(word);
        }
        return $"{_charTop.Count}/{_preTop.Count}/{_initials.Count}/{h:X16}";
    }

    /// <summary>Resolve the compile-time candidate pools from (groupId, wordIndex) references.
    /// Returns false if anything looks inconsistent, so the caller can rebuild from the dictionary.</summary>
    private bool MaterializeIndexes(DictIndexBlob blob, List<string> keys, List<List<DictEntry>> groups)
    {
        if (keys.Count != groups.Count || blob.ValidGids.Count == 0) return false;

        _pyByFirst.Clear();
        _preTop.Clear();
        _charTop.Clear();
        foreach (var g in blob.ValidGids)
        {
            if ((uint)g >= (uint)keys.Count) return false;
            var key = keys[g];
            if (key.Length == 0) continue;
            if (!_pyByFirst.TryGetValue(key[0], out var list))
                _pyByFirst[key[0]] = list = new List<string>();
            list.Add(key);
        }
        if (!ResolvePool(blob.CharTop, groups, _charTop)) return false;
        if (!ResolvePool(blob.PreTop, groups, _preTop)) return false;

        var initials = new Dictionary<string, List<(string Word, int Freq)>>(
            blob.Initials.Count, StringComparer.Ordinal);
        foreach (var (prefix, refs) in blob.Initials)
        {
            var list = new List<(string, int)>(refs.Length / 2);
            for (int i = 0; i < refs.Length; i += 2)
            {
                if ((uint)refs[i] >= (uint)groups.Count) return false;
                var grp = groups[refs[i]];
                int w = refs[i + 1];
                if ((uint)w >= (uint)grp.Count) return false;
                list.Add((grp[w].Word, grp[w].Frequency));
            }
            initials[prefix] = list;
        }
        _initials = initials;          // atomic swap
        _initialsReady = true;
        return true;
    }

    private static bool ResolvePool(List<(string Prefix, int[] Pairs)> src, List<List<DictEntry>> groups,
                                    Dictionary<string, List<DictEntry>> dst)
    {
        foreach (var (prefix, refs) in src)
        {
            var list = new List<DictEntry>(refs.Length / 2);
            for (int i = 0; i < refs.Length; i += 2)
            {
                if ((uint)refs[i] >= (uint)groups.Count) return false;
                var grp = groups[refs[i]];
                int w = refs[i + 1];
                if ((uint)w >= (uint)grp.Count) return false;
                list.Add(grp[w]);
            }
            dst[prefix] = list;
        }
        return true;
    }

    private void BuildFirstLetterIndex()
    {
        _pyByFirst.Clear();
        _preTop.Clear();
        _charTop.Clear();
        // Snapshot the entries so the decomposability test can be fanned out over all cores:
        // it is a pure function over the key and costs ~0.9 s for 470k keys on one thread.
        // The index build itself stays single-threaded (it appends into shared lists).
        var pairs = new System.Collections.Generic.KeyValuePair<string, List<DictEntry>>[_dict.Count];
        int n = 0;
        foreach (var kv in _dict) pairs[n++] = kv;
        var valid = new bool[n];
        System.Threading.Tasks.Parallel.For(0, n, i =>
        {
            var k = pairs[i].Key;
            valid[i] = k.Length != 0 && CanDecompose(k);
        });
        for (int i = 0; i < n; i++)
        {
            if (!valid[i]) continue;
            var key = pairs[i].Key;
            if (!_pyByFirst.TryGetValue(key[0], out var list))
                _pyByFirst[key[0]] = list = new List<string>();
            list.Add(key);
            // Pre-index the tops for the first 1-2 letter prefixes: single-letter character pool,
            // single-letter words, two-letter words.
            var vals = pairs[i].Value;
            var p1 = key.Substring(0, 1);
            AddTopTo(_charTop, p1, vals, CharTop, singleOnly: true);
            AddTopTo(_preTop, p1, vals, TopOne);
            if (key.Length >= 2)
                AddTopTo(_preTop, key.Substring(0, 2), vals, TopTwo);
        }
        // Buckets are scanned by prefix lookup, and ties in the scan are broken by bucket order -- so
        // the bucket has to be in a fixed order (the .bin is already ordinal-sorted; the text path is not).
        foreach (var list in _pyByFirst.Values) list.Sort(StringComparer.Ordinal);
    }

    private static void AddTopTo(Dictionary<string, List<DictEntry>> idx, string prefix, List<DictEntry> vals,
                                 int top = 50, bool singleOnly = false)
    {
        if (!idx.TryGetValue(prefix, out var list))
            idx[prefix] = list = new List<DictEntry>();
        // Probabilistic prediction (aligned with MS Pinyin): candidates are ranked by
        // "word frequency + multi-char bonus", with no fixed char/word tiers.
        // The multi-char bonus compensates for the dictionary's inflated single-char frequencies,
        // letting common words (everyone/university) naturally make it into single/double-letter candidates
        // (instead of being crowded out).
        foreach (var e in vals)
        {
            if (singleOnly && e.Word.Length != 1) continue;
            long key = TopKey(e);
            // Total order: score desc, then the word itself. The tiebreak makes the pool identical
            // whatever order the dictionary happens to be walked in -- the compiler bakes these
            // pools in with the same rule, so baked and rebuilt pools agree element by element.
            if (list.Count >= top && !Precedes(key, e.Word, list[list.Count - 1])) continue;
            int lo = 0, hi = list.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (Precedes(TopKey(list[mid]), list[mid].Word, key, e.Word)) lo = mid + 1;
                else hi = mid;
            }
            list.Insert(lo, e);
            if (list.Count > top) list.RemoveAt(list.Count - 1);
        }
    }

    /// <summary>Pool ordering: higher score first; equal scores fall back to ordinal word order.</summary>
    internal static bool Precedes(long scoreA, string wordA, long scoreB, string wordB)
        => scoreA != scoreB ? scoreA > scoreB : string.CompareOrdinal(wordA, wordB) < 0;

    internal static bool Precedes(long scoreA, string wordA, DictEntry other)
        => Precedes(scoreA, wordA, TopKey(other), other.Word);

    // Candidate ranking: multi-char words weigh far above single chars, approaching MS Pinyin's
    // "words primary, single chars secondary" ratio.
    // For single-syllable pinyin (ni) all candidates are single chars, so this bonus does not affect
    // their internal frequency ordering; when the pinyin is for a multi-char word, words clearly win.
    internal static long TopKey(DictEntry e) => e.Frequency + (e.Word.Length > 1 ? 10000 : 0);

    // ---------- Word-level Viterbi sentence segmentation ----------

    private class WPath
    {
        public double Score;
        public List<string> Segs = new();
        public List<string> Words = new();
    }

    /// <summary>The words the n-gram model most strongly expects after <paramref name="prev"/>
    /// (used for MS-style sentence continuation candidates).</summary>
    private List<(string Word, int Count)> NextWords(string prev, int k)
    {
        var res = new List<(string, int)>();
        if (string.IsNullOrEmpty(prev) || k <= 0) return res;
        if (!_bigram.TryGetValue(prev, out var m) || m.Count == 0) return res;
        foreach (var kv in m.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal))
        {
            if (kv.Value < 1) continue;     // count only ranks: seeds start at 1, user repeats raise it
            res.Add((kv.Key, kv.Value));
            if (res.Count >= k) break;
        }
        return res;
    }

    /// <summary>
    /// Two-stage processing of a pinyin string: "single-syllable splitting + dictionary word grouping".
    /// First split the input into legal single syllables, then run word-level dynamic programming on the
    /// syllable string using the dictionary, and output sentence candidates.
    /// Incomplete pinyin at the tail that cannot form a word is dropped
    /// (e.g. the trailing g in "woaibeijingg").
    /// </summary>
    private List<string> SentenceCandidates(string py)
    {
        int n = py.Length;
        if (n == 0) return new List<string>();

        var dp = new List<WPath>[n + 1];
        for (int i = 0; i <= n; i++) dp[i] = new List<WPath>();
        dp[0].Add(new WPath { Score = 0, Segs = new List<string>(), Words = new List<string>() });

        for (int i = 1; i <= n; i++)
        {
            for (int j = i - 1; j >= 0; j--)
            {
                var seg = py.Substring(j, i - j);
                // The segment must split into legal single syllables and be a dictionary word
                // (including phrases)
                if (!CanDecompose(seg)) continue;
                var words = GetDictWords(seg);
                if (words.Count == 0) continue;
                if (dp[j].Count == 0) continue;

                double wordScore = ScoreWord(words);
                foreach (var p in dp[j])
                {
                    string prev = p.Words.Count > 0 ? p.Words[^1] : "";
                    InsertTopK(dp[i], new WPath
                    {
                        Score = p.Score + wordScore + TransScore(prev, words[0].Word),
                        Segs = new List<string>(p.Segs) { seg },
                        Words = new List<string>(p.Words) { words[0].Word }
                    });
                }
            }
        }

        // Back off from the longest reachable position (drop incomplete pinyin at the tail
        // that cannot form a word)
        int end = n;
        while (end >= 1 && dp[end].Count == 0) end--;
        if (end == 0) return new List<string>();

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // Ordering follows Microsoft Pinyin's observed behaviour (black-box probe, 2026-12):
        //   1) the best full decode
        //   2) the same decode + the words the language model expects next  ("今天天气" -> "今天天气好")
        //   3) prefix truncations at syllable boundaries                       ("今天天", "今天")
        //   4) alternative segmentations / word swaps (deeper pages)
        // Without this, positions 2-4 were low-quality alternative splits such as "今天天其".
        var best = dp[end][0];               // dp is score-ordered (InsertTopK)
        var bestText = string.Concat(best.Words);
        seen.Add(bestText);
        result.Add(bestText);

        foreach (var (w, _) in NextWords(best.Words[^1], 2))
        {
            var v = bestText + w;
            if (seen.Add(v)) result.Add(v);
            foreach (var (w2, _) in NextWords(w, 1))
            {
                var v2 = v + w2;
                if (seen.Add(v2)) result.Add(v2);
            }
        }

        var syls = FuzzyPinyin.SplitIntoSyllables(py);
        if (syls.Count >= 2 && syls.Count <= 4)   // only short phrases: on long sentences these push
                                                  // the correct alternative segmentations off page 1
        {
            int pos = py.Length;
            for (int drop = 1; drop <= 2 && drop < syls.Count; drop++)
            {
                pos -= syls[^drop].Length;
                if (pos > 0 && pos < end && dp[pos].Count > 0)
                {
                    var t = string.Concat(dp[pos][0].Words);
                    if (seen.Add(t)) result.Add(t);
                }
            }
        }

        foreach (var p in dp[end])
        {
            var sentence = string.Concat(p.Words);
            if (seen.Add(sentence)) result.Add(sentence);
        }

        // Variants: swap one word's candidate for the next-best / next-next-best word
        // (enriches sentence candidates)
        foreach (var p in dp[end])
        {
            for (int k = 0; k < p.Segs.Count; k++)
            {
                var fwords = GetDictWords(p.Segs[k]);
                if (fwords.Count >= 2)
                {
                    var ws = new List<string>(p.Words) { [k] = fwords[1].Word };
                    var v = string.Concat(ws);
                    if (seen.Add(v)) result.Add(v);
                }
                if (fwords.Count >= 3)
                {
                    var ws = new List<string>(p.Words) { [k] = fwords[2].Word };
                    var v = string.Concat(ws);
                    if (seen.Add(v)) result.Add(v);
                }
            }
        }
        // Variant 2: swap the candidates of the first two words at once
        // (enriches longer whole sentences)
        foreach (var p in dp[end])
        {
            if (p.Segs.Count >= 2)
            {
                var f0 = GetDictWords(p.Segs[0]);
                var f1 = GetDictWords(p.Segs[1]);
                if (f0.Count >= 2 && f1.Count >= 2)
                {
                    var ws = new List<string>(p.Words) { [0] = f0[1].Word, [1] = f1[1].Word };
                    var v = string.Concat(ws);
                    if (seen.Add(v)) result.Add(v);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Get dictionary entries for a pinyin segment: exact hits + (when fuzzy pinyin is on) entries
    /// from fuzzy-equivalent readings, deduplicated by word.
    /// </summary>
    /// <summary>Pinyin graph: replace polyphonic syllables in a pinyin string with their other readings
    /// to generate variant strings (only used when the dictionary has a corresponding word, to avoid noise).</summary>
    private IEnumerable<string> PolyphoneVariants(string seg)
    {
        if (string.IsNullOrEmpty(seg)) yield break;
        foreach (var kv in PolyphoneSyllables)
        {
            if (seg.Length < kv.Key.Length) continue;
            int idx = seg.IndexOf(kv.Key);
            if (idx < 0) continue;
            foreach (var alt in kv.Value)
                yield return seg.Substring(0, idx) + alt + seg.Substring(idx + kv.Key.Length);
        }
    }

    private List<DictEntry> GetDictWords(string seg)
    {
        // Exact-reading hits come first, always. Fuzzy readings and other polyphone readings are
        // merged in afterwards as *lower* tiers: typing nishi must give 你是 first and let 尼斯
        // (a nisi reading) sit below it -- MS Pinyin never lets a fuzzy variant outrank an exact hit.
        var exact = new List<DictEntry>();
        if (_dict.TryGetValue(seg, out var hit) && hit.Count > 0)
            exact.AddRange(hit);
        var others = new List<DictEntry>();

        if (FuzzyEnabled)
        {
            foreach (var v in FuzzyPinyin.FuzzyVariants(seg))
            {
                if (v == seg) continue;
                if (_dict.TryGetValue(v, out var fw) && fw.Count > 0)
                {
                    foreach (var e in fw)
                        if (!exact.Exists(w => w.Word == e.Word) && !others.Exists(w => w.Word == e.Word))
                            others.Add(e);
                }
            }
        }
        // Pinyin-graph correction: also look up words for the other-reading variants of polyphonic
        // characters (e.g. changjiang also finds the other-reading word zhangjiang)
        foreach (var v in PolyphoneVariants(seg))
        {
            if (v == seg) continue;
            if (_dict.TryGetValue(v, out var pv) && pv.Count > 0)
                foreach (var e in pv)
                    if (!exact.Exists(w => w.Word == e.Word) && !others.Exists(w => w.Word == e.Word))
                        others.Add(e);
        }
        // Dynamic word frequency: user-learned words also enter the candidates (high priority,
        // user habits float up; covers both exact and sentence hits)
        if (_learnedProvider != null)
        {
            foreach (var uw in _learnedProvider(seg))
                MergeLearned(exact, others, uw);
        }
        // Sort each tier by frequency descending: exact hits (including user-learned words) rank
        // ahead of everything merged in from fuzzy/polyphone variants.
        exact.Sort((a, b) => b.Frequency.CompareTo(a.Frequency));
        others.Sort((a, b) => b.Frequency.CompareTo(a.Frequency));
        if (others.Count > 0) exact.AddRange(others);
        return exact;
    }

    /// <summary>Whether the current pinyin has a high-frequency dictionary hit
    /// (decides whether phonetic correction should be added).</summary>
    private bool HasStrongDictHit(string fullPy)
    {
        var words = GetDictWords(fullPy);
        return words.Count > 0 && words[0].Frequency >= 500;
    }

    /// <summary>Unigram score: log(word frequency) - segmentation penalty + multi-char bonus.</summary>
    private double ScoreWord(List<DictEntry> words)
    {
        var top = words[0];
        // log(unigram probability) - per-word segmentation penalty + multi-char whole-word bonus.
        return Math.Log(top.Frequency + 1) - WordPenalty + (top.Word.Length - 1) * CharBonus;
    }

    /// <summary>Bigram transition score: the collocation strength from the previous word to the current one
    /// (user-learned + built-in SeedBigrams).
    /// Hitting a strong collocation (e.g. "Beijing -> Tiananmen") adds points, making sentence-level output
    /// more fluent (MS-style sentence-level smart conversion).</summary>
    private double TransScore(string prev, string word)
    {
        if (string.IsNullOrEmpty(prev)) return 0;
        if (_bigram.TryGetValue(prev, out var m) && m.TryGetValue(word, out var c) && c > 0)
            return Math.Log(1 + c) * 4;
        return 0;
    }

    /// <summary>Whether a pinyin string can be fully split into legal single syllables.
    /// Allocation-free: tests char spans (max syllable length 6) instead of building substrings --
    /// the prefix-index build calls this once per dictionary key.</summary>
    private bool CanDecompose(string s) => IsDecomposable(s);

    /// <summary>True when the whole string splits into legal syllables. Pure; the dictionary
    /// compiler uses the same test so its baked-in indexes match what the engine would build.</summary>
    internal static bool IsDecomposable(string s)
    {
        int n = s.Length;
        if (n == 0) return false;
        // Fast path first: a successful greedy longest-match from the right is proof that the key
        // splits into syllables (no false positives), and it needs ~n syllable lookups instead of
        // the DP's ~6n. Only when greedy gets stuck do we fall back to the exact DP below.
        int end = n;
        bool greedyOk = true;
        while (end > 0)
        {
            int matched = 0;
            for (int len = Math.Min(6, end); len >= 1; len--)
                if (SyllableTable.IsSyllable(s.AsSpan(end - len, len))) { matched = len; break; }
            if (matched == 0) { greedyOk = false; break; }
            end -= matched;
        }
        if (greedyOk) return true;

        // Exact bitmask DP: bit i set = prefix of length i splits into syllables. No allocation and
        // no dictionary cache.
        if (n <= 63)
        {
            ulong reach = 1UL;                       // length 0 is reachable
            for (int i = 1; i <= n; i++)
            {
                for (int j = i - 1; j >= 0 && i - j <= 6; j--)
                {
                    if (((reach >> j) & 1UL) == 0) continue;
                    if (SyllableTable.IsSyllable(s.AsSpan(j, i - j)))
                    {
                        reach |= 1UL << i;
                        break;
                    }
                }
            }
            return ((reach >> n) & 1UL) != 0;
        }
        var ok = new bool[n + 1];
        ok[0] = true;
        for (int i = 1; i <= n; i++)
            for (int j = i - 1; j >= 0 && i - j <= 6; j--)
                if (ok[j] && SyllableTable.IsSyllable(s.AsSpan(j, i - j)))
                {
                    ok[i] = true;
                    break;
                }
        return ok[n];
    }

    private void InsertTopK(List<WPath> list, WPath path)
    {
        int i = 0;
        while (i < list.Count && list[i].Score >= path.Score) i++;
        list.Insert(i, path);
        if (list.Count > TopK) list.RemoveAt(list.Count - 1);
    }

    public bool IsLocked(string pinyin) =>
        _locked.ContainsKey(pinyin.ToLowerInvariant());
}
