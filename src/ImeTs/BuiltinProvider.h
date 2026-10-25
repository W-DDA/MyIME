// BuiltinProvider.h — builtin fallback candidate source (Phase 4).
//
// Only a few common words are built in, to demo/test the candidate pipeline before the real engine is wired in.
// Real candidates come from the Phase 6 ImeCore engine (wired in via ICandidateProvider).
#ifndef BUILTIN_PROVIDER_H
#define BUILTIN_PROVIDER_H

#include "CandidateProvider.h"

class CBuiltinProvider : public ICandidateProvider
{
public:
    CBuiltinProvider();
    std::vector<std::wstring> GetCandidates(const std::wstring& pinyin) override;
};

#endif // BUILTIN_PROVIDER_H
