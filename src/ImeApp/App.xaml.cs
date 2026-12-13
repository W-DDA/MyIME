using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using ImeCore.Engine;
using ImeCore.Interop;
using ImeCore.Rime;
using ImeCore.UI;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;
using Cursor = System.Windows.Forms.Cursor;
using NotifyIcon = System.Windows.Forms.NotifyIcon;
using ContextMenuStrip = System.Windows.Forms.ContextMenuStrip;

namespace ImeApp;

public partial class App : Application
{
    private NotifyIcon? _tray;
    private RimeEngine? _engine;
    private UserDict? _userDict;
    private CandidateWindow? _candidateWindow;
    private System.Collections.Generic.List<string> _currentCandidates = new();
    private ImePipeServer? _pipeServer;   // Phase 6: pipe server end for the TSF service to connect to the engine

    private readonly KeyEventQueue _keyQueue = new();
    private DispatcherTimer? _pump;
    private volatile bool _composingFlag;
    private bool _settingsOpen;

    private bool _useTsf;   // UseTsf switch: true=TSF mode (no hook installed), false=hook mode (default)

    private const int PageSize = 7;
    private int _pageIndex = 0;

    // --- DeepSeek cloud whole-sentence suggestion (local N-gram fallback, cloud boosts quality, silently degrades on network failure) ---
    private readonly Dictionary<string, string[]> _aiCache = new();
    private readonly System.Collections.Generic.HashSet<string> _aiInFlight = new();
    private readonly object _aiLock = new();
    private string _aiActivePy = "";
    private DateTime _lastAiReq = DateTime.MinValue;
    // Only long compositions are worth a cloud round-trip: short strings already have
// plenty of local candidates, and every request costs tokens.
    private const int AiMinPinyinLen = 6;
    private const int AiCacheLimit = 200;
    // Local-only mode (privacy): when on, all network access (including AI cloud suggestion) is disabled; logs are throttled to avoid spam
    private bool _localOnly;
    private DateTime _localOnlyLastLog = DateTime.MinValue;
    private static readonly TimeSpan AiDebounce = TimeSpan.FromMilliseconds(700);

    private volatile bool _isChineseMode = true;

    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MyIME", "debug.log");

