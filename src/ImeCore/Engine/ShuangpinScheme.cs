namespace ImeCore.Engine;

/// <summary>
/// Shuangpin (double-pinyin) scheme ids kept for the settings panel.
/// The actual key tables now live in the Rime schema (double_pinyin_*.schema.yaml);
/// this enum only carries the user's choice through the UI.
/// </summary>
public enum ShuangpinScheme
{
    /// <summary>Xiaohe Shuangpin (default).</summary>
    Xiaohe = 1,
    /// <summary>Microsoft Shuangpin (ing on the ';' key).</summary>
    Microsoft = 2,
    /// <summary>Sogou Shuangpin (same key layout as Microsoft; ing on the ';' key).</summary>
    Sogou = 3,
    /// <summary>Ziranma Shuangpin.</summary>
    Ziranma = 4,
}