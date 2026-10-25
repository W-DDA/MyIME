using System.Collections.Generic;

namespace ImeCore.Engine;

/// <summary>
/// In Chinese mode, maps half-width keystrokes to full-width punctuation.
/// The key is (vk, shift-held).
/// </summary>
public static class PunctuationTable
{
    private static readonly Dictionary<(int Vk, bool Shift), string> Map = new()
    {
        // No Shift
        { (0xBC, false), "，" },   // ,
        { (0xBE, false), "。" },   // .
        { (0xBA, false), "；" },   // ;
        { (0xDE, false), "'" },    // ' (temporarily using straight quote)
        { (0xBF, false), "、" },   // /
        { (0xDB, false), "【" },   // [
        { (0xDD, false), "】" },   // ]
        { (0xDC, false), "、" },   // \
        { (0xC0, false), "·" },    // `

        // Shift
        { (0x31, true), "！" },    // !
        { (0x34, true), "￥" },    // $
        { (0x36, true), "……" },  // ^
        { (0x39, true), "（" },    // (
        { (0x30, true), "）" },    // )
        { (0xBD, true), "——" },  // _
        { (0xBB, true), "＋" },   // +
        { (0xBA, true), "：" },    // :
        { (0xDE, true), "\"" },    // " (temporarily using straight quote)
        { (0xBC, true), "《" },    // <
        { (0xBE, true), "》" },    // >
        { (0xBF, true), "？" },    // ?
    };

    public static bool TryGet(int vk, bool shift, out string punct)
    {
        return Map.TryGetValue((vk, shift), out punct!);
    }
}