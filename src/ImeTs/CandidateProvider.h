// CandidateProvider.h — candidate source abstraction (Phase 4).
//
// Responsibilities: map the pinyin buffer to a candidate list. Phase 6 will implement this interface by
// piping to the C# ImeCore engine; for now the builtin fallback source (BuiltinProvider) keeps the whole pipeline runnable and unit-testable.
#ifndef CANDIDATE_PROVIDER_H
#define CANDIDATE_PROVIDER_H

#include <windows.h>
#include <string>
#include <vector>

class ICandidateProvider
{
public:
    virtual ~ICandidateProvider() {}
    // returns candidates for pinyin (sorted by priority descending), empty if none
    virtual std::vector<std::wstring> GetCandidates(const std::wstring& pinyin) = 0;
};

// Candidate-window display sink: the TSF composition flow pushes show/hide state to the UI (ImeApp).
// Extracted as a separate interface so the whole drive chain "compose -> push candidates -> commit/cancel -> hide" can be verified offline with mocks.
class ICandidateWindowSink
{
public:
    virtual ~ICandidateWindowSink() {}
    // show the candidate window (items, caret coordinates, pagination info); may silently return false on failure
    virtual bool Show(int x, int y, int locked, int total, int pageIndex, int pageSize,
                      const std::wstring& pinyin, const std::vector<std::wstring>& candidates) = 0;
    // hide the candidate window
    virtual bool Hide() = 0;
};

#endif // CANDIDATE_PROVIDER_H
