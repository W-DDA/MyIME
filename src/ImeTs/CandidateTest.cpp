// CandidateTest.cpp — unit tests for the candidate data model and built-in candidate source.
#include <windows.h>
#include <cstdio>
#include <string>
#include <vector>
#include "CandidateModel.h"
#include "BuiltinProvider.h"

static int g_pass = 0, g_fail = 0;

#define CHECK(cond) do { \
    if (cond) { g_pass++; } \
    else { g_fail++; std::printf("FAIL %s:%d  %s\n", __FILE__, __LINE__, #cond); } \
} while (0)

int main()
{
    // 1) Empty model
    CCandidateModel m;
    CHECK(!m.HasCandidates());
    CHECK(m.PageCount() == 0);

    // 2) Set candidates: 10 items, 9 per page
    std::vector<std::wstring> c10;
    for (int i = 1; i <= 10; i++) c10.push_back(std::to_wstring(i));
    m.SetCandidates(c10, 9);
    CHECK(m.HasCandidates());
    CHECK(m.PageCount() == 2);
    CHECK(m.CurrentPage() == 0);

    // 3) Pick by digit (item #2)
    CHECK(m.Select(2) == L"2");
    // Out-of-range digits
    CHECK(m.Select(9) == L"9");   // item #9
    CHECK(m.Select(10) == L"");   // beyond the 9 on this page
    CHECK(m.Select(0) == L"");

    // 4) Paging: next page
    CHECK(m.NextPage());
    CHECK(m.CurrentPage() == 1);
    // Page 2 has only 1 item; digit 1 picks item #10
    CHECK(m.Select(1) == L"10");
    CHECK(m.Select(2) == L""); // out of range on page 2
    // No more next pages
    CHECK(!m.NextPage());
    // Previous page
    CHECK(m.PrevPage());
    CHECK(m.CurrentPage() == 0);
    CHECK(!m.PrevPage()); // already on first page

    // 5) Reset
    m.Reset();
    CHECK(!m.HasCandidates());
    CHECK(m.PageCount() == 0);

    // 6) Built-in candidate source
    CBuiltinProvider p;
    CHECK(p.GetCandidates(L"nihao").size() == 2);
    CHECK(p.GetCandidates(L"nihao")[0] == L"你好");
    CHECK(p.GetCandidates(L"wo")[0] == L"我");
    CHECK(p.GetCandidates(L"beijing")[1] == L"背景");
    CHECK(p.GetCandidates(L"xyznotfound").empty());
    CHECK(p.GetCandidates(L"").empty());

    // 7) After picking, All() exposes the full list
    std::vector<std::wstring> c3 = { L"a", L"b", L"c" };
    m.SetCandidates(c3, 9);
    CHECK(m.PageCount() == 1);
    CHECK(m.Select(3) == L"c");
    CHECK(m.All().size() == 3);

    std::printf("候选测试：通过 %d / %d\n", g_pass, g_pass + g_fail);
    return g_fail == 0 ? 0 : 1;
}
