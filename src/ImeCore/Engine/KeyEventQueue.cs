using System.Collections.Concurrent;

namespace ImeCore.Engine;

public enum KeyEventType
{
    Letter,
    Digit,
    LockDigit,
    Space,
    Backspace,
    Enter,
    Escape,
    PageNext,
    PagePrev,
    ToggleMode,
    Punctuation
}

public readonly struct KeyEvent
{
    public KeyEventType Type { get; init; }
    public char Char { get; init; }
    /// <summary>Multi-character text (used for punctuation).</summary>
    public string Text { get; init; }

    public static KeyEvent Letter(char c) => new() { Type = KeyEventType.Letter, Char = c, Text = "" };
    public static KeyEvent Digit(char c) => new() { Type = KeyEventType.Digit, Char = c, Text = "" };
    public static KeyEvent LockDigit(char c) => new() { Type = KeyEventType.LockDigit, Char = c, Text = "" };
    public static KeyEvent Space() => new() { Type = KeyEventType.Space, Char = '\0', Text = "" };
    public static KeyEvent Backspace() => new() { Type = KeyEventType.Backspace, Char = '\0', Text = "" };
    public static KeyEvent Enter() => new() { Type = KeyEventType.Enter, Char = '\0', Text = "" };
    public static KeyEvent Escape() => new() { Type = KeyEventType.Escape, Char = '\0', Text = "" };
    public static KeyEvent PageNext() => new() { Type = KeyEventType.PageNext, Char = '\0', Text = "" };
    public static KeyEvent PagePrev() => new() { Type = KeyEventType.PagePrev, Char = '\0', Text = "" };
    public static KeyEvent ToggleMode() => new() { Type = KeyEventType.ToggleMode, Char = '\0', Text = "" };
    public static KeyEvent Punctuation(string text) => new() { Type = KeyEventType.Punctuation, Char = '\0', Text = text };
}

public class KeyEventQueue
{
    private readonly ConcurrentQueue<KeyEvent> _queue = new();

    public void Enqueue(KeyEvent e) => _queue.Enqueue(e);
    public bool TryDequeue(out KeyEvent e) => _queue.TryDequeue(out e);
    public void Clear() { while (_queue.TryDequeue(out _)) { } }
}