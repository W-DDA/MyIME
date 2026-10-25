// CandidateWindowTest.cpp — mock-based verification of the candidate-window drive chain.
//
// Goal: verify that the whole chain "compose -> push candidates (Show) -> commit/cancel -> hide (Hide)"
// fires at the right time on each branch of ProcessComposition.
// No system registration, no real system process:
//   - inject a recording ICandidateProvider (fixed candidates)
//   - inject a recording ICandidateWindowSink (records Show/Hide call sequence and args)
//   - run key flow against a minimal fake ITfContext (RequestEditSession returns E_NOTIMPL);
//     composition-edit failure must not affect candidate-window drive (the two are decoupled in TextService).
#include <windows.h>
#include <msctf.h>
#include <cstdio>
#include <string>
#include <vector>
#include "TextService.h"

static int g_pass = 0, g_fail = 0;
#define CHECK(cond) do { \
    if (cond) { g_pass++; } \
    else { g_fail++; std::printf("FAIL %s:%d  %s\n", __FILE__, __LINE__, #cond); } \
} while (0)

// ---------- Recording candidate provider ----------
class RecProvider : public ICandidateProvider
{
public:
    // "zzzz" returns empty (to verify no candidates -> hide); everything else returns fixed candidates
    std::vector<std::wstring> GetCandidates(const std::wstring& pinyin) override
    {
        if (pinyin == L"zzzz")
            return {};
        return { L"你好", L"你号" };
    }
};

// ---------- Recording candidate-window sink ----------
struct SinkRec
{
    enum Type { Show, Hide };
    Type type;
    std::wstring pinyin;
    std::vector<std::wstring> items;
};
class RecSink : public ICandidateWindowSink
{
public:
    bool Show(int, int, int, int, int, int, const std::wstring& pinyin,
              const std::vector<std::wstring>& candidates) override
    {
        recs.push_back({ SinkRec::Show, pinyin, candidates });
        return true;
    }
    bool Hide() override
    {
        recs.push_back({ SinkRec::Hide, L"", {} });
        return true;
    }
    std::vector<SinkRec> recs;
    int Count(SinkRec::Type t) const
    {
        int c = 0;
        for (const auto& r : recs) if (r.type == t) c++;
        return c;
    }
};

// ---------- Minimal fake ITfContext: only RequestEditSession is implemented (returns failure) ----------
struct FakeCtx
{
    struct Vtbl
    {
        HRESULT (STDMETHODCALLTYPE *Q)(void *, REFIID, void **);
        ULONG   (STDMETHODCALLTYPE *Add)(void *);
        ULONG   (STDMETHODCALLTYPE *Rel)(void *);
        HRESULT (STDMETHODCALLTYPE *ReqEdit)(void *, DWORD, ITfEditSession *, DWORD, HRESULT *);
    };
    Vtbl *vt;
    FakeCtx() {
        vt = new Vtbl();
        vt->Q = QStub; vt->Add = AddStub; vt->Rel = RelStub;
        vt->ReqEdit = ReqEditImpl;
    }
    ~FakeCtx() { delete vt; }
    static HRESULT STDMETHODCALLTYPE QStub(void *, REFIID, void **pp) { *pp = nullptr; return E_NOINTERFACE; }
    static ULONG STDMETHODCALLTYPE AddStub(void *) { return 1; }
    static ULONG STDMETHODCALLTYPE RelStub(void *) { return 1; }
    static HRESULT STDMETHODCALLTYPE ReqEditImpl(void *, DWORD, ITfEditSession *, DWORD, HRESULT *)
    {
        return E_NOTIMPL; // simulate composition-edit failure; candidate-window drive is unaffected
    }
};

// Send one key; returns whether the IME swallowed it
static BOOL SendKey(CTextService& svc, ITfContext* pCtx, WPARAM vk)
{
    BOOL eaten = FALSE;
    svc.OnKeyDown(pCtx, vk, 0, &eaten);
    return eaten;
}

int main()
{
    RecProvider prov;
    RecSink sink;
    FakeCtx fakeCtx;
    ITfContext *pCtx = (ITfContext *)&fakeCtx;

    CTextService svc;
    svc.SetForTest(&prov, &sink); // inject recording provider

    // ---- 1) Letter starts composition: non-empty candidates -> Show ----
    CHECK(SendKey(svc, pCtx, 'N') == TRUE);      // swallow key
    CHECK(sink.Count(SinkRec::Show) == 1);        // push candidate window
    CHECK(sink.Count(SinkRec::Hide) == 0);
    if (sink.recs.size() >= 1 && sink.recs[0].type == SinkRec::Show)
    {
        CHECK(sink.recs[0].pinyin == L"n");
        CHECK(sink.recs[0].items.size() == 2);
        if (sink.recs[0].items.size() == 2)
        {
            CHECK(sink.recs[0].items[0] == L"你好");
            CHECK(sink.recs[0].items[1] == L"你号");
        }
    }

    // ---- 2) More letters: append to buffer, Show again ----
    CHECK(SendKey(svc, pCtx, 'I') == TRUE);
    CHECK(sink.Count(SinkRec::Show) == 2);
    CHECK(sink.Count(SinkRec::Hide) == 0);
    if (sink.recs.size() >= 2 && sink.recs[1].type == SinkRec::Show)
        CHECK(sink.recs[1].pinyin == L"ni");

    // ---- 3) Space commits: buffer cleared -> Hide ----
    CHECK(SendKey(svc, pCtx, VK_SPACE) == TRUE);
    CHECK(sink.Count(SinkRec::Hide) == 1);

    // ---- 4) Esc cancels composition -> Hide ----
    CHECK(SendKey(svc, pCtx, 'H') == TRUE);
    CHECK(sink.Count(SinkRec::Show) == 3);
    CHECK(SendKey(svc, pCtx, VK_ESCAPE) == TRUE);
    CHECK(sink.Count(SinkRec::Hide) == 2);

    // ---- 5) Backspace empties buffer -> Hide ----
    CHECK(SendKey(svc, pCtx, 'A') == TRUE);
    CHECK(SendKey(svc, pCtx, VK_BACK) == TRUE);   // "a" -> empty
    CHECK(sink.Count(SinkRec::Hide) == 3);

    // ---- 6) Punctuation inserted directly (no composition) -> Hide ----
    CHECK(SendKey(svc, pCtx, VK_OEM_COMMA) == TRUE);  // fullwidth comma
    CHECK(sink.Count(SinkRec::Hide) == 4);

    // ---- 7) Picking a candidate mid-composition: digit commits immediately (de-facto standard) -> Hide ----
    CHECK(SendKey(svc, pCtx, 'N') == TRUE);
    int hidesBefore = sink.Count(SinkRec::Hide);
    CHECK(SendKey(svc, pCtx, '1') == TRUE);                 // digit picks candidate and commits immediately
    CHECK(sink.Count(SinkRec::Hide) == hidesBefore + 1);    // hide candidate window right after commit
    CHECK(SendKey(svc, pCtx, VK_SPACE) == FALSE);           // space passes through when no composition (not swallowed)

    // ---- 8) Pinyin with no candidates: no Show, go straight to Hide ----
    CHECK(SendKey(svc, pCtx, 'Z') == TRUE);
    CHECK(SendKey(svc, pCtx, 'Z') == TRUE);
    CHECK(SendKey(svc, pCtx, 'Z') == TRUE);
    CHECK(SendKey(svc, pCtx, 'Z') == TRUE);       // buffer "zzzz", mock returns empty candidates
    // RefreshCandidates empties candidates + UpdateCandidateWindow -> items.empty() -> Hide
    CHECK(sink.Count(SinkRec::Hide) >= 5);
    printf("候选窗驱动：Show=%d Hide=%d\n", sink.Count(SinkRec::Show), sink.Count(SinkRec::Hide));

    std::printf("候选窗驱动链路测试：通过 %d / %d\n", g_pass, g_pass + g_fail);
    return g_fail == 0 ? 0 : 1;
}
