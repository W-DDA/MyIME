// InputSession.cpp — input state machine implementation (Phase 2).
#include <windows.h>
#include "InputSession.h"

CInputSession::CInputSession()
    : _mode(ImeMode::Chinese)
{
}

bool CInputSession::IsLetter(UINT vk)
{
    return vk >= 'A' && vk <= 'Z';
}

bool CInputSession::IsDigit(UINT vk)
{
    return vk >= '0' && vk <= '9';
}

bool CInputSession::MapFullwidthPunct(UINT vk, bool shift, std::wstring& out)
{
    // without Shift
    switch (vk)
    {
        case VK_OEM_COMMA:  out = L"，"; return true;   // comma key
        case VK_OEM_PERIOD: out = L"。"; return true;   // period key
        case VK_OEM_1:      out = L"；"; return true;   // semicolon key
        case VK_OEM_7:      out = L"'";  return true;   // apostrophe key
        case VK_OEM_2:      out = L"、"; return true;   // slash key
        case VK_OEM_4:      out = L"【"; return true;   // left bracket key
        case VK_OEM_6:      out = L"】"; return true;   // right bracket key
        case VK_OEM_5:      out = L"、"; return true;   // backslash key
        case VK_OEM_3:      out = L"·";  return true;   // grave-accent key
        default: break;
    }
    // Shift
    if (shift)
    {
        switch (vk)
        {
            case '1':  out = L"！"; return true;   // exclamation key
            case '4':  out = L"￥"; return true;   // dollar key
            case '6':  out = L"……"; return true;  // caret key
            case '9':  out = L"（"; return true;   // left paren key
            case '0':  out = L"）"; return true;   // right paren key
            case VK_OEM_MINUS: out = L"——"; return true; // underscore key
            case VK_OEM_PLUS:  out = L"＋"; return true;  // plus key
            case VK_OEM_1:     out = L"："; return true;  // colon key
            case VK_OEM_7:     out = L"\""; return true;  // quote key
            case VK_OEM_COMMA: out = L"《"; return true;  // less-than key
            case VK_OEM_PERIOD:out = L"》"; return true;  // greater-than key
            case VK_OEM_2:     out = L"？"; return true;  // question-mark key
            default: break;
        }
    }
    return false;
}

KeyResult CInputSession::Classify(UINT vk, bool ctrl, bool shift, bool caps,
                                  bool composing) const
{
    // Chinese/English toggle: Ctrl+Space (common IME convention)
    if (ctrl && vk == VK_SPACE)
    {
        KeyResult r;
        r.action = KeyAction::Eat;
        r.toggleMode = true;
        return r;
    }

    // English mode: do not intercept any key
    if (_mode == ImeMode::English)
    {
        KeyResult r;
        r.action = KeyAction::PassThrough;
        return r;
    }

    // Chinese mode, letter while not composing: start composing
    if (IsLetter(vk))
    {
        KeyResult r;
        r.action = KeyAction::Eat;
        r.startComposition = true;
        return r;
    }

    // punctuation: commit fullwidth punctuation directly when not composing; hand off to composition when composing
    std::wstring punct;
    if (MapFullwidthPunct(vk, shift, punct))
    {
        KeyResult r;
        r.action = KeyAction::Eat;
        r.immediate = punct;
        return r;
    }

    // digits: used to pick a candidate while composing (swallowed); passed through when not composing
    if (IsDigit(vk))
    {
        KeyResult r;
        r.action = composing ? KeyAction::Eat : KeyAction::PassThrough;
        return r;
    }

    // space / enter / backspace / Esc / page keys: swallowed while composing
    switch (vk)
    {
        case VK_SPACE:
        case VK_RETURN:
        case VK_BACK:
        case VK_ESCAPE:
        case VK_NEXT:   // PgDn
        case VK_PRIOR:  // PgUp
        case VK_OEM_PLUS:   // '+'
        case VK_ADD:
        case VK_OEM_MINUS:  // '-'
        case VK_SUBTRACT:
        {
            KeyResult r;
            r.action = composing ? KeyAction::Eat : KeyAction::PassThrough;
            return r;
        }
        default:
            break;
    }

    KeyResult r;
    r.action = KeyAction::PassThrough;
    return r;
}

KeyResult CInputSession::Peek(UINT vk, bool ctrl, bool shift, bool caps) const
{
    return Classify(vk, ctrl, shift, caps, IsComposing());
}

KeyResult CInputSession::OnKeyDown(UINT vk, bool ctrl, bool shift, bool caps)
{
    bool composing = IsComposing();
    KeyResult r = Classify(vk, ctrl, shift, caps, composing);

    if (r.toggleMode)
        _buffer.clear();

    // letter: append to the buffer (capped, prevents unbounded growth from key-hold / abnormal input)
    if (r.startComposition)
    {
        if (_buffer.size() >= kMaxBufferLen)
            return r; // cap reached: ignore the new letter (still Eat, to avoid half-width letters leaking into the text)
        char c = (char)('a' + (vk - 'A'));
        _buffer.push_back((wchar_t)c);
        return r;
    }

    // backspace: remove the last character
    if (vk == VK_BACK && composing && !_buffer.empty())
        _buffer.pop_back();

    return r;
}
