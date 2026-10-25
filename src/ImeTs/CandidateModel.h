// CandidateModel.h — candidate data model (Phase 4, pure logic, unit-testable).
//
// Responsibilities: manage the candidate list for the current pinyin, pagination, current page, and number-key selection.
// No dependency on TSF / COM; display and commit are consumed by the upper layer (composer / candidate window).
#ifndef CANDIDATE_MODEL_H
#define CANDIDATE_MODEL_H

#include <windows.h>
#include <string>
#include <vector>

class CCandidateModel
{
public:
    CCandidateModel();

    // set the candidate list and page size (pagination)
    void SetCandidates(const std::vector<std::wstring>& cands, int pageSize);
    bool HasCandidates() const { return !_all.empty(); }

    int PageCount() const;
    int CurrentPage() const { return _page; }
    int PageSize() const { return _pageSize; }
    const std::vector<std::wstring>& All() const { return _all; }
    // items on the current page (for the candidate window to display)
    std::vector<std::wstring> CurrentPageItems() const;

    // the i-th item on the current page (i is number key 1..pageSize); returns the picked candidate, or an empty string if out of range
    std::wstring Select(int i);
    bool NextPage();
    bool PrevPage();
    void Reset();

private:
    int IndexOf(int pageIndex) const; // pageIndex is a 0-based in-page offset -> _all index
    std::vector<std::wstring> _all;
    int _pageSize;
    int _page;     // 0-based
    int _selected; // selected index into _all, -1 means none
};

#endif // CANDIDATE_MODEL_H