    private static void Log(string msg)
    {
        try { File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {msg}\n"); }
        catch { }
    }

    private delegate uint UnhandledExceptionFilter(IntPtr exceptionInfo);
    [DllImport("kernel32.dll")]
    private static extern IntPtr SetUnhandledExceptionFilter(UnhandledExceptionFilter filter);
    private static UnhandledExceptionFilter _nativeFilter = null!;
    private static string _crashDir = "";
    private static uint OnNativeException(IntPtr exceptionInfo)
    {
        try
        {
            IntPtr rec = Marshal.ReadIntPtr(exceptionInfo);      // PEXCEPTION_RECORD
            uint code = (uint)Marshal.ReadInt32(rec);            // ExceptionRecord->ExceptionCode
            IntPtr addr = Marshal.ReadIntPtr(rec + 0x10);        // ExceptionAddress (offset 16)
            File.AppendAllText(Path.Combine(_crashDir, "crash.log"),
                $"{DateTime.Now:HH:mm:ss} [NativeSEH] code=0x{code:X8} addr=0x{(ulong)addr:X}\n");
        }
        catch { }
        return 1; // EXCEPTION_EXECUTE_HANDLER: swallow the exception so the engine doesn't exit on a candidate-window render crash
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MyIME");
        Directory.CreateDirectory(dataDir);
        try { File.Delete(LogPath); } catch { }
        Log("=== startup ===");

        // Global exception capture: unhandled exceptions are written to crash.log to help locate the root cause
        DispatcherUnhandledException += (_, ex) =>
        {
            try { File.AppendAllText(Path.Combine(dataDir, "crash.log"), $"{DateTime.Now:HH:mm:ss} [Dispatcher] {ex.Exception}\n"); } catch { }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            try { File.AppendAllText(Path.Combine(dataDir, "crash.log"), $"{DateTime.Now:HH:mm:ss} [AppDomain] {ex.ExceptionObject}\n"); } catch { }
        };
        // Native (SEH) crash capture: for unmanaged exceptions such as from the candidate-window render layer, log the exception code/address and swallow them to prevent the engine from exiting
        _crashDir = dataDir;
        _nativeFilter = OnNativeException;
        SetUnhandledExceptionFilter(_nativeFilter);

        _userDict = new UserDict(Path.Combine(dataDir, "userdict.json"));
        _engine = new RimeEngine();

        // DeepSeek cloud whole-sentence suggestion: read the key saved in the registry (silently degrades on network failure)
        AiCloud.SetKey(ReadStringValue("DeepSeekKey"));
        Log(AiCloud.Enabled ? "AI 云端联想：已启用（DeepSeek）" : "AI 云端联想：未配置 key，仅本地 N-gram");

        var dictPath = Path.Combine(AppContext.BaseDirectory, "dict.txt");
        _engine.LoadDict(dictPath);
        _engine.LoadEmoji(Path.Combine(AppContext.BaseDirectory, "emoji.txt"));
        _engine.LoadKaomoji(Path.Combine(AppContext.BaseDirectory, "kaomoji.txt"));
        _engine.LoadLocks(_userDict.Locked);
        // 繁简输出（繁体中文）开关：settings.ini 持久化，不写注册表
        _engine.TraditionalOutput = ReadFileSwitch("Traditional");
        if (_engine.TraditionalOutput)
        {
            // 繁体用户：等后台的简繁表就绪，避免前几秒输出成简体
            _engine.WaitForOutputTable();
            Log("繁体输出：开");
        }
        _engine.SetLearnedProvider(py => _userDict!.GetLearned(py));
        _engine.SetLearnedPrefixProvider(py => _userDict!.GetLearnedPrefix(py));
        // Proprietary smart-misspelling memory: when a misspelling matches a standard word, remember the misspelling too
        _engine.SetMisspellStore(py => _userDict!.GetMisspelled(py),
                                 (py, w) => _userDict!.LearnMisspelling(py, w));

        // Fuzzy-pinyin switch (HKCU\Software\MyIME\Fuzzy, default 0=off)
        _engine.FuzzyEnabled = ReadIntSwitch("Fuzzy") == 1;
        Log(_engine.FuzzyEnabled ? "模糊音：开" : "模糊音：关（默认）");

        // Xiaohe shuangpin switch (HKCU\Software\MyIME\Shuangpin, default 0=off)
        _engine.ShuangpinEnabled = ReadIntSwitch("Shuangpin") == 1;
        // Jianpin (initial-letter abbreviation) switch (HKCU\Software\MyIME\Jianpin, default on)
        _engine.JianpinEnabled = ReadIntSwitchDefaultOn("Jianpin") != 0;   // on by default: missing value must not read as off
        // Shuangpin scheme (HKCU\Software\MyIME\ShuangpinScheme, 1=Xiaohe 2=Microsoft 3=Sogou 4=Ziranma, default 1)
        int schemeVal = ReadIntValue("ShuangpinScheme");
        _engine.Scheme = schemeVal switch
        {
            2 => ImeCore.Engine.ShuangpinScheme.Microsoft,
            3 => ImeCore.Engine.ShuangpinScheme.Sogou,
            4 => ImeCore.Engine.ShuangpinScheme.Ziranma,
            _ => ImeCore.Engine.ShuangpinScheme.Xiaohe,
        };
        string schemeName = schemeVal switch
        {
            2 => "微软", 3 => "搜狗", 4 => "自然码", _ => "小鹤",
        };
        Log(_engine.ShuangpinEnabled ? $"双拼：{schemeName}（开）" : "双拼：关（默认）");

        // --- Phase 6 gradual rollout replacing the hook: keep the engine pipe server resident ---
        // so the TSF service (ImeTs) can connect to the real engine for candidates at any time.
        _pipeServer = new ImePipeServer(py =>
        {
            var cands = _engine!.GetCandidatesFor(py);
            AppendAiCache(py, cands);
            return cands;
        });
        // The TSF service pushes candidate-window show/hide state back over the pipe; this WPF window renders it.
        // The callback runs on the pipe server thread, so we must marshal back to the UI thread to touch WPF windows.
        _pipeServer.OnShowCandidates = req =>
        {
            Dispatcher.Invoke(() =>
            {
                Log($"pipe @SHOW x={req.X} y={req.Y} cands={req.Candidates.Count} py={req.Pinyin}");
                var page = req.PageSize > 0 ? Math.Min(req.PageSize, PageSize) : PageSize;
                var shown = req.Candidates.Count > 0 ? req.Candidates
                    : new System.Collections.Generic.List<string>();
                _candidateWindow!.SetCandidates(shown, req.Locked, req.Total,
                    req.PageIndex, page, req.Pinyin);
                _candidateWindow.ShowAt(req.X, req.Y + 4);
                _aiActivePy = req.Pinyin ?? "";
                TryAiSuggest(req.Pinyin ?? "", shown);
            });
        };
        _pipeServer.OnHideCandidates = () =>
        {
            Dispatcher.Invoke(() =>
            {
                Log("pipe @HIDE");
                _candidateWindow!.HideWindow();
            });
        };
        // In TSF pipe mode, when the C++ service commits a candidate it reports @LEARN -> write to the user dictionary (word frequency +1).
        _pipeServer.OnLearn = (pinyin, word) =>
        {
            try
            {
                _engine?.LearnOnCommit(pinyin, word);
                _userDict?.Learn(pinyin, word);
                _engine?.ReportCommit(word);   // feed context for long-sentence prediction
            }
            catch { /* a learning failure must not break the main flow */ }
        };
        _pipeServer.Start();
        Log("pipe server started (\\.\\.\\pipe\\MyIME_Engine)");

        _useTsf = ReadUseTsfSwitch() == 1;
        Log(_useTsf ? "UseTsf=1：TSF 模式" : "UseTsf=0：钩子模式（默认）");

        _candidateWindow = new CandidateWindow();
        _candidateWindow.SetHorizontal(ReadIntValue("CandidateLayout") == 1);   // horizontal candidate layout (vertical by default)
        _candidateWindow.CandidateSelected += index =>
        {
            int globalIndex = _pageIndex * PageSize + index;
            CommitCandidate(globalIndex);
        };
        _candidateWindow.PageNextRequested += () => PageStep(1);
        _candidateWindow.PagePrevRequested += () => PageStep(-1);
        _candidateWindow.SymbolSelected += sym => CommitSymbol(sym);

        // The tray icon uses the engine's own embedded brand logo (myime.ico), not the system default icon
        System.Drawing.Icon trayIcon;
        try { trayIcon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? "") ?? System.Drawing.SystemIcons.Application; }
        catch { trayIcon = System.Drawing.SystemIcons.Application; }
        _tray = new NotifyIcon
        {
            Icon = trayIcon,
            Visible = true,
            Text = "MyIME 输入法 [中]"
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add("设置…", null, (_, _) =>
        {
            if (_settingsOpen) return;
            _settingsOpen = true;
            Dispatcher.Invoke(() =>
            {
                var w = new SettingsWindow(ApplySettings, p => _userDict.Export(p), p => _userDict.Import(p),
                    () => _engine?.LoadPhrases());
                w.Closed += (_, _) => _settingsOpen = false;
                w.Show();
            });
        });
        menu.Items.Add("退出", null, (_, _) => Shutdown());
        _tray.ContextMenuStrip = menu;

        _pump = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(5)
        };
        _pump.Tick += (_, _) => PumpQueue();
        _pump.Start();

        // In TSF mode (UseTsf=1) no hook is installed; input is taken over by the TSF service
        if (_useTsf)
        {
            Log("UseTsf=1：跳过钩子安装，由 TSF 服务接管输入");
            return;
        }

        if (!NativeHook.Install(OnKeyRaw))
        {
            MessageBox.Show("键盘钩子安装失败");
            Shutdown();
            return;
        }

        Log("hook installed");
    }

