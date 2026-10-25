using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ImeCore.Engine;

public class UserDict
{
    private readonly string _path;
    private readonly Dictionary<string, string> _locked = new();
    // User-coined words: pinyin -> word -> count
    private readonly Dictionary<string, Dictionary<string, int>> _learned = new();
    // Forgetting curve: pinyin -> word -> last-used timestamp (UtcTicks), used for time-decay ranking
    private readonly Dictionary<string, Dictionary<string, long>> _learnedMeta = new();
    // Personal misspelling memory: mistyped pinyin -> correct word -> count
    // (combinations the user often mistypes and corrects; learned automatically)
    private readonly Dictionary<string, Dictionary<string, int>> _misspelled = new();

    public UserDict(string path)
    {
        _path = path;
        if (!File.Exists(path)) return;

        try
        {
            var json = File.ReadAllText(path);
            var data = JsonSerializer.Deserialize<UserDictData>(json);
            if (data != null)
            {
                if (data.Locked != null)
                    foreach (var kv in data.Locked) _locked[kv.Key] = kv.Value;
                if (data.Learned != null)
                    foreach (var kv in data.Learned) _learned[kv.Key] = kv.Value;
                if (data.LearnedMeta != null)
                    foreach (var kv in data.LearnedMeta) _learnedMeta[kv.Key] = kv.Value;
                if (data.Misspelled != null)
                    foreach (var kv in data.Misspelled) _misspelled[kv.Key] = kv.Value;
            }
        }
        catch { }
    }

    public IReadOnlyDictionary<string, string> Locked => _locked;

    public void Lock(string pinyin, string word)
    {
        _locked[pinyin.ToLowerInvariant()] = word;
        Save();
    }

    public bool Unlock(string pinyin)
    {
        var removed = _locked.Remove(pinyin.ToLowerInvariant());
        if (removed) Save();
        return removed;
    }

    /// <summary>Record a user commit, for user-coined-word learning.</summary>
    public void Learn(string pinyin, string word)
    {
        var py = pinyin.ToLowerInvariant();
        if (py.Length == 0 || word.Length == 0) return;

        if (!_learned.TryGetValue(py, out var words))
            _learned[py] = words = new Dictionary<string, int>();

        words.TryGetValue(word, out var count);
        words[word] = count + 1;

        if (!_learnedMeta.TryGetValue(py, out var meta))
            _learnedMeta[py] = meta = new Dictionary<string, long>();
        meta[word] = DateTime.UtcNow.Ticks;

        // We don't batch writes to disk; for simplicity we write every time.
        // The IO volume is negligible on a modern SSD.
        Save();
    }

    /// <summary>Record a personal misspelling: the user typed pinyin but picked correctWord
    /// (meaning pinyin was a misspelling). Next time pinyin is typed, pull correctWord to the front.
    /// Exclusive smart-correction memory.</summary>
    public void LearnMisspelling(string pinyin, string correctWord)
    {
        var py = pinyin.ToLowerInvariant();
        if (py.Length == 0 || correctWord.Length == 0) return;
        if (!_misspelled.TryGetValue(py, out var words))
            _misspelled[py] = words = new Dictionary<string, int>();
        words.TryGetValue(correctWord, out var count);
        words[correctWord] = count + 1;
        Save();
    }

    /// <summary>Return the correct words for a mistyped pinyin, ordered by count descending.</summary>
    public List<string> GetMisspelled(string pinyin)
    {
        var py = pinyin.ToLowerInvariant();
        if (!_misspelled.TryGetValue(py, out var words)) return new List<string>();
        var list = new List<KeyValuePair<string, int>>(words);
        list.Sort((a, b) => b.Value.CompareTo(a.Value));
        var result = new List<string>(list.Count);
        foreach (var kv in list) result.Add(kv.Key);
        return result;
    }

    /// <summary>Return words the user has learned, ordered by count descending.</summary>
    public List<string> GetLearned(string pinyin)
    {
        var py = pinyin.ToLowerInvariant();
        if (!_learned.TryGetValue(py, out var words)) return new List<string>();

        var list = new List<(string W, double S)>();
        long now = DateTime.UtcNow.Ticks;
        foreach (var kv in words)
            list.Add((kv.Key, DecayedScore(kv.Value, GetLastUsed(py, kv.Key), now)));
        list.Sort((a, b) => b.S.CompareTo(a.S));

        var result = new List<string>(list.Count);
        foreach (var (w, _) in list) result.Add(w);
        return result;
    }

