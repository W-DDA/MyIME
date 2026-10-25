// Phase5Test.cpp — unit tests for display-attribute data and the candidate view builder (Phase 5).
#include <windows.h>
#include <msctf.h>
#include <cstdio>
#include <string>
#include <vector>
#include "DisplayAttrs.h"
#include "CandidateView.h"
#include "CandidateModel.h"
#include "ImeTs.h"

static int g_pass = 0, g_fail = 0;

#define CHECK(cond) do { \
    if (cond) { g_pass++; } \
    else { g_fail++; std::printf("FAIL %s:%d  %s\n", __FILE__, __LINE__, #cond); } \
} while (0)

int main()
{
    // 1) Display attributes: look up by GUID
    CHECK(FindDisplayAttr(GUID_TSATTR_INPUT) != nullptr);
    CHECK(FindDisplayAttr(GUID_TSATTR_TARGET_CONVERTED) != nullptr);
    GUID unknown = { 0 };
    CHECK(FindDisplayAttr(unknown) == nullptr);

    // 2) Composition style: underline is configured
    const TF_DISPLAYATTRIBUTE *inp = GetAttrInput();
    CHECK(inp->lsStyle == TF_LS_SOLID);
    CHECK(inp->bAttr == TF_ATTR_INPUT);

    // 3) Selected style: target state
    const TF_DISPLAYATTRIBUTE *tgt = GetAttrTargetConverted();
    CHECK(tgt->bAttr == TF_ATTR_TARGET_CONVERTED);

    // 4) Candidate view: empty model
    CCandidateModel m;
    SCandidateViewState v = CCandidateViewBuilder::Build(m, L"nihao");
    CHECK(v.pinyin == L"nihao");
    CHECK(v.items.empty());
    CHECK(v.selectedIndex == -1);
    CHECK(v.pageText.empty());

    // 5) Candidate view: page 1 of 10 items
    std::vector<std::wstring> c10;
    for (int i = 1; i <= 10; i++) c10.push_back(std::to_wstring(i));
    m.SetCandidates(c10, 9);
    v = CCandidateViewBuilder::Build(m, L"nihao");
    CHECK(v.items.size() == 9);
    CHECK(v.page == 1);
    CHECK(v.pageCount == 2);
    CHECK(v.pageText == L"1/2");
    CHECK(v.selectedIndex == 0);       // first item selected by default
    CHECK(v.locked.size() == 9);       // lock flags count matches item count

    // 6) After paging to page 2, view updates
    m.NextPage();
    v = CCandidateViewBuilder::Build(m, L"nihao");
    CHECK(v.page == 2);
    CHECK(v.items.size() == 1);
    CHECK(v.items[0] == L"10");
    CHECK(v.pageText == L"2/2");

    // 7) Single-page case
    std::vector<std::wstring> c3 = { L"a", L"b", L"c" };
    m.SetCandidates(c3, 9);
    v = CCandidateViewBuilder::Build(m, L"abc");
    CHECK(v.pageCount == 1);
    CHECK(v.pageText == L"1/1");
    CHECK(v.items.size() == 3);

    std::printf("Phase5 测试：通过 %d / %d\n", g_pass, g_pass + g_fail);
    return g_fail == 0 ? 0 : 1;
}
