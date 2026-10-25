// Composer.cpp — composition state machine implementation (Phase 3).
#include <windows.h>
#include "Composer.h"

CComposer::CComposer()
    : _active(false)
{
}

ComposeAction CComposer::OnLetter(const std::wstring& buffer)
{
    ComposeAction a;
    if (!_active)
    {
        _active = true;
        _display = buffer;
        a.op = ComposeOp::Start;
        a.text = buffer;
    }
    else
    {
        _display = buffer;
        a.op = ComposeOp::UpdateText;
        a.text = buffer;
    }
    return a;
}

ComposeAction CComposer::OnBackspace(const std::wstring& buffer)
{
    ComposeAction a;
    if (!_active)
        return a; // no composition should be active here

    _display = buffer;
    if (buffer.empty())
    {
        // buffer cleared -> cancel composition
        Reset();
        a.op = ComposeOp::Cancel;
        a.text = L"";
    }
    else
    {
        a.op = ComposeOp::UpdateText;
        a.text = buffer;
    }
    return a;
}

ComposeAction CComposer::OnCommit(const std::wstring& buffer)
{
    ComposeAction a;
    if (!_active)
        return a;

    std::wstring commit = _commitOverride.empty() ? buffer : _commitOverride;
    Reset();
    a.op = ComposeOp::Commit;
    a.text = commit;
    return a;
}

ComposeAction CComposer::OnCancel()
{
    ComposeAction a;
    if (!_active)
        return a; // no composition to cancel (defensive: callers should not invoke this while idle)
    Reset();
    a.op = ComposeOp::Cancel;
    a.text = L"";
    return a;
}

ComposeAction CComposer::OnPunct(const std::wstring& punct, const std::wstring& buffer)
{
    ComposeAction a;
    if (_active)
    {
        // punctuation while composing: commit the current composition first, then carry the punctuation
        std::wstring commit = _commitOverride.empty() ? buffer : _commitOverride;
        Reset();
        a.op = ComposeOp::Commit;
        a.text = commit + punct;
    }
    else
    {
        a.op = ComposeOp::InsertPlain;
        a.text = punct;
    }
    return a;
}

void CComposer::Reset()
{
    _active = false;
    _display.clear();
    _commitOverride.clear();
}
