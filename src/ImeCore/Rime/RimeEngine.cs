using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using ImeCore.Engine;

namespace ImeCore.Rime;

/// <summary>
/// The input engine: everything about turning keys into Chinese candidates is
/// delegated to librime (the Rime engine also used by 小狼毫/Weasel). MyIME only
/// draws the window and forwards keystrokes.
///
/// Kept member-for-member compatible with the old hand-written engine so the
/// WPF shell does not need to know which engine is behind it.
/// </summary>
public sealed class RimeEngine : IDisposable
{
    private static readonly object InitGate = new();
    private static bool _initialized;
    private static string _sharedDir = "";
    private static string _userDir = "";

    private readonly object _gate = new();
    private ulong _session;
    private ulong _probeSession;
    private string _lastCommittedText = "";
    private readonly HashSet<string> _locks = new(StringComparer.Ordinal);
    private bool _disposed;

    // 第 6 层 用户自适应：词频 + 遗忘曲线 + 拼错记忆，落在 %APPDATA%\MyIME\userdict.json。
    // 这是唯一持久化的用户数据，不碰注册表。
    private readonly UserDict _userDict;

    // 上一次查询的现场，用来在提交时判断"用户选的词是不是排在很后面"（即他其实打错了）。
    private string _lastQueryPinyin = "";
    private readonly List<string> _lastQueryCandidates = new();

    public RimeEngine(string? sharedDataDir = null, string? userDataDir = null, bool deployIfNeeded = true)
    {
        _sharedDir = sharedDataDir ?? Path.Combine(AppContext.BaseDirectory, "rime-data");
        _userDir = userDataDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyIME", "rime");

        Directory.CreateDirectory(_userDir);
        EnsureInitialized(deployIfNeeded);

        // 用户词典放在 %APPDATA%\MyIME 下（与 rime 子目录同级），不进注册表。
        string profileDir = Path.GetDirectoryName(_userDir.TrimEnd(Path.DirectorySeparatorChar)) ?? _userDir;
        _userDict = new UserDict(Path.Combine(profileDir, "userdict.json"));

        // 音节表从词库注音列抽取，后台建，不拖慢启动；没建好之前打字模型不介入。
        string dictPath = Path.Combine(_sharedDir, "cn_dicts", "base.dict.yaml");
        string syllableCache = Path.Combine(profileDir, "syllables.txt");
        _ = Task.Run(() => PinyinSyllables.Load(dictPath, syllableCache));

        _session = RimeApi.Instance.CreateSession();
        if (_session == 0) throw new InvalidOperationException("librime: create_session() failed");
    }

    public static string SharedDataDir => _sharedDir;
    public static string UserDataDir => _userDir;

    private static void EnsureInitialized(bool deployIfNeeded)
    {
        lock (InitGate)
        {
            if (_initialized) return;
            var api = RimeApi.Instance;

            var traits = default(RimeTraits);
            traits.data_size = RimeApi.DataSize<RimeTraits>();
            traits.shared_data_dir = ToNative(_sharedDir);
            traits.user_data_dir = ToNative(_userDir);
            traits.distribution_name = ToNative("MyIME");
            traits.distribution_code_name = ToNative("myime");
            traits.distribution_version = ToNative("1.0");
            traits.app_name = ToNative("rime.myime");
            traits.min_log_level = 2;              // warnings and errors only
            traits.log_dir = ToNative(_userDir);

            api.Setup(ref traits);
            api.DeployerInitialize(ref traits);

            bool built = Directory.Exists(Path.Combine(_userDir, "build"))
                         && Directory.GetFiles(Path.Combine(_userDir, "build"), "*.bin").Length > 0;
            if (deployIfNeeded && !built) api.Deploy();

            api.Initialize(ref traits);
            _initialized = true;
        }
    }

    private static IntPtr ToNative(string s) => Marshal.StringToHGlobalAnsi(s);

    private static string Str(IntPtr p) => p == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(p) ?? "";

    // ---------- composition ----------

    public string Buffer
    {
        get
        {
            lock (_gate)
            {
                if (_session == 0) return "";
                return Str(RimeApi.Instance.GetInput(_session));
            }
        }
    }

