// CandidateView.cpp — candidate view state implementation (Phase 5).
#include <windows.h>
#include "CandidateView.h"

SCandidateViewState CCandidateViewBuilder::Build(const CCandidateModel& model,
                                                 const std::wstring& pinyin)
{
    SCandidateViewState v;
    v.pinyin = pinyin;
    v.page = model.HasCandidates() ? model.CurrentPage() + 1 : 0;
    v.pageCount = model.PageCount();

    v.items = model.CurrentPageItems();
    v.locked.assign(v.items.size(), false); // placeholder for locked-word markers

    // first item selected by default (matches the candidate window's default-selected highlight)
    v.selectedIndex = v.items.empty() ? -1 : 0;

    // page text "x/y"
    if (v.pageCount > 0)
        v.pageText = std::to_wstring(v.page) + L"/" + std::to_wstring(v.pageCount);
    else
        v.pageText.clear();

    return v;
}
