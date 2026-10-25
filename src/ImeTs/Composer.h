// Composer.h — composition state machine (Phase 3, pure logic, unit-testable).
//
// Responsibilities: given the buffer produced by the input state machine, decide each composition action (start / update / commit / cancel / plain insert).
// No dependency on TSF interfaces; the thin adapter that actually performs edits (TfEditSession) issues the TSF calls based on this.
//
// Note: the "commit text" currently defaults to the pinyin buffer itself (placeholder). After Phase 4/6 wires in candidates/the engine,
// the real committed candidate is injected via SetCommitOverride.
#ifndef COMPOSER_H
#define COMPOSER_H

#include <windows.h>
#include <string>

enum class ComposeOp { None, Start, UpdateText, Commit, Cancel, InsertPlain };

struct ComposeAction
{
    ComposeOp op = ComposeOp::None;
    std::wstring text; // display string for Start/Update, committed text for Commit, text for InsertPlain
};

class CComposer
{
public:
    CComposer();

    // letter input / append (buffer is the latest pinyin buffer)
    ComposeAction OnLetter(const std::wstring& buffer);
    // backspace (buffer has already had its trailing char removed by InputSession)
    ComposeAction OnBackspace(const std::wstring& buffer);
    // space / enter: commit (commits the buffer by default; a candidate can be injected via SetCommitOverride)
    ComposeAction OnCommit(const std::wstring& buffer);
    // Esc: cancel the composition
    ComposeAction OnCancel();
    // punctuation: plain insert when not composing; commit first then carry the punctuation when composing
    ComposeAction OnPunct(const std::wstring& punct, const std::wstring& buffer);

    bool IsActive() const { return _active; }
    const std::wstring& Display() const { return _display; }
    void SetCommitOverride(const std::wstring& t) { _commitOverride = t; }
    void Reset();

private:
    bool _active;
    std::wstring _display;         // text shown while composing (currently = pinyin buffer)
    std::wstring _commitOverride;  // externally injected commit text (candidate / engine)
};

#endif // COMPOSER_H