    /// <summary>Forgetting curve: score by usage count + time decay (half-life 14 days;
    /// words used today get an extra x3).</summary>
    private static double DecayedScore(int count, long lastUsedTicks, long now)
    {
        double days = lastUsedTicks == 0 ? 30.0 : (now - lastUsedTicks) / (double)TimeSpan.TicksPerDay;
        if (days < 0) days = 0;
        double decay = Math.Exp(-days / 14.0);
        double s = count * decay;
        if (days < 1.0) s *= 3;
        return s;
    }

    private long GetLastUsed(string pinyin, string word)
    {
        if (_learnedMeta.TryGetValue(pinyin, out var meta) && meta.TryGetValue(word, out var t))
            return t;
        return 0;  // Legacy data has no timestamp -> DecayedScore treats it as 30 days ago (medium decay)
    }

    /// <summary>Sentence association: return all learned words (sentences/collocations) whose pinyin
    /// starts with pinyin, ordered by count descending, deduplicated, top max.</summary>
    public List<string> GetLearnedPrefix(string pinyin, int max = 8)
    {
        var py = pinyin.ToLowerInvariant();
        if (py.Length == 0 || _learned.Count == 0) return new List<string>();

        long now = DateTime.UtcNow.Ticks;
        var list = new List<(string W, double S)>();
        foreach (var kv in _learned)
        {
            if (kv.Key.StartsWith(py))
            {
                foreach (var (w, c) in kv.Value)
                    list.Add((w, DecayedScore(c, GetLastUsed(kv.Key, w), now)));
            }
        }
        list.Sort((a, b) => b.S.CompareTo(a.S));

        var result = new List<string>();
        foreach (var (w, _) in list)
        {
            if (!result.Contains(w))
                result.Add(w);
            if (result.Count >= max) break;
        }
        return result;
    }

    /// <summary>Export the user dictionary to a backup file (learned words/timestamps/misspellings/locks),
    /// for manual migration to another machine.</summary>
    public void Export(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var data = new UserDictData
        {
            Locked = new Dictionary<string, string>(_locked),
            Learned = new Dictionary<string, Dictionary<string, int>>(_learned),
            LearnedMeta = new Dictionary<string, Dictionary<string, long>>(_learnedMeta),
            Misspelled = new Dictionary<string, Dictionary<string, int>>(_misspelled)
        };
        var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }

    /// <summary>Import the user dictionary from a backup file (incremental merge: counts add up,
    /// timestamps take the newer one, conflicts are not overwritten).</summary>
    public void Import(string path)
    {
        if (!File.Exists(path)) return;
        var json = File.ReadAllText(path);
        UserDictData? data;
        try { data = JsonSerializer.Deserialize<UserDictData>(json); }
        catch { return; }
        if (data == null) return;

        if (data.Learned != null)
            foreach (var kv in data.Learned)
            {
                if (!_learned.TryGetValue(kv.Key, out var cur)) _learned[kv.Key] = cur = new Dictionary<string, int>();
                foreach (var (w, c) in kv.Value)
                    cur[w] = cur.TryGetValue(w, out var cc) ? cc + c : c;
            }
        if (data.LearnedMeta != null)
            foreach (var kv in data.LearnedMeta)
            {
                if (!_learnedMeta.TryGetValue(kv.Key, out var cur)) _learnedMeta[kv.Key] = cur = new Dictionary<string, long>();
                foreach (var (w, t) in kv.Value)
                    if (!cur.TryGetValue(w, out var ct) || t > ct) cur[w] = t;
            }
        if (data.Misspelled != null)
            foreach (var kv in data.Misspelled)
            {
                if (!_misspelled.TryGetValue(kv.Key, out var cur)) _misspelled[kv.Key] = cur = new Dictionary<string, int>();
                foreach (var (w, c) in kv.Value)
                    cur[w] = cur.TryGetValue(w, out var cc) ? cc + c : c;
            }
        if (data.Locked != null)
            foreach (var kv in data.Locked) _locked[kv.Key] = kv.Value;
        Save();
    }

    private void Save()
    {
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var data = new UserDictData
        {
            Locked = new Dictionary<string, string>(_locked),
            Learned = new Dictionary<string, Dictionary<string, int>>(_learned),
            LearnedMeta = new Dictionary<string, Dictionary<string, long>>(_learnedMeta),
            Misspelled = new Dictionary<string, Dictionary<string, int>>(_misspelled)
        };
        var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_path, json);
    }

    private class UserDictData
    {
        public Dictionary<string, string>? Locked { get; set; }
        public Dictionary<string, Dictionary<string, int>>? Learned { get; set; }
        public Dictionary<string, Dictionary<string, long>>? LearnedMeta { get; set; }
        public Dictionary<string, Dictionary<string, int>>? Misspelled { get; set; }
    }
}