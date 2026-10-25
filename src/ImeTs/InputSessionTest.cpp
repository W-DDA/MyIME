// InputSessionTest.cpp — unit tests for the input state machine.
// Standalone console program; exits non-zero on any failed assertion.
#include <windows.h>
#include <cstdio>
#include <string>
#include "InputSession.h"

static int g_pass = 0, g_fail = 0;

#define CHECK(cond) do { \
    if (cond) { g_pass++; } \
    else { g_fail++; std::printf("FAIL %s:%d  %s\n", __FILE__, __LINE__, #cond); } \
} while (0)

int main()
{
    CInputSession s; // defaults to Chinese mode

    // 1) English mode: pass everything through
    s.SetMode(ImeMode::English);
    CHECK(s.OnKeyDown('A', false, false, false).action == KeyAction::PassThrough);
    CHECK(s.OnKeyDown('Z', false, false, false).action == KeyAction::PassThrough);
    CHECK(s.OnKeyDown(VK_SPACE, false, false, false).action == KeyAction::PassThrough);
    CHECK(!s.IsComposing());

    // 2) Chinese mode, not composing: a letter starts composition (swallow key + buffer)
    s.SetMode(ImeMode::Chinese);
    s.Clear();
    KeyResult r = s.OnKeyDown('A', false, false, false); // 'a'
    CHECK(r.action == KeyAction::Eat);
    CHECK(r.startComposition);
    CHECK(s.IsComposing());
    CHECK(s.Buffer() == L"a");
    s.OnKeyDown('B', false, false, false); // append 'b'
    CHECK(s.Buffer() == L"ab");

    // 3) While composing, space / enter / backspace / Esc are swallowed
    CHECK(s.OnKeyDown(VK_SPACE, false, false, false).action == KeyAction::Eat);
    CHECK(s.OnKeyDown(VK_RETURN, false, false, false).action == KeyAction::Eat);
    CHECK(s.OnKeyDown(VK_BACK, false, false, false).action == KeyAction::Eat);
    CHECK(s.OnKeyDown(VK_ESCAPE, false, false, false).action == KeyAction::Eat);

    // 4) With no composition, space / digits pass through
    s.Clear();
    CHECK(!s.IsComposing());
    CHECK(s.OnKeyDown(VK_SPACE, false, false, false).action == KeyAction::PassThrough);
    CHECK(s.OnKeyDown('5', false, false, false).action == KeyAction::PassThrough);

    // 5) Digits are swallowed while composing (to pick a candidate)
    s.OnKeyDown('A', false, false, false);
    CHECK(s.IsComposing());
    CHECK(s.OnKeyDown('1', false, false, false).action == KeyAction::Eat);

    // 6) Punctuation with no composition -> emit fullwidth punctuation immediately
    s.Clear();
    std::wstring punct;
    KeyResult pr = s.OnKeyDown(VK_OEM_COMMA, false, false, false); // ','
    CHECK(pr.action == KeyAction::Eat);
    CHECK(pr.immediate == L"，");
    pr = s.OnKeyDown(VK_OEM_2, false, false, false); // '/'
    CHECK(pr.immediate == L"、");

    // 7) Ctrl+Space toggles Chinese/English
    KeyResult tr = s.OnKeyDown(VK_SPACE, true, false, false);
    CHECK(tr.toggleMode);
    CHECK(tr.action == KeyAction::Eat);

    // 8) Paging keys: swallowed while composing, pass through when not
    s.Clear();
    CHECK(s.OnKeyDown(VK_NEXT, false, false, false).action == KeyAction::PassThrough);
    s.OnKeyDown('A', false, false, false);
    CHECK(s.OnKeyDown(VK_NEXT, false, false, false).action == KeyAction::Eat);

    // 9) Pinyin buffer cap: beyond kMaxBufferLen(32) new letters are ignored (defensive against long holds / garbage input)
    CInputSession sMax;
    int pushed = 0;
    while (sMax.Buffer().size() < 32 && pushed < 40)
    {
        sMax.OnKeyDown((UINT)('A' + (pushed % 26)), false, false, false);
        pushed++;
    }
    CHECK(sMax.Buffer().size() == 32);          // cap reached
    // One more letter: should be ignored, buffer no longer grows
    sMax.OnKeyDown('Z', false, false, false);
    CHECK(sMax.Buffer().size() == 32);          // still 32, no unbounded growth

    std::printf("输入状态机测试：通过 %d / %d\n", g_pass, g_pass + g_fail);
    return g_fail == 0 ? 0 : 1;
}