    private bool OnKeyRaw(int vk, int scan, int flags, bool isDown)
    {
        if (!isDown) return false;

        bool ctrl = (GetKeyState(0x11) & 0x8000) != 0;

        // Ctrl+S: toggle Chinese/English (only intercepted while composing)
        if (ctrl && vk == 0x53 && _composingFlag)
        {
            _keyQueue.Enqueue(KeyEvent.ToggleMode());
            return true;
        }

        // --- English mode ---
        if (!_isChineseMode)
        {
            if (vk >= 0x41 && vk <= 0x5A)
            {
                bool shiftNow = (GetKeyState(0x10) & 0x8000) != 0;
                bool caps = (GetKeyState(0x14) & 0x0001) != 0;
                bool upper = shiftNow ^ caps;
                char c = (char)((upper ? 'A' : 'a') + (vk - 0x41));
                System.Threading.Tasks.Task.Run(() => SendInputHelper.SendText(c.ToString()));
                return true;
            }
            return false;
        }

        // --- Chinese mode ---
        bool isLetter = vk >= 0x41 && vk <= 0x5A;
        bool isDigit = vk >= 0x31 && vk <= 0x39;
        bool isSpace = vk == 0x20;
        bool isBack = vk == 0x08;
        bool isEnter = vk == 0x0D;
        bool isEsc = vk == 0x1B;
        bool isPageNext = vk == 0xBB || vk == 0x6B || vk == 0x22;
        bool isPagePrev = vk == 0xBD || vk == 0x6D || vk == 0x21;

        bool composing = _composingFlag;

        // Punctuation: only in Chinese mode, and not as a chord (Ctrl/Alt held)
        bool shiftNow2 = (GetKeyState(0x10) & 0x8000) != 0;
        bool alt = (GetKeyState(0x12) & 0x8000) != 0;

        // Microsoft/Sogou shuangpin: ';' without Shift is the ing key, handled as a shuangpin letter before punctuation
        if (_engine != null && _engine.UsesSemicolonKey && vk == 0xBB && !shiftNow2)
        {
            _keyQueue.Enqueue(KeyEvent.Letter(';'));
            return true;
        }

        if (!ctrl && !alt && PunctuationTable.TryGet(vk, shiftNow2, out var punct))
        {
            _keyQueue.Enqueue(KeyEvent.Punctuation(punct));
            return true;
        }

        if (!composing)
        {
            if (isLetter)
            {
                _keyQueue.Enqueue(KeyEvent.Letter((char)('a' + (vk - 0x41))));
                return true;
            }
            return false;
        }

        if (isLetter)
        {
            _keyQueue.Enqueue(KeyEvent.Letter((char)('a' + (vk - 0x41))));
            return true;
        }
        if (isDigit)
        {
            char d = (char)('0' + (vk - 0x30));
            if (ctrl) _keyQueue.Enqueue(KeyEvent.LockDigit(d));
            else _keyQueue.Enqueue(KeyEvent.Digit(d));
            return true;
        }
        if (isSpace) { _keyQueue.Enqueue(KeyEvent.Space()); return true; }
        if (isBack) { _keyQueue.Enqueue(KeyEvent.Backspace()); return true; }
        if (isEnter) { _keyQueue.Enqueue(KeyEvent.Enter()); return true; }
        if (isEsc) { _keyQueue.Enqueue(KeyEvent.Escape()); return true; }
        if (isPageNext) { _keyQueue.Enqueue(KeyEvent.PageNext()); return true; }
        if (isPagePrev) { _keyQueue.Enqueue(KeyEvent.PagePrev()); return true; }

        return false;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetKeyState(int vKey);

    // Read an integer switch from settings.ini (e.g. UseTsf, Fuzzy); defaults to 0
    private static int ReadIntSwitch(string name)
    {
        return ReadIntValue(name) == 1 ? 1 : 0;
    }

    /// <summary>Switch that defaults to ON when the value was never written
    /// (Jianpin / MixedZhEn: the engine and the settings panel both say "on by default",
    /// but a missing value used to read as off).</summary>
    private static int ReadIntSwitchDefaultOn(string name) => ReadFileInt(name, 1);

    /// <summary>Apply settings immediately after the panel saves (fuzzy pinyin / shuangpin / scheme take effect at once; TSF requires an app restart).</summary>
    private void ApplySettings()
    {
        if (_engine == null) return;
        _engine.FuzzyEnabled = ReadIntSwitch("Fuzzy") == 1;
        _engine.JianpinEnabled = ReadIntSwitchDefaultOn("Jianpin") != 0;
        _engine.MixedZhEnEnabled = ReadIntSwitchDefaultOn("MixedZhEn") != 0;   // smart Chinese-English mixed input is on by default
        _localOnly = ReadIntSwitch("LocalOnly") == 1;   // local-only mode (privacy): disable all network access
        _engine.LocalOnly = _localOnly;
        _engine.ShuangpinEnabled = ReadIntSwitch("Shuangpin") == 1;
        _engine.TraditionalOutput = ReadFileSwitch("Traditional");   // 繁简输出（繁体中文），file-backed
        _candidateWindow?.SetHorizontal(ReadIntValue("CandidateLayout") == 1);   // apply horizontal candidate layout immediately
        int sv = ReadIntValue("ShuangpinScheme");
        _engine.Scheme = sv switch
        {
            2 => ImeCore.Engine.ShuangpinScheme.Microsoft,
            3 => ImeCore.Engine.ShuangpinScheme.Sogou,
            4 => ImeCore.Engine.ShuangpinScheme.Ziranma,
            _ => ImeCore.Engine.ShuangpinScheme.Xiaohe,
        };
        _isChineseMode = true;
        _engine.Clear();
        Log($"设置已应用：模糊音={_engine.FuzzyEnabled} 双拼={_engine.ShuangpinEnabled} 方案={_engine.Scheme}");
    }

    /// <summary>Settings live in settings.ini only. MyIME keeps the registry completely untouched:
    /// no HKCU\Software\MyIME key, no Run entry written behind the user's back.</summary>
    private static int ReadIntValue(string name) => ReadFileInt(name, 0);

    private static string? ReadStringValue(string name) => ReadFileString(name);

    internal static int ReadFileInt(string name, int fallback)
    {
        try
        {
            if (!File.Exists(SettingsFile)) return fallback;
            foreach (var line in File.ReadAllLines(SettingsFile))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (line.Substring(0, eq).Trim() == name)
                    return int.TryParse(line.Substring(eq + 1).Trim(), out var v) ? v : fallback;
            }
        }
        catch { }
        return fallback;
    }

