// CandidateView.h — candidate view state (Phase 5, pure logic, unit-testable).
//
// Responsibilities: convert the candidate model into the state the candidate window needs, matching the contract of src/ImeCore/UI/CandidateWindow:
//   top-bar pinyin string, page number ("1/3"), per-page items, first item selected by default, locked-word markers.
#ifndef CANDIDATE_VIEW_H
#define CANDIDATE_VIEW_H

#include <windows.h>
#include <string>
#include <vector>
#include "CandidateModel.h"

struct SCandidateViewState
{
    std::wstring pinyin;                    // top-bar pinyin string
    std::vector<std::wstring> items;        // items on the current page (displayed in order)
    std::vector<bool> locked;               // whether each item is a locked word (🔒); placeholders are all false for now
    int page;                               // current page (1-based)
    int pageCount;                          // total page count
    int selectedIndex;                      // index of the default selected item within the current page, -1 means nothing selectable
    std::wstring pageText;                  // e.g. "1/3"
};

class CCandidateViewBuilder
{
public:
    // build view state from the candidate model + pinyin buffer
    static SCandidateViewState Build(const CCandidateModel& model,
                                     const std::wstring& pinyin);
};

#endif // CANDIDATE_VIEW_H