    public bool IsComposing
    {
        get
        {
            lock (_gate)
            {
                if (_session == 0) return false;
                var st = default(RimeStatus);
                st.data_size = RimeApi.DataSize<RimeStatus>();
                var api = RimeApi.Instance;
                if (api.GetStatus(_session, ref st) == 0) return false;
                bool composing = st.is_composing != 0;
                api.FreeStatus(ref st);
                return composing;
            }
        }
    }

    /// <summary>True when the composition is a plain Latin string, i.e. what Enter should commit verbatim.</summary>
    public bool IsEnglish
    {
        get
        {
            string buf = Buffer;
            if (buf.Length == 0) return false;
            foreach (char c in buf)
                if (c < 'a' || c > 'z') return false;
            return true;
        }
    }

    public void Append(char c)
    {
        lock (_gate)
        {
            if (_session == 0) return;
            if (c >= 'a' && c <= 'z') RimeApi.Instance.ProcessKey(_session, c, 0);
            else if (c >= 'A' && c <= 'Z') RimeApi.Instance.ProcessKey(_session, char.ToLowerInvariant(c), 0);
            else if (c == '\'') RimeApi.Instance.ProcessKey(_session, c, 0);
        }
    }

    public void Backspace()
    {
        lock (_gate)
        {
            if (_session == 0) return;
            RimeApi.Instance.ProcessKey(_session, 0xFF08, 0);   // XK_BackSpace
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            if (_session == 0) return;
            RimeApi.Instance.ClearComposition(_session);
        }
    }

    /// <summary>Order the whole candidate list: page 0 first, then following pages.</summary>
    public List<string> GetCandidates()
    {
        lock (_gate)
        {
            if (_session == 0) return new List<string>();
            var list = Collect(_session);
            var input = Str(RimeApi.Instance.GetInput(_session));
            if (list.Count == 0) AddLatinFallback(list, input);
            PostProcess(list, input);
            return list;
        }
    }

    /// <summary>
    /// Nothing in the table matches, so the user is almost certainly typing English.
    /// Offer the raw Latin string as a single candidate, the way Microsoft Pinyin mixes
    /// a verbatim English entry into the candidate list instead of swallowing the keys.
    /// </summary>
    private void AddLatinFallback(List<string> list) => AddLatinFallback(list, Buffer);

    private static void AddLatinFallback(List<string> list, string input)
    {
        if (input.Length < 2) return;
        foreach (char c in input)
            if (c < 'a' || c > 'z') return;
        list.Add(input);
    }

    /// <summary>Candidates for an arbitrary pinyin string, without touching the live composition (used by the TSF pipe).</summary>
    public List<string> GetCandidatesFor(string pinyin)
    {
        var list = new List<string>();
        if (string.IsNullOrEmpty(pinyin)) return list;
        lock (_gate)
        {
            var api = RimeApi.Instance;
            if (_probeSession == 0) _probeSession = api.CreateSession();
            if (_probeSession == 0) return list;
            api.ClearComposition(_probeSession);
            if (api.SetInput(_probeSession, pinyin) == 0) return list;
            list = Collect(_probeSession);
            // 引擎一个候选都没给：这串既不是合法拼音，也不在英文词库里。
            // 直接把原文当唯一候选，别把用户敲下的字母吞掉。
            if (list.Count == 0) AddLatinFallback(list, pinyin);
            PostProcess(list, pinyin);
        }
        return list;
    }

    /// <summary>
    /// 候选产出后的两层后处理，对应文献体系里 MyIME 能做到的两层：
    ///   第 6 层 用户自适应  — 把学过的词按遗忘曲线提到前面
    ///   第 2 层 打字模型    — 候选几乎没有时，用编辑代价生成"你可能想打的串"，交给 Rime 判定
    /// 必须在 _gate 内调用（会复用 probe session）。
    /// </summary>
    private void PostProcess(List<string> list, string pinyin)
    {
        if (string.IsNullOrEmpty(pinyin)) return;

        RememberQuery(pinyin, list);
        ApplyUserPreference(list, pinyin);

        // 打字模型只在"确实打错了"时介入，判据是音节覆盖率，不是候选数量：
        //   1) 输入本身能被合法音节完整覆盖 -> 用户没打错，一个都不许动
        //   2) 候选里有拉丁词 -> 这是英文输入，不该套中文纠错
        //   3) 其余情况（有切不开的片段）才认为是错拼，交给打字模型
        if (!PinyinSyllables.Ready) return;
        if (PinyinSyllables.IsFullPinyin(pinyin)) return;
        if (HasLatinCandidate(list)) return;
        ApplyTypingCorrection(list, pinyin);
    }