    internal static string? ReadFileString(string name)
    {
        try
        {
            if (!File.Exists(SettingsFile)) return null;
            foreach (var line in File.ReadAllLines(SettingsFile))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (line.Substring(0, eq).Trim() == name)
                {
                    var v = line.Substring(eq + 1).Trim();
                    return v.Length > 0 ? v : null;
                }
            }
        }
        catch { }
        return null;
    }

    internal static void WriteFileInt(string name, int value)
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsFile);
            if (dir != null) Directory.CreateDirectory(dir);
            var lines = new System.Collections.Generic.List<string>();
            bool replaced = false;
            if (File.Exists(SettingsFile))
            {
                foreach (var line in File.ReadAllLines(SettingsFile))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0 && line.Substring(0, eq).Trim() == name)
                    {
                        lines.Add(name + "=" + value);
                        replaced = true;
                    }
                    else lines.Add(line);
                }
            }
            if (!replaced) lines.Add(name + "=" + value);
            File.WriteAllLines(SettingsFile, lines, System.Text.Encoding.UTF8);
        }
        catch { }
    }

    // Read the UseTsf switch: 1 means use the TSF service, default 0
    private static int ReadUseTsfSwitch() => ReadIntSwitch("UseTsf");

    // ---------- Non-registry settings (settings.ini under %APPDATA%\MyIME) ----------
    // New switches are persisted to a plain file instead of the registry: the user keeps the
    // registry clean (no MyIME keys at all), and the file travels with the data folder.
    internal static readonly string SettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyIME", "settings.ini");

    internal static bool ReadFileSwitch(string name)
    {
        try
        {
            if (!File.Exists(SettingsFile)) return false;
            foreach (var line in File.ReadAllLines(SettingsFile))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (line.Substring(0, eq).Trim() == name)
                    return line.Substring(eq + 1).Trim() == "1";
            }
        }
        catch { }
        return false;
    }

    internal static void WriteFileSwitch(string name, bool on)
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsFile);
            if (dir != null) Directory.CreateDirectory(dir);
            var lines = new System.Collections.Generic.List<string>();
            bool replaced = false;
            if (File.Exists(SettingsFile))
            {
                foreach (var line in File.ReadAllLines(SettingsFile))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0 && line.Substring(0, eq).Trim() == name)
                    {
                        lines.Add(name + "=" + (on ? "1" : "0"));
                        replaced = true;
                    }
                    else lines.Add(line);
                }
            }
            if (!replaced) lines.Add(name + "=" + (on ? "1" : "0"));
            File.WriteAllLines(SettingsFile, lines, System.Text.Encoding.UTF8);
        }
        catch { }
    }

    // ---------- DeepSeek cloud whole-sentence suggestion ----------
    /// <summary>When the pipe returns candidates, append the cached AI whole-sentence candidates at the end (local fallback, AI boost).</summary>
    /// <summary>Reference 2: external-query trigger branch (reserved skeleton).
    /// Trigger: a trailing "=" in the pinyin string (or a custom symbol). When the DLL sees the trigger, it hands the text before "=" to
    /// AskExternal, which takes a separate "external query" branch (not part of DAG segmentation), and the result is echoed back through the candidate window.
    /// Mutually exclusive with local-only mode: under local-only mode external queries are always disabled and the = key is committed as-is.
    /// Any future external API (translation / weather / a lightweight self-hosted query) goes through here; for now, with no real model wired in, it returns an empty string.</summary>
    private string AskExternal(string text)
    {
        if (_localOnly) return "";   // mutually exclusive with local-only mode: external queries disabled, = committed as-is
        // TODO(reserved): wire in translation / weather / self-hosted query APIs, returned to the DLL over IPC for echo
        return "";
    }

    private void AppendAiCache(string py, List<string> cands)
    {
        lock (_aiLock)
        {
            if (_aiCache.TryGetValue(py, out var ai))
                foreach (var a in ai) if (!cands.Contains(a)) cands.Add(a);
        }
    }

    /// <summary>Asynchronously request an AI whole-sentence when the candidate window is shown (with debounce + dedup + timeout fallback, never blocks input).
    /// Reserved reference 2 (ask-AI trigger): if a future "= triggers external query" is wanted, extract the text after the trigger before this method
    /// and route it through the AskExternal branch; under local-only mode the = key is committed as-is (mutually exclusive).</summary>
    private void TryAiSuggest(string py, IReadOnlyList<string> baseCands)
    {
        // Local-only mode (reference 1): intercept network call sites, with throttled fallback logging (input content never leaves this machine)
        if (_localOnly)
        {
            if (_localOnlyLastLog == DateTime.MinValue ||
                DateTime.Now - _localOnlyLastLog > TimeSpan.FromSeconds(5))
            {
                _localOnlyLastLog = DateTime.Now;
                Log("纯本地模式：已拦截 AI 联网请求（输入内容永不出本机）");
            }
            return;
        }
        if (!AiCloud.Enabled) return;
        if (string.IsNullOrEmpty(py) || py.Length < AiMinPinyinLen) return;
        bool shouldAsk;
        lock (_aiLock)
        {
            if (_aiInFlight.Contains(py)) return;
            shouldAsk = !_aiCache.ContainsKey(py);
            if (shouldAsk) _aiInFlight.Add(py);
        }
        if (!shouldAsk) return;
        if (DateTime.Now - _lastAiReq < AiDebounce)
        {
            lock (_aiLock) _aiInFlight.Remove(py);
            return;
        }
        _lastAiReq = DateTime.Now;
        var pinyin = py;
        var ctx = _engine?.LastCommittedText ?? "";
        var baseList = new List<string>(baseCands);
        System.Threading.Tasks.Task.Run(async () =>
        {
            var ai = await AiCloud.SuggestSentenceAsync(pinyin, ctx).ConfigureAwait(false);
            lock (_aiLock)
            {
                if (ai.Length > 0)
                {
                    if (_aiCache.Count >= AiCacheLimit) _aiCache.Clear();   // crude bound, keeps memory and cost flat
                    _aiCache[pinyin] = ai;
                }
                _aiInFlight.Remove(pinyin);
            }
            if (ai.Length == 0) return;
            Dispatcher.Invoke(() =>
            {
                if (_candidateWindow == null || !_candidateWindow.IsVisible) return;
                if (string.Equals(_aiActivePy, pinyin, StringComparison.Ordinal))
                {
                    foreach (var a in ai) if (!baseList.Contains(a)) baseList.Add(a);
                    _candidateWindow.SetCandidates(baseList, false, baseList.Count, 0, 9, pinyin);
                }
            });
        });
    }

    private void PumpQueue()
    {
        while (_keyQueue.TryDequeue(out var ev))
            HandleKeyEvent(ev);
    }

    private void HandleKeyEvent(KeyEvent ev)
    {
        if (_engine == null || _candidateWindow == null) return;

        switch (ev.Type)
        {
            case KeyEventType.ToggleMode:
                _isChineseMode = !_isChineseMode;
                Log($"mode -> {(_isChineseMode ? "中文" : "英文")}");
                if (_tray != null)
                    _tray.Text = $"MyIME 输入法 [{(_isChineseMode ? "中" : "英")}]";
                _engine.Clear();
                _currentCandidates.Clear();
                _candidateWindow.HideWindow();
                _composingFlag = false;
                _pageIndex = 0;
                break;

            case KeyEventType.Letter:
                _pageIndex = 0;
                _engine.Append(ev.Char);
                UpdateCandidates();
                break;

            case KeyEventType.Digit:
                if (_composingFlag)
                {
                    // Composing: 1-9 pick a candidate; 0 is ignored (keeps current state)
                    if (ev.Char >= '1' && ev.Char <= '9')
                    {
                        int globalIndex = _pageIndex * PageSize + (ev.Char - '1');
                        CommitCandidate(globalIndex);
                    }
                }
                else
                {
                    // Not composing: digits are committed directly to the screen (mixed Chinese-English input)
                    SendInputHelper.SendText(ev.Char.ToString());
                }
                break;

            case KeyEventType.LockDigit:
                if (ev.Char >= '1' && ev.Char <= '9')
                {
                    int globalIndex = _pageIndex * PageSize + (ev.Char - '1');
                    LockCandidate(globalIndex);
                }
                break;

            case KeyEventType.Space:
                CommitCandidate(_pageIndex * PageSize);
                break;

            case KeyEventType.Backspace:
                _pageIndex = 0;
                _engine.Backspace();
                UpdateCandidates();
                break;

            case KeyEventType.Enter:
            case KeyEventType.Escape:
                // Mixed Chinese-English input: Enter commits the inline English string to the screen; otherwise clear the buffer
                if (ev.Type == KeyEventType.Enter
                    && _engine.IsEnglish && _engine.Buffer.Length > 0)
                {
                    var eng = _engine.Buffer;
                    _engine.Clear();
                    _currentCandidates.Clear();
                    _candidateWindow.HideWindow();
                    _composingFlag = false;
                    _pageIndex = 0;
                    SendInputHelper.SendText(eng);
                }
                else
                {
                    _engine.Clear();
                    _currentCandidates.Clear();
                    _candidateWindow.HideWindow();
                    _composingFlag = false;
                    _pageIndex = 0;
                }
                break;

            case KeyEventType.PageNext:
                if (_currentCandidates.Count > 0)
                {
                    int maxPage = (_currentCandidates.Count - 1) / PageSize;
                    if (_pageIndex < maxPage)
                    {
                        _pageIndex++;
                        UpdateCandidates();
                    }
                }
                break;

            case KeyEventType.PagePrev:
                if (_currentCandidates.Count > 0 && _pageIndex > 0)
                {
                    _pageIndex--;
                    UpdateCandidates();
                }
                break;

            case KeyEventType.Punctuation:
                // Composing: commit the top candidate first, then commit the punctuation
                if (_composingFlag && _currentCandidates.Count > 0)
                {
                    var first = _currentCandidates[0];
                    _userDict?.Learn(_engine.Buffer, first);
                    _engine?.Select(0);
                    _engine?.Clear();
                    _currentCandidates.Clear();
                    _candidateWindow.HideWindow();
                    _composingFlag = false;
                    _pageIndex = 0;
                    SendInputHelper.SendText(first);
                }
                SendInputHelper.SendText(ev.Text);
                break;
        }
    }

    private void LockCandidate(int index)
    {
        if (_engine == null || _userDict == null || _candidateWindow == null) return;
        if (index < 0 || index >= _currentCandidates.Count) return;

        var pinyin = _engine.Buffer;
        var word = _currentCandidates[index];
        _userDict.Lock(pinyin, word);
        _engine.Lock(pinyin, word);
        Log($"locked '{pinyin}' -> '{word}'");

        UpdateCandidates();
    }

    private void CommitCandidate(int index)
    {
        if (_engine == null || _candidateWindow == null || _userDict == null) return;

        if (_useTsf)
        {
            // TSF mode: candidate-window click -> in-page index (0-based) -> digit key (1-based) -> C++ digit-pick commits immediately and learns.
            // The candidates shown in the window = the TextService's current page (passed via @SHOW), so the in-page index maps one-to-one to digit keys.
            // Note: do NOT use _currentCandidates here (only filled in hook mode; empty under TSF) to detect out-of-range.
            var key = index + 1; // in-page 0-based -> digit key 1-based
            Log($"candclick idx={index} key={key} useTsf");
            if (key >= 1 && key <= 9)
                SendInputHelper.SendKey((byte)('0' + key));
            // Local UI closes immediately (the C++ side will also send @HIDE/@LEARN after committing; this hides the window right away as a fallback)
            _currentCandidates.Clear();
            _candidateWindow.HideWindow();
            _composingFlag = false;
            _pageIndex = 0;
            return;
        }

        if (index < 0 || index >= _currentCandidates.Count)
        {
            _engine.Clear();
            _currentCandidates.Clear();
            _candidateWindow.HideWindow();
            _composingFlag = false;
            _pageIndex = 0;
            return;
        }

        var pinyin = _engine.Buffer;
        var word = _currentCandidates[index];
        _userDict.Learn(pinyin, word);

        // Let librime record the pick too: select_candidate feeds its user dictionary, so the
        // same word climbs on the next typing — this is what Microsoft Pinyin does quietly.
        _engine.Select(index);

        _engine.Clear();
        _currentCandidates.Clear();
        _candidateWindow.HideWindow();
        _composingFlag = false;
        _pageIndex = 0;

        SendInputHelper.SendText(word);
    }

    private void UpdateCandidates()
    {
        if (_engine == null || _candidateWindow == null) return;

        if (!_engine.IsComposing)
        {
            _currentCandidates.Clear();
            _candidateWindow.HideWindow();
            _composingFlag = false;
            _pageIndex = 0;
            return;
        }

        var candidates = _engine.GetCandidates();
        if (candidates.Count == 0)
        {
            _currentCandidates.Clear();
            _candidateWindow.HideWindow();
            _composingFlag = true;
            return;
        }

        _currentCandidates = candidates;
        _composingFlag = true;

        int maxPage = (candidates.Count - 1) / PageSize;
        if (_pageIndex > maxPage) _pageIndex = maxPage;

        int start = _pageIndex * PageSize;
        int count = Math.Min(PageSize, candidates.Count - start);
        var page = new System.Collections.Generic.List<string>(count);
        for (int i = 0; i < count; i++)
            page.Add(candidates[start + i]);

        var locked = _engine.IsLocked(_engine.Buffer);
        _candidateWindow.SetCandidates(page, locked, candidates.Count, _pageIndex, PageSize, _engine.Buffer);

        var caret = CaretHelper.GetCaretScreenPosition();
        if (caret.HasValue)
            _candidateWindow.ShowAt(caret.Value.X, caret.Value.Y + 4);
        else
        {
            var p = Cursor.Position;
            _candidateWindow.ShowAt(p.X, p.Y + 20);
        }
    }

    /// <summary>Mouse wheel paging: delta is +1/-1; out-of-range is ignored.</summary>
    private void PageStep(int delta)
    {
        if (_engine == null || _candidateWindow == null) return;

        if (_useTsf)
        {
            // TSF mode: candidates are pushed by the C++ service via @SHOW (_currentCandidates is empty, and the engine keeps no buffer).
            // Paging buttons -> simulate paging keys for the C++ service ('=' next page / '-' previous page); the service re-@SHOWs the new page after paging.
            Log($"candpage delta={delta} useTsf");
            // Paging buttons -> simulate PgDn/PgUp (VK_NEXT/VK_PRIOR, layout-independent; TSF explicitly swallows and pages while composing).
            // Previously we used '='/'-' (VK_OEM_PLUS/MINUS); under Chinese keyboard layouts the VK is not stable, and sometimes the key reached TSF but was not recognized as paging -> "can't switch pages".
            if (delta > 0) SendInputHelper.SendKey(0x22);   // VK_NEXT (PgDn) next page
            else           SendInputHelper.SendKey(0x21);   // VK_PRIOR (PgUp) previous page
            return;
        }

        if (_currentCandidates.Count == 0) return;
        int maxPage = (_currentCandidates.Count - 1) / PageSize;
        int newIndex = _pageIndex + delta;
        if (newIndex < 0 || newIndex > maxPage) return;
        _pageIndex = newIndex;
        UpdateCandidates();
    }

    /// <summary>Commit a symbol from the symbol panel: if composing, commit the top candidate first, then the symbol.</summary>
    private void CommitSymbol(string sym)
    {
        if (string.IsNullOrEmpty(sym)) return;

        if (_useTsf)
        {
            // TSF mode: while the candidate window is shown (composing), first simulate Space to commit the top candidate, then insert the symbol,
            // so a dangling pinyin composition doesn't get mixed together with the symbol.
            if (_candidateWindow != null && _candidateWindow.IsVisible)
            {
                SendInputHelper.SendKey(0x20);   // VK_SPACE commit top candidate
                _candidateWindow.HideWindow();
                Log("symbol: commit first (space) then insert");
            }
            SendInputHelper.SendText(sym);
            Log($"symbol committed: {sym} (tsf)");
            return;
        }

        if (_composingFlag && _currentCandidates.Count > 0)
        {
            var first = _currentCandidates[0];
            _userDict?.Learn(_engine?.Buffer ?? "", first);
            _engine?.Select(0);
            _engine?.Clear();
            _currentCandidates.Clear();
            _candidateWindow?.HideWindow();
            _composingFlag = false;
            _pageIndex = 0;
            SendInputHelper.SendText(first);
        }
        SendInputHelper.SendText(sym);
        Log($"symbol committed: {sym}");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log("=== exit ===");
        _pipeServer?.Stop();
        _pump?.Stop();
        NativeHook.Uninstall();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        base.OnExit(e);
    }
}