// InputSession.h — MyIME TSF input state machine (Phase 2).
//
// Responsibilities: classify a keypress as "should the IME intercept it", and maintain the pinyin buffer and Chinese/English mode.
// Pure logic, no COM dependency; can be unit-tested independently.
//
// Note: this module only produces the "decision" (PassThrough / Eat). Whether to actually swallow the key and
// convert the buffer into committed text is performed by the caller (CTextService) once compose/commit is ready.
#ifndef INPUT_SESSION_H
#define INPUT_SESSION_H

#include <windows.h>
#include <string>

enum class ImeMode { English, Chinese };

enum class KeyAction { PassThrough, Eat };

struct KeyResult
{
    KeyAction action;          // whether this key is intercepted by the IME
    bool toggleMode = false;   // whether Chinese/English toggle is triggered
    bool startComposition = false; // whether to enter/continue composing
    std::wstring immediate;    // text to output immediately (e.g. fullwidth punctuation)
};

class CInputSession
{
public:
    CInputSession();

    /// Handle a keypress (classify by vk + modifiers, update the buffer).
    KeyResult OnKeyDown(UINT vk, bool ctrl, bool shift, bool caps);

    /// Pure classification without updating the buffer (used by OnTestKeyDown to probe whether a key is swallowed).
    KeyResult Peek(UINT vk, bool ctrl, bool shift, bool caps) const;

    void SetMode(ImeMode m) { _mode = m; }
    ImeMode Mode() const { return _mode; }
    bool IsComposing() const { return !_buffer.empty(); }
    const std::wstring& Buffer() const { return _buffer; }
    void Clear() { _buffer.clear(); }

private:
    static bool IsLetter(UINT vk);
    static bool IsDigit(UINT vk);
    // outputs fullwidth punctuation on match
    static bool MapFullwidthPunct(UINT vk, bool shift, std::wstring& out);
    // pure classification: does not modify _buffer
    KeyResult Classify(UINT vk, bool ctrl, bool shift, bool caps, bool composing) const;

    // pinyin buffer cap: defensive, prevents the buffer from growing without bound due to key-hold / abnormal input
    static const size_t kMaxBufferLen = 32;

    ImeMode _mode;
    std::wstring _buffer;
};

#endif // INPUT_SESSION_H
