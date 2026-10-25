// BuiltinProvider.cpp — builtin fallback candidate source implementation (Phase 4).
#include <windows.h>
#include <algorithm>
#include "BuiltinProvider.h"

CBuiltinProvider::CBuiltinProvider()
{
}

std::vector<std::wstring> CBuiltinProvider::GetCandidates(const std::wstring& pinyin)
{
    if (pinyin.empty())
        return std::vector<std::wstring>(); // empty buffer yields no candidates

    // For demo: a few common words. Replaced by the full lexicon once the Phase 6 engine is wired in.
    static const struct { const wchar_t *py; const wchar_t *cands; } kMap[] = {
        { L"wo",   L"我|握|卧" },
        { L"ni",   L"你|妮|尼" },
        { L"ta",   L"他|她|它" },
        { L"nihao",L"你好|你号" },
        { L"de",   L"的|得|地" },
        { L"shi",  L"是|使|实|十" },
        { L"bu",   L"不|部|步" },
        { L"zhongguo", L"中国|中国红" },
        { L"beijing",  L"北京|背景" },
        { L"ren",  L"人|任|认" },
        { L"hao",  L"好|号|豪" },
        { L"xue",  L"学|雪|血" },
    };

    std::vector<std::wstring> out;
    // First collect words whose pinyin fully matches (exact hit), then words whose pinyin is a prefix (candidates shown as you type).
    // Exact matches come first (typing nihao should put its exact-match word first); prefix hits are sorted by pinyin length ascending, shorter syllables first.
    std::vector<std::pair<std::wstring, size_t>> prefixHits; // (candidate word, pinyin length)
    for (const auto& e : kMap)
    {
        size_t eplen = wcslen(e.py);
        bool isPrefix = (wcscmp(e.py, pinyin.c_str()) == 0); // exact hit: also treated as a full candidate
        if (!isPrefix && eplen > pinyin.size()
            && wcsncmp(e.py, pinyin.c_str(), pinyin.size()) == 0)
            isPrefix = true;                // prefix hit: pinyin is a prefix of e.py

        if (!isPrefix)
            continue;

        // split candidates
        const wchar_t *p = e.cands;
        const wchar_t *start = p;
        while (*p)
        {
            if (*p == L'|')
            {
                prefixHits.push_back({ std::wstring(start, p), eplen });
                start = p + 1;
            }
            p++;
        }
        if (p != start)
            prefixHits.push_back({ std::wstring(start, p), eplen });
    }

    // Stable sort: by pinyin length ascending (exact-match words first); equal length keeps original order
    std::stable_sort(prefixHits.begin(), prefixHits.end(),
        [](const std::pair<std::wstring, size_t>& a, const std::pair<std::wstring, size_t>& b)
        { return a.second < b.second; });

    for (const auto& h : prefixHits)
        out.push_back(h.first);
    return out;
}
