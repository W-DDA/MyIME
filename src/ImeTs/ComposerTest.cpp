// ComposerTest.cpp — unit tests for the composition state machine.
#include <windows.h>
#include <cstdio>
#include <string>
#include "Composer.h"

static int g_pass = 0, g_fail = 0;

#define CHECK(cond) do { \
    if (cond) { g_pass++; } \
    else { g_fail++; std::printf("FAIL %s:%d  %s\n", __FILE__, __LINE__, #cond); } \
} while (0)

int main()
{
    // 1) Initially not composing
    CComposer c;
    CHECK(!c.IsActive());

    // 2) First letter -> Start, shows buffer
    ComposeAction a = c.OnLetter(L"n");
    CHECK(a.op == ComposeOp::Start);
    CHECK(a.text == L"n");
    CHECK(c.IsActive());

    // 3) Append -> UpdateText
    a = c.OnLetter(L"ni");
    CHECK(a.op == ComposeOp::UpdateText);
    CHECK(a.text == L"ni");
    CHECK(c.IsActive());

    // 4) Backspace until empty -> Cancel
    a = c.OnBackspace(L"n");
    CHECK(a.op == ComposeOp::UpdateText);
    a = c.OnBackspace(L"");
    CHECK(a.op == ComposeOp::Cancel);
    CHECK(!c.IsActive());

    // 5) Commit: by default commits the buffer
    c.OnLetter(L"nihao");
    a = c.OnCommit(L"nihao");
    CHECK(a.op == ComposeOp::Commit);
    CHECK(a.text == L"nihao");
    CHECK(!c.IsActive());

    // 6) Commit: when a candidate override is set, commit that candidate
    c.OnLetter(L"nihao");
    c.SetCommitOverride(L"你好");
    a = c.OnCommit(L"nihao");
    CHECK(a.op == ComposeOp::Commit);
    CHECK(a.text == L"你好");
    CHECK(!c.IsActive());

    // 7) Cancel
    c.OnLetter(L"abc");
    a = c.OnCancel();
    CHECK(a.op == ComposeOp::Cancel);
    CHECK(!c.IsActive());

    // 8) Punctuation with no composition -> plain insert
    a = c.OnPunct(L"，", L"");
    CHECK(a.op == ComposeOp::InsertPlain);
    CHECK(a.text == L"，");
    CHECK(!c.IsActive());

    // 9) Punctuation mid-composition -> commit and append the punctuation
    c.OnLetter(L"ni");
    c.SetCommitOverride(L"你");
    a = c.OnPunct(L"，", L"ni");
    CHECK(a.op == ComposeOp::Commit);
    CHECK(a.text == L"你，");
    CHECK(!c.IsActive());

    // 10) Backspace with no composition produces no action
    CComposer c2;
    a = c2.OnBackspace(L"");
    CHECK(a.op == ComposeOp::None);
    CHECK(!c2.IsActive());

    // 11) Commit/cancel with no composition: should be no-op (defensive)
    CComposer c3;
    a = c3.OnCommit(L"abc");
    CHECK(a.op == ComposeOp::None);
    a = c3.OnCancel();
    CHECK(a.op == ComposeOp::None);

    // 12) Cancel twice: second call has no composition left, no-op
    c3.OnLetter(L"ni");
    a = c3.OnCancel();
    CHECK(a.op == ComposeOp::Cancel);
    CHECK(!c3.IsActive());
    a = c3.OnCancel();
    CHECK(a.op == ComposeOp::None);

    // 13) Edge case: letter on empty buffer still starts composition (defensive, normally unreachable)
    CComposer c4;
    a = c4.OnLetter(L"");
    CHECK(a.op == ComposeOp::Start);
    CHECK(c4.IsActive());
    a = c4.OnCancel();
    CHECK(a.op == ComposeOp::Cancel);

    std::printf("组合状态机测试：通过 %d / %d\n", g_pass, g_pass + g_fail);
    return g_fail == 0 ? 0 : 1;
}
