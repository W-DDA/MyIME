using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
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

    public RimeEngine(string? sharedDataDir = null, string? userDataDir = null, bool deployIfNeeded = true)
    {
        _sharedDir = sharedDataDir ?? Path.Combine(AppContext.BaseDirectory, "rime-data");
        _userDir = userDataDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyIME", "rime");

        Directory.CreateDirectory(_userDir);
        EnsureInitialized(deployIfNeeded);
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
            if (list.Count == 0) AddLatinFallback(list);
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
        }
        // 引擎一个候选都没给：这串既不是合法拼音，也不在英文词库里。
        // 直接把原文当唯一候选，别把用户敲下的字母吞掉。
        if (list.Count == 0) AddLatinFallback(list, pinyin);
        return list;
    }

    private static List<string> Collect(ulong session)
    {
        var list = new List<string>(32);
        var api = RimeApi.Instance;
        var it = default(RimeCandidateListIterator);
        if (api.CandidateListBegin(session, ref it) == 0) return list;
        try
        {
            do
            {
                string text = Str(it.candidate.text);
                if (text.Length > 0) list.Add(text);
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

    /// <summary>Rime learns by itself when a candidate is selected; kept as a hook for the shell.</summary>
    public void LearnOnCommit(string pinyin, string word) { }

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