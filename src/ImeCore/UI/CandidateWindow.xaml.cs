using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.IO;
using System.Windows.Media.Effects;

namespace ImeCore.UI;

public partial class CandidateWindow : Window
{
    /// <summary>A candidate item was clicked by the user. The argument is the in-page index (0-based).</summary>
    public event Action<int>? CandidateSelected;

    /// <summary>Mouse-clicked page navigation: request next page / previous page.</summary>
    public event Action? PageNextRequested;
    public event Action? PagePrevRequested;

    /// <summary>A symbol in the symbol panel was clicked by the user.</summary>
    public event Action<string>? SymbolSelected;

    // Common Chinese punctuation / special symbols (data source for the visual symbol panel)
    private static readonly string[] CommonSymbols =
    {
        "，", "。", "、", "！", "？", "；", "：",
        "…", "—", "·", "～", "《", "》", "【", "】",
        "（", "）", "“", "”", "‘", "’", "，", ".",
        "¥", "€", "±", "×", "÷", "°", "#", "@",
    };

    // Light-theme palette
    private static readonly Color BgL = Color.FromRgb(0xF7, 0xF7, 0xF7);
    private static readonly Color BorderL = Color.FromArgb(0x33, 0x00, 0x00, 0x00);
    private static readonly Color TextL = Color.FromRgb(0x1A, 0x1A, 0x1A);
    private static readonly Color MutedL = Color.FromRgb(0x8A, 0x8A, 0x8A);
    private static readonly Color DividerL = Color.FromArgb(0x22, 0x00, 0x00, 0x00);
    private static readonly Color AccentL = Color.FromRgb(0x00, 0x78, 0xD4);
    private static readonly Color HoverL = Color.FromRgb(0x2B, 0x8A, 0xD4);   // Opaque blue: whichever candidate row the mouse hovers turns blue

    // Dark-theme palette
    private static readonly Color BgD = Color.FromRgb(0x2B, 0x2B, 0x2B);
    private static readonly Color BorderD = Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF);
    private static readonly Color TextD = Color.FromRgb(0xE8, 0xE8, 0xE8);
    private static readonly Color MutedD = Color.FromRgb(0x9A, 0x9A, 0x9A);
    private static readonly Color DividerD = Color.FromArgb(0x3D, 0xFF, 0xFF, 0xFF);
    private static readonly Color AccentD = Color.FromRgb(0x4C, 0xC2, 0xFF);
    private static readonly Color HoverD = Color.FromArgb(0x40, 0x4C, 0xC2, 0xFF);

    // Blue theme (tech blue)
    private static readonly Color BgB = Color.FromRgb(0x13, 0x1E, 0x2A);
    private static readonly Color BorderB = Color.FromArgb(0x66, 0x4C, 0xC2, 0xFF);
    private static readonly Color TextB = Color.FromRgb(0xE8, 0xF2, 0xFA);
    private static readonly Color MutedB = Color.FromRgb(0x7F, 0x9C, 0xB5);
    private static readonly Color DividerB = Color.FromArgb(0x3D, 0x4C, 0xC2, 0xFF);
    private static readonly Color AccentB = Color.FromRgb(0x4C, 0xC2, 0xFF);
    private static readonly Color HoverB = Color.FromArgb(0x55, 0x4C, 0xC2, 0xFF);

    // Purple theme
    private static readonly Color BgP = Color.FromRgb(0x24, 0x1E, 0x33);
    private static readonly Color BorderP = Color.FromArgb(0x66, 0xB0, 0x6E, 0xF0);
    private static readonly Color TextP = Color.FromRgb(0xF0, 0xEA, 0xFA);
    private static readonly Color MutedP = Color.FromRgb(0xA5, 0x9A, 0xC0);
    private static readonly Color DividerP = Color.FromArgb(0x3D, 0xB0, 0x6E, 0xF0);
    private static readonly Color AccentP = Color.FromRgb(0xB0, 0x6E, 0xF0);
    private static readonly Color HoverP = Color.FromArgb(0x55, 0xB0, 0x6E, 0xF0);

    // Green theme (eye-friendly)
    private static readonly Color BgG = Color.FromRgb(0x1E, 0x2A, 0x20);
    private static readonly Color BorderG = Color.FromArgb(0x66, 0x5B, 0xC9, 0x6F);
    private static readonly Color TextG = Color.FromRgb(0xE8, 0xF4, 0xEA);
    private static readonly Color MutedG = Color.FromRgb(0x8F, 0xB5, 0x96);
    private static readonly Color DividerG = Color.FromArgb(0x3D, 0x5B, 0xC9, 0x6F);
    private static readonly Color AccentG = Color.FromRgb(0x5B, 0xC9, 0x6F);
    private static readonly Color HoverG = Color.FromArgb(0x55, 0x5B, 0xC9, 0x6F);

    private static bool _themeApplied;
    private static bool _darkTheme;
    private static int _themeId = -1;
    private static string? _skinPath;

    public CandidateWindow()
    {
        InitializeComponent();
        if (!_themeApplied)
        {
            _darkTheme = IsSystemDarkTheme();
            _themeId = ReadTheme();
            _themeApplied = true;
        }
        ApplyTheme();
        BuildSymbols();
    }

    private static int ReadTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\MyIME");
            if (key?.GetValue("CandidateTheme") is int v) return v;
        }
        catch { }
        return 0;
    }

    public void SetTheme(int id)
    {
        _themeId = id;
        if (_themeApplied) ApplyTheme();
    }

    /// <summary>Import a user-provided image as the candidate-window skin. Pass null for imagePath to restore theme colors.</summary>
    public void SetSkin(string? imagePath)
    {
        _skinPath = imagePath;
        if (_themeApplied) ApplyTheme();
    }

    /// <summary>Update the candidate list. pageCandidates is the candidates on the current page; pinyin is the pinyin string being typed.</summary>
    public void SetCandidates(
        IReadOnlyList<string> pageCandidates,
        bool firstIsLocked,
        int totalCount,
        int pageIndex,
        int pageSize,
        string pinyin)
    {
        ComposingText.Text = ToneRenderer.Render(pinyin,
            pageCandidates.Count > 0 ? pageCandidates[0] : null);

        int totalPages = totalCount > 0 ? (totalCount + pageSize - 1) / pageSize : 1;
        var pageText = totalCount > pageSize ? $"{pageIndex + 1}/{totalPages}" : "";
        PageIndicator.Text = pageText;
        PageIndicatorBottom.Text = pageText;
        PagePrevBtn.IsEnabled = pageIndex > 0;
        PageNextBtn.IsEnabled = pageIndex < totalPages - 1;

        var items = new List<CandidateItem>(pageCandidates.Count);
        for (int i = 0; i < pageCandidates.Count; i++)
        {
            var globalIndex = pageIndex * pageSize + i;
            var key = i < 9 ? (i + 1).ToString() : "";
            var lockMark = (globalIndex == 0 && firstIsLocked) ? "  🔒" : "";
            items.Add(new CandidateItem
            {
                Index = i,
                KeyLabel = key,
                DisplayText = pageCandidates[i] + lockMark,
                IsDefault = i == 0
            });
        }
        CandidateList.ItemsSource = items;
    }

    public void ShowAt(double x, double y)
    {
        UpdateLayout();
        var w = ActualWidth > 0 ? ActualWidth : 200;
        var h = ActualHeight > 0 ? ActualHeight : 40;

        // Sanity fix: when the coordinates are invalid (near the screen origin), fall back to the cursor position so the window does not land in the top-left corner
        if (x <= 4 && y <= 4)
        {
            var p = GetCursorPosPoint();
            x = p.X; y = p.Y + 20;
        }

        var screenW = SystemParameters.PrimaryScreenWidth;
        var screenH = SystemParameters.PrimaryScreenHeight;

        if (x + w > screenW) x = screenW - w - 4;
        if (y + h > screenH) y = y - h - 24;

        Left = x;
        Top = y;

        ShowActivated = false; // Candidate window must not steal focus: the foreground app stays active so the simulated number/page keys reach the TSF service
        if (!IsVisible)
        {
            Show();
            SetNoActivate(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        }
        else
        {
            UpdateLayout();
        }
    }

    // Sanity check: get the current cursor position in screen coordinates (fallback when candidate-window coordinates are invalid)
    private static (int X, int Y) GetCursorPosPoint()
    {
        var p = new NativePoint();
        return GetCursorPos(out p) ? (p.X, p.Y) : (0, 0);
    }
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint lpPoint);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }

    // Clicks on the candidate window must not activate it (otherwise focus leaves the app and the SendInput number keys hit the candidate window instead of TSF).
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_NOACTIVATE = 0x08000000L;
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")]
    private static extern IntPtr SetWindowLong(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    private static void SetNoActivate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        var ex = GetWindowLong(hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLong(hwnd, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_NOACTIVATE));
    }

    public void HideWindow()
    {
        if (IsVisible) Hide();
    }

    /// <summary>Toggle between light and dark theme (called externally when the user switches skin).</summary>
    public static void SetTheme(bool dark)
    {
        _darkTheme = dark;
        _themeApplied = true;
    }

    private void ApplyTheme()
    {
        (Color bg, Color border, Color text, Color muted, Color divider, Color accent, Color hover) c;
        int id = _themeId;
        if (id == 3) c = (BgB, BorderB, TextB, MutedB, DividerB, AccentB, HoverB);
        else if (id == 4) c = (BgP, BorderP, TextP, MutedP, DividerP, AccentP, HoverP);
        else if (id == 5) c = (BgG, BorderG, TextG, MutedG, DividerG, AccentG, HoverG);
        else if (id == 1) c = (BgL, BorderL, TextL, MutedL, DividerL, AccentL, HoverL);
        else if (id == 2) c = (BgD, BorderD, TextD, MutedD, DividerD, AccentD, HoverD);
        else c = _darkTheme
            ? (BgD, BorderD, TextD, MutedD, DividerD, AccentD, HoverD)
            : (BgL, BorderL, TextL, MutedL, DividerL, AccentL, HoverL);
        Resources["BgBrush"] = new SolidColorBrush(c.bg);
        Resources["BorderBrush"] = new SolidColorBrush(c.border);
        Resources["TextBrush"] = new SolidColorBrush(c.text);
        Resources["MutedBrush"] = new SolidColorBrush(c.muted);
        Resources["DividerBrush"] = new SolidColorBrush(c.divider);
        Resources["AccentBrush"] = new SolidColorBrush(c.accent);
        Resources["HoverBrush"] = new SolidColorBrush(c.hover);

        // Selected-candidate highlight: light theme = light-blue background + dark text (Microsoft style); dark theme = blue background + white text
        bool light = _themeId switch { 1 => true, 0 => !_darkTheme, _ => false };
        if (light)
        {
            Resources["HighlightBrush"] = new SolidColorBrush(Color.FromRgb(0xE5, 0xF1, 0xFB));
            Resources["HighlightTextBrush"] = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
            Resources["HighlightColor"] = Color.FromRgb(0xE5, 0xF1, 0xFB);
        }
        else
        {
            Resources["HighlightBrush"] = new SolidColorBrush(Color.FromRgb(0x2B, 0x8A, 0xD4));
            Resources["HighlightTextBrush"] = Brushes.White;
            Resources["HighlightColor"] = Color.FromRgb(0x2B, 0x8A, 0xD4);
        }
        Resources["DefaultTextBrush"] = Brushes.White;

        // User-imported image skin: image as background + semi-transparent black overlay + white text (takes precedence over theme colors)
        if (!string.IsNullOrEmpty(_skinPath) && File.Exists(_skinPath))
        {
            try
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.UriSource = new Uri(_skinPath, UriKind.Absolute);
                img.EndInit();
                Resources["BgBrush"] = new ImageBrush(img) { Stretch = Stretch.Fill };
                Resources["TextBrush"] = Brushes.White;
                Resources["MutedBrush"] = new SolidColorBrush(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF));
                Resources["BorderBrush"] = new SolidColorBrush(Color.FromArgb(0x55, 0x00, 0x00, 0x00));
                Resources["DividerBrush"] = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
                SkinShade.Visibility = Visibility.Visible;
            }
            catch
            {
                _skinPath = null;
                SkinShade.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            SkinShade.Visibility = Visibility.Collapsed;
        }
    }

    private static bool IsSystemDarkTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int v)
                return v == 0;
        }
        catch { }
        return false;
    }

    private void Item_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is int index)
        {
            CandidateSelected?.Invoke(index);
            e.Handled = true;
        }
    }

    /// <summary>Switch the candidate-list layout: true = horizontal (WrapPanel, Sogou style, wraps at a fixed width); false = vertical (one per row, the default).</summary>
    public void SetHorizontal(bool horizontal)
    {
        ItemsPanelTemplate template;
        if (horizontal)
        {
            var wrap = new FrameworkElementFactory(typeof(WrapPanel));
            wrap.SetValue(Panel.MaxWidthProperty, 660.0);
            template = new ItemsPanelTemplate { VisualTree = wrap };
        }
        else
        {
            var stack = new FrameworkElementFactory(typeof(StackPanel));
            template = new ItemsPanelTemplate { VisualTree = stack };
        }
        CandidateList.ItemsPanel = template;
        CandidateList.InvalidateMeasure();
    }

    private void Item_MouseEnter(object sender, MouseEventArgs e)
    {
        // Hover highlight: only non-first candidates (the first candidate is highlighted by the IsDefault trigger using HlBg, to avoid stacking two backgrounds)
        if (sender is Border b && b.Tag is int idx && idx != 0)
        {
            if (b.FindName("HlBg") is System.Windows.Shapes.Rectangle bg)
                bg.Fill = (Brush)Resources["AccentBrush"];
            if (b.FindName("WordText") is TextBlock w)
                w.Foreground = Brushes.White;
        }
    }

    private void Item_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is Border b && b.Tag is int idx && idx != 0)
        {
            if (b.FindName("HlBg") is System.Windows.Shapes.Rectangle bg)
                bg.Fill = Brushes.Transparent;
            if (b.FindName("WordText") is TextBlock w)
                w.Foreground = (Brush)Resources["TextBrush"];
        }
    }

    private void PagePrev_Click(object sender, RoutedEventArgs e) => PagePrevRequested?.Invoke();
    private void PageNext_Click(object sender, RoutedEventArgs e) => PageNextRequested?.Invoke();

    /// <summary>Build the symbol-panel buttons (one Button per symbol; clicking commits it to the screen).</summary>
    private void BuildSymbols()
    {
        foreach (var s in CommonSymbols)
        {
            var btn = new Button
            {
                Content = s,
                Padding = new Thickness(4, 1, 4, 1),
                Margin = new Thickness(1),
                FontSize = 13,
                Foreground = (Brush)Resources["TextBrush"],
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Tag = s,
            };
            btn.Click += (_, _) =>
            {
                if (btn.Tag is string sym) SymbolSelected?.Invoke(sym);
            };
            SymbolWrap.Children.Add(btn);
        }
    }

    private void SymbolToggle_Click(object sender, RoutedEventArgs e)
    {
        SymbolBorder.Visibility = SymbolBorder.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }
}

public class CandidateItem
{
    public int Index { get; set; }
    public string KeyLabel { get; set; } = "";
    public string DisplayText { get; set; } = "";
    public bool IsDefault { get; set; }
}
