// CandidateModel.cpp — candidate data model implementation (Phase 4).
#include <windows.h>
#include "CandidateModel.h"

CCandidateModel::CCandidateModel()
    : _pageSize(9)
    , _page(0)
    , _selected(-1)
{
}

void CCandidateModel::SetCandidates(const std::vector<std::wstring>& cands, int pageSize)
{
    _all = cands;
    _pageSize = (pageSize > 0) ? pageSize : 9;
    _page = 0;
    _selected = -1;
}

int CCandidateModel::IndexOf(int pageIndex) const
{
    int idx = _page * _pageSize + pageIndex;
    if (idx < 0 || idx >= (int)_all.size())
        return -1;
    return idx;
}

std::vector<std::wstring> CCandidateModel::CurrentPageItems() const
{
    std::vector<std::wstring> items;
    if (_all.empty())
        return items;
    int start = _page * _pageSize;
    int end = start + _pageSize;
    if (end > (int)_all.size())
        end = (int)_all.size();
    for (int i = start; i < end; i++)
        items.push_back(_all[i]);
    return items;
}

int CCandidateModel::PageCount() const
{
    if (_all.empty())
        return 0;
    return ((int)_all.size() + _pageSize - 1) / _pageSize;
}

std::wstring CCandidateModel::Select(int i)
{
    if (i < 1 || i > _pageSize)
        return L"";
    int idx = IndexOf(i - 1);
    if (idx < 0)
        return L"";
    _selected = idx;
    return _all[idx];
}

bool CCandidateModel::NextPage()
{
    if (_all.empty())
        return false;
    if (_page + 1 >= PageCount())
        return false;
    _page++;
    _selected = -1;
    return true;
}

bool CCandidateModel::PrevPage()
{
    if (_all.empty() || _page <= 0)
        return false;
    _page--;
    _selected = -1;
    return true;
}

void CCandidateModel::Reset()
{
    _all.clear();
    _page = 0;
    _selected = -1;
}
