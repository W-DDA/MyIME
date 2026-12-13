using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace ImeApp;

/// <summary>MyIME settings panel: writes the fuzzy-pinyin / shuangpin (scheme) / TSF switches to HKCU\Software\MyIME via UI controls.</summary>
public partial class SettingsWindow : Window
{
    private readonly Action _onChanged;
    private readonly Action<string>? _onExport;
    private readonly Action<string>? _onImport;
    private readonly Action? _onRestartEngine;
    private readonly List<string> _phrases = new();
    private bool _phrasesChanged;
    private static string PhraseFile =>
        System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyIME", "phrases.txt");

    public SettingsWindow(Action onChanged, Action<string>? onExport = null, Action<string>? onImport = null,
                          Action? onRestartEngine = null)
    {
        InitializeComponent();
        _onChanged = onChanged;
        _onExport = onExport;
        _onImport = onImport;
        _onRestartEngine = onRestartEngine;

        cmbScheme.Items.Add("小鹤");
        cmbScheme.Items.Add("微软");
        cmbScheme.Items.Add("搜狗");
        cmbScheme.Items.Add("自然码");

        LoadFromSettings();
        LoadPhrasesToList();
    }

    private void LoadFromSettings()
    {
        chkFuzzy.IsChecked = ReadInt("Fuzzy") == 1;
        chkShuangpin.IsChecked = ReadInt("Shuangpin") == 1;
        chkJianpin.IsChecked = ReadInt("Jianpin") != 0;   // jianpin (initial-letter abbreviation) on by default
        chkHorizontal.IsChecked = ReadInt("CandidateLayout") == 1;   // horizontal candidate layout
        chkMixedZhEn.IsChecked = ReadInt("MixedZhEn") != 0;   // smart Chinese-English mixed input on by default
        chkLocalOnly.IsChecked = ReadInt("LocalOnly") == 1;   // local-only mode (privacy) off by default
        chkTraditional.IsChecked = App.ReadFileSwitch("Traditional");   // 繁简输出（繁体），file-backed
        chkTsf.IsChecked = ReadInt("UseTsf") == 1;
        chkAutoStart.IsChecked = ReadInt("AutoStart") == 1;

        int scheme = ReadInt("ShuangpinScheme");
        if (scheme < 1 || scheme > 4) scheme = 1;
        cmbScheme.SelectedIndex = scheme - 1;
        UpdateSchemeEnabled();
    }

    private void UpdateSchemeEnabled()
    {
        cmbScheme.IsEnabled = chkShuangpin.IsChecked == true;
    }

    private void CmbScheme_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // The scheme combo's enabled state is always driven by the shuangpin checkbox
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        WriteInt("Fuzzy", chkFuzzy.IsChecked == true ? 1 : 0);
        WriteInt("Shuangpin", chkShuangpin.IsChecked == true ? 1 : 0);
        WriteInt("Jianpin", chkJianpin.IsChecked == true ? 1 : 0);
        WriteInt("CandidateLayout", chkHorizontal.IsChecked == true ? 1 : 0);
        WriteInt("MixedZhEn", chkMixedZhEn.IsChecked == true ? 1 : 0);
        WriteInt("LocalOnly", chkLocalOnly.IsChecked == true ? 1 : 0);
        App.WriteFileSwitch("Traditional", chkTraditional.IsChecked == true);
        WriteInt("UseTsf", chkTsf.IsChecked == true ? 1 : 0);
        WriteInt("AutoStart", chkAutoStart.IsChecked == true ? 1 : 0);
        ApplyAutoStart(chkAutoStart.IsChecked == true);
        int scheme = cmbScheme.SelectedIndex >= 0 ? cmbScheme.SelectedIndex + 1 : 1;
        WriteInt("ShuangpinScheme", scheme);

        WritePhrasesFile();
        if (_phrasesChanged) _onRestartEngine?.Invoke();
        _onChanged?.Invoke();
        Close();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    // ---------- Auto-start on boot (shortcut in the Startup folder, never the Run key) ----------
    private static void ApplyAutoStart(bool enable)
    {
        try
        {
            string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            string lnk = Path.Combine(startup, "MyIME.lnk");
            if (!enable)
            {
                if (File.Exists(lnk)) File.Delete(lnk);
                return;
            }
            string? exe = Environment.ProcessPath;
            if (exe == null) return;
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic sc = shell.CreateShortcut(lnk);
            sc.TargetPath = exe;
            sc.WorkingDirectory = Path.GetDirectoryName(exe) ?? "";
            sc.Save();
        }
        catch { }
    }

    // ---------- Custom phrase management ----------
    private void LoadPhrasesToList()
    {
        _phrases.Clear();
        try
        {
            if (File.Exists(PhraseFile))
            {
                foreach (var line in File.ReadAllLines(PhraseFile))
                {
                    var t = line.Trim();
                    if (t.Length == 0 || t.StartsWith('#')) continue;
                    var parts = t.Split('\t');
                    if (parts.Length < 2) continue;
                    var key = parts[0].Trim();
                    var text = parts[1].Trim();
                    if (key.Length == 0 || text.Length == 0) continue;
                    int freq = parts.Length >= 3 && int.TryParse(parts[2], out var f) ? f : 1;
                    _phrases.Add(key + "\t" + text + "\t" + freq);
                }
            }
        }
        catch { }
        RefreshPhraseList();
    }

    private void RefreshPhraseList()
    {
        lstPhrases.Items.Clear();
        foreach (var p in _phrases)
        {
            var parts = p.Split('\t');
            var key = parts.Length > 0 ? parts[0] : p;
            var text = parts.Length > 1 ? parts[1] : "";
            lstPhrases.Items.Add(key + "  →  " + text);
        }
    }

    private void BtnAddPhrase_Click(object sender, RoutedEventArgs e)
    {
        var key = txtPhraseKey.Text.Trim();
        var text = txtPhraseText.Text.Trim();
        if (key.Length == 0 || text.Length == 0)
        {
            System.Windows.MessageBox.Show("简称和短语内容都不能为空。", "MyIME");
            return;
        }
        for (int i = _phrases.Count - 1; i >= 0; i--)
            if (_phrases[i].StartsWith(key + "\t", StringComparison.OrdinalIgnoreCase))
                _phrases.RemoveAt(i);
        _phrases.Add(key + "\t" + text + "\t1");
        _phrasesChanged = true;
        WritePhrasesFile();
        RefreshPhraseList();
        txtPhraseKey.Clear();
        txtPhraseText.Clear();
        txtPhraseKey.Focus();
    }

    private void BtnDelPhrase_Click(object sender, RoutedEventArgs e)
    {
        if (lstPhrases.SelectedIndex < 0 || lstPhrases.SelectedIndex >= _phrases.Count)
        {
            System.Windows.MessageBox.Show("请先在列表里选中要删除的短语。", "MyIME");
            return;
        }
        _phrases.RemoveAt(lstPhrases.SelectedIndex);
        _phrasesChanged = true;
        WritePhrasesFile();
        RefreshPhraseList();
    }

    private void WritePhrasesFile()
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(PhraseFile)!;
            Directory.CreateDirectory(dir);
            var lines = new List<string> { "# MyIME 自定义短语（简称<TAB>短语<TAB>频率）" };
            lines.AddRange(_phrases);
            File.WriteAllLines(PhraseFile, lines);
        }
        catch { }
    }

    private void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "词库备份 (*.json)|*.json",
            FileName = "MyIME-词库备份-" + System.DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json"
        };
        if (dlg.ShowDialog() == true)
        {
            try { _onExport?.Invoke(dlg.FileName); System.Windows.MessageBox.Show("词库已导出到：\n" + dlg.FileName, "MyIME"); }
            catch (Exception ex) { System.Windows.MessageBox.Show("导出失败：" + ex.Message, "MyIME"); }
        }
    }

    private void BtnImport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "词库备份 (*.json)|*.json" };
        if (dlg.ShowDialog() == true)
        {
            try { _onImport?.Invoke(dlg.FileName); System.Windows.MessageBox.Show("词库已导入并合并完成。", "MyIME"); }
            catch (Exception ex) { System.Windows.MessageBox.Show("导入失败：" + ex.Message, "MyIME"); }
        }
    }

    private static int ReadInt(string name) => App.ReadFileInt(name, 0);

    private static void WriteInt(string name, int value) => App.WriteFileInt(name, value);
}