    /// <summary>
    /// 判断这次输入是不是英文。只看前两个候选：melt_eng 会给几乎任何串补出英文词，
    /// 列表深处出现拉丁词不代表用户想打英文；只有排在最前面的就是英文，才算英文输入。
    /// </summary>
    private static bool HasLatinCandidate(List<string> list)
    {
        int check = Math.Min(2, list.Count);
        for (int i = 0; i < check; i++)
        {
            var s = list[i];
            if (s.Length == 0) continue;
            char c = s[0];
            if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) return true;
        }
        return false;
    }

    private void RememberQuery(string pinyin, List<string> list)
    {
        _lastQueryPinyin = pinyin.ToLowerInvariant();
        _lastQueryCandidates.Clear();
        _lastQueryCandidates.AddRange(list);
    }

    /// <summary>
    /// 第 6 层：把用户在这个拼音下学过的词（拼错记忆优先于普通词频）移到候选前面。
    /// 学的词如果 Rime 自己根本没给出，也插进去 —— 这正是"用户自造词"的来源。
    /// </summary>
    private void ApplyUserPreference(List<string> list, string pinyin)
    {
        string key = pinyin.ToLowerInvariant();
        var misspelled = _userDict.GetMisspelled(key);
        var learned = _userDict.GetLearned(key);
        if (misspelled.Count == 0 && learned.Count == 0) return;

        var order = new List<string>(misspelled.Count + learned.Count);
        order.AddRange(misspelled);
        foreach (var w in learned)
            if (!order.Contains(w)) order.Add(w);

        int at = 0;
        foreach (var w in order)
        {
            int idx = list.IndexOf(w);
            if (idx < 0)
            {
                list.Insert(at, w);
            }
            else if (idx != at)
            {
                list.RemoveAt(idx);
                list.Insert(at, w);
            }
            at++;
            if (at > list.Count) break;
        }
    }

    /// <summary>
    /// 第 2 层：打字模型。用单次编辑的代价生成候选串，逐个交给 Rime 判定，
    /// 第一个能出候选的就说明"用户想打的其实是它"，把结果追加到列表尾部。
    /// 追加而不是插到首位，是为了不抢走 Rime 语言模型本来排好的顺序。
    /// </summary>
    private void ApplyTypingCorrection(List<string> list, string pinyin)
    {
        var api = RimeApi.Instance;
        if (_probeSession == 0) _probeSession = api.CreateSession();
        if (_probeSession == 0) return;

        // Propose 已按代价升序（换位 < 邻键 < 漏打）。取前三个"能拼满"的假设，
        // 每个只带两条候选：错拼往往不止一种解释，把最可能的几种都摆出来让用户挑，
        // 比赌单一假设更接近微软那种"你是不是想打……"的体验。
        int at = 0;
        int applied = 0;
        foreach (var c in TypingModel.Propose(pinyin, 60))
        {
            if (applied >= 2) break;
            if (!PinyinSyllables.IsFullPinyin(c.Input)) continue;

            api.ClearComposition(_probeSession);
            if (api.SetInput(_probeSession, c.Input) == 0) continue;
            // 只要头两条：纠错只需要知道"这个假设能打出什么"，翻全部候选纯属浪费
            var got = Collect(_probeSession, 2);
            if (got.Count == 0) continue;

            int taken = 0;
            foreach (var w in got)
            {
                // 已经在列表里也要提到前面：存在只说明 Rime 对错串也凑出了它，
                // 不代表它排到了用户看得见的位置。
                int idx = list.IndexOf(w);
                if (idx < 0)
                {
                    list.Insert(at, w);
                }
                else if (idx != at)
                {
                    list.RemoveAt(idx);
                    if (idx < at) at--;      // 前移会把后续下标整体左移一位
                    list.Insert(at, w);
                }
                at++;
                if (++taken >= 1) break;
            }
            applied++;
        }
    }

    private static List<string> Collect(ulong session, int limit = int.MaxValue)
    {
        var list = new List<string>(Math.Min(limit, 32));
        var api = RimeApi.Instance;
        var it = default(RimeCandidateListIterator);
        if (api.CandidateListBegin(session, ref it) == 0) return list;
        try
        {
            do
            {
                string text = Str(it.candidate.text);
                if (text.Length > 0) list.Add(text);
                if (list.Count >= limit) break;
            } while (api.CandidateListNext(ref it) != 0);
        }
        finally
        {
            api.CandidateListEnd(ref it);
        }
        return list;
    }

    /// <summary>The last text this engine committed; used as context for the sentence predictor.</summary>
    public string LastCommittedText => _lastCommittedText;

    public void ReportCommit(string word)
    {
        if (!string.IsNullOrEmpty(word)) _lastCommittedText = word;
    }

    /// <summary>
    /// 第 6 层的输入端：外壳每提交一个候选就调一次。
    /// 记词频；若这次选中的词在上次候选里排第 4 位以后（或压根不在列表里），
    /// 说明用户其实是打错了才翻到的，额外记一条拼错关联，下次直接提前。
    /// </summary>
    public void LearnOnCommit(string pinyin, string word)
    {
        if (string.IsNullOrEmpty(pinyin) || string.IsNullOrEmpty(word)) return;
        lock (_gate)
        {
            _userDict.Learn(pinyin, word);

            string key = pinyin.ToLowerInvariant();
            if (_lastQueryPinyin == key)
            {
                int idx = _lastQueryCandidates.IndexOf(word);
                if (idx < 0 || idx >= 3) _userDict.LearnMisspelling(key, word);
            }
        }
    }

    /// <summary>Reload custom phrases (Rime reads them from its own config; nothing to do here).</summary>
    public void LoadPhrases() { }

    /// <summary>Tell Rime which candidate the user picked, so its user dictionary learns it.</summary>
    public void Select(int globalIndex)
    {
        lock (_gate)
        {
            if (_session == 0 || globalIndex < 0) return;
            RimeApi.Instance.SelectCandidate(_session, (UIntPtr)(uint)globalIndex);
        }
    }

    /// <summary>Delete the candidate at the given global index (Rime drops it into the user dictionary blocklist).</summary>
    public void Forget(int globalIndex)
    {
        lock (_gate)
        {
            if (_session == 0 || globalIndex < 0) return;
            RimeApi.Instance.DeleteCandidate(_session, (UIntPtr)(uint)globalIndex);
        }
    }

    // ---------- switches the WPF shell sets; meaning now belongs to the Rime schema ----------

    public bool FuzzyEnabled { get; set; }
    public bool JianpinEnabled { get; set; } = true;
    public bool MixedZhEnEnabled { get; set; } = true;
    public bool ShuangpinEnabled { get; set; }
    public bool LocalOnly { get; set; }

    public bool TraditionalOutput
    {
        get => _traditional;
        set
        {
            _traditional = value;
            lock (_gate)
            {
                if (_session == 0) return;
                RimeApi.Instance.SetOption(_session, "simplification", value ? 0 : 1);
            }
        }
    }
    private bool _traditional;

    public ShuangpinScheme Scheme { get; set; } = ShuangpinScheme.Xiaohe;

    public bool UsesSemicolonKey => false;

    // ---------- data loading hooks kept for the shell ----------

    public void LoadDict(string txtPath) { }
    public void LoadEmoji(string txtPath) { }
    public void LoadKaomoji(string txtPath) { }
    public void LoadS2T(string txtPath) { }
    public bool WaitForOutputTable(int timeoutMs = 5000) => true;
    public bool WaitForIndexes(int timeoutMs = 30000) => true;
    public void SetLearnedProvider(Func<string, List<string>> provider) { }
    public void SetLearnedPrefixProvider(Func<string, List<string>> provider) { }
    public void SetMisspellStore(Func<string, List<string>> provider, Action<string, string> store) { }

    public void LoadLocks(IReadOnlyDictionary<string, string> locks)
    {
        _locks.Clear();
        foreach (var kv in locks) _locks.Add(kv.Key);
    }

    public void Lock(string pinyin, string word) => _locks.Add(pinyin ?? "");
    public bool IsLocked(string pinyin) => pinyin != null && _locks.Contains(pinyin);

    // ---------- lifecycle ----------

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_gate)
        {
            if (_session != 0)
            {
                RimeApi.Instance.DestroySession(_session);
                _session = 0;
            }
            if (_probeSession != 0)
            {
                RimeApi.Instance.DestroySession(_probeSession);
                _probeSession = 0;
            }
        }
    }
}