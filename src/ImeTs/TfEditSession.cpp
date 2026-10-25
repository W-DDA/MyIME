// TfEditSession.cpp — compose action -> TSF edit session (Phase 3 adapter layer).
//
// Note: this layer only translates ComposeAction into TSF calls. Its runtime behavior depends on a real
// foreground context; it must be explicitly registered and enabled (MYIME_TS_PHASE3=1 + register.bat) to take effect.
// The gate is off by default, so this code compiles but does not run and does not affect system input.
#include <windows.h>
#include <msctf.h>
#include <new>
#include <cstdio>
#include <cwchar>
#include <string>
#include "TfEditSession.h"
#include "DisplayAttrs.h"
#include "ImeTs.h"

// temporary diagnostic log (troubleshooting only; remove before release): records each edit session's op and return code.
static void TsDbg(const std::wstring& msg)
{
    wchar_t dir[MAX_PATH];
    DWORD n = GetTempPathW(MAX_PATH, dir);
    if (n == 0 || n > MAX_PATH) return;
    std::wstring path = std::wstring(dir) + L"MyIME_ts_dbg.log";
    FILE* f = _wfopen(path.c_str(), L"a, ccs=UTF-8");
    if (f)
    {
        fwprintf(f, L"%ls\n", msg.c_str());
        fclose(f);
    }
}

// This machine's SDK (10.0.26100.0) msctf.h omits TF_ES_ASYNCHRONOUS (only TF_ES_SYNC is defined);
// the standard value is 0x0001, combined with TF_ES_READWRITE (0x0200) for async edit sessions. Define it manually.
#ifndef TF_ES_ASYNCHRONOUS
#define TF_ES_ASYNCHRONOUS 0x0001
#endif

// Write display attributes to the composition range: display attributes are stored via the GUID_PROP_ATTRIBUTE property,
// whose value is a VARIANT(VT_I4) holding the TfGuidAtom corresponding to the display-attribute GUID.
static HRESULT ApplyDisplayAttribute(TfEditCookie ec, ITfContext *pContext, ITfRange *pRange,
                                     REFGUID rguid)
{
    if (pContext == nullptr || pRange == nullptr)
        return E_INVALIDARG;

    ITfProperty *pProperty = nullptr;
    HRESULT hr = pContext->GetProperty(GUID_PROP_ATTRIBUTE, &pProperty);
    if (hr != S_OK || pProperty == nullptr)
        return hr;

    ITfCategoryMgr *pCatMgr = nullptr;
    hr = CoCreateInstance(CLSID_TF_CategoryMgr, nullptr, CLSCTX_INPROC_SERVER,
                          IID_ITfCategoryMgr, (void **)&pCatMgr);
    if (hr == S_OK && pCatMgr != nullptr)
    {
        TfGuidAtom atom = 0; // TF_INVALID_GUIDATOM (not defined in this mingw header)
        hr = pCatMgr->RegisterGUID(rguid, &atom);
        pCatMgr->Release();
        if (hr == S_OK && atom != 0)
        {
            VARIANT var;
            VariantInit(&var);
            var.vt = VT_I4;
            var.lVal = (LONG)atom;
            hr = pProperty->SetValue(ec, pRange, &var);
            VariantClear(&var);
        }
    }

    pProperty->Release();
    return hr;
}

CEditSession::CEditSession(ComposeOp op, const std::wstring& text,
                           ITfContext *pContext, ITfComposition **ppComposition,
                           ITfCompositionSink *pSink)
    : _refCnt(1)
    , _op(op)
    , _text(text)
    , _pContext(pContext)
    , _ppComposition(ppComposition)
    , _pSink(pSink)
{
}

CEditSession::~CEditSession()
{
}

STDMETHODIMP CEditSession::QueryInterface(REFIID riid, void **ppvObj)
{
    if (ppvObj == nullptr)
        return E_POINTER;
    if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_ITfEditSession))
    {
        *ppvObj = this;
        AddRef();
        return S_OK;
    }
    *ppvObj = nullptr;
    return E_NOINTERFACE;
}

STDMETHODIMP_(ULONG) CEditSession::AddRef()
{
    return InterlockedIncrement(&_refCnt);
}

STDMETHODIMP_(ULONG) CEditSession::Release()
{
    LONG c = InterlockedDecrement(&_refCnt);
    if (c == 0)
    {
        delete this;
        return 0;
    }
    return (ULONG)c;
}

HRESULT CEditSession::GetCaretRange(TfEditCookie ec, ITfRange **ppRange)
{
    if (ppRange == nullptr)
        return E_POINTER;
    *ppRange = nullptr;

    TF_SELECTION sel;
    ULONG c = 0;
    HRESULT hr = _pContext->GetSelection(ec, TF_DEFAULT_SELECTION, 1, &sel, &c);
    if (hr == S_OK && c >= 1)
    {
        *ppRange = sel.range;
        sel.range->AddRef();
        sel.range->Release(); // keep one reference for the caller
        return S_OK;
    }

    // fall back to the document start when there is no selection
    HRESULT hrStart = _pContext->GetStart(ec, ppRange);
    wchar_t dbg[200];
    swprintf_s(dbg, 200, L"  Caret: GetSel=%08X c=%u -> GetStart=%08X range=%p",
               (unsigned)hr, c, (unsigned)hrStart, *ppRange);
    TsDbg(dbg);
    return hrStart;
}

HRESULT CEditSession::DoStartComposition(TfEditCookie ec, ITfRange *pCaret)
{
    // StartComposition belongs to the ITfContextComposition interface
    ITfContextComposition *pCompCtx = nullptr;
    HRESULT hr = _pContext->QueryInterface(IID_ITfContextComposition, (void **)&pCompCtx);
    wchar_t dbg1[220];
    swprintf_s(dbg1, 220, L"  Start: QI=%08X CompCtx=%p caret=%p", (unsigned)hr, (void*)pCompCtx, (void*)pCaret);
    TsDbg(dbg1);
    if (hr != S_OK || pCompCtx == nullptr)
        return hr;

    // Pose E (weasel's standard approach): use ITfInsertAtSelection::InsertTextAtSelection(QUERYONLY)
    // to obtain the caret insertion-point range and pass a valid composition sink (_pSink). This is how commercial IMEs (Weasel) do it.
    ITfRange *pInsRange = nullptr;
    {
        ITfInsertAtSelection *pIns = nullptr;
        if (_pContext->QueryInterface(IID_ITfInsertAtSelection, (void **)&pIns) == S_OK && pIns != nullptr)
        {
            pIns->InsertTextAtSelection(ec, TF_IAS_QUERYONLY, nullptr, 0, &pInsRange);
            pIns->Release();
        }
    }
    if (hr == S_OK && pInsRange != nullptr)
    {
        HRESULT hrE = pCompCtx->StartComposition(ec, pInsRange, _pSink, _ppComposition);
        wchar_t dbgE[200];
        swprintf_s(dbgE, 200, L"  Start: E(InsertAtSel) StartComp=%08X sink=%p", (unsigned)hrE, (void*)_pSink);
        TsDbg(dbgE);
        if (hrE != S_OK) hr = hrE;
        pInsRange->Release();
    }

    // Pose A: directly use the passed-in caret range (diagnostic)
    if (hr != S_OK && pCaret != nullptr)
    {
        hr = pCompCtx->StartComposition(ec, pCaret, _pSink, _ppComposition);
        wchar_t dbg2[200];
        swprintf_s(dbg2, 200, L"  Start: A StartComp=%08X sink=%p", (unsigned)hr, (void*)_pSink);
        TsDbg(dbg2);
    }

    // Pose B: clone and collapse to a zero-length insertion point (StartComposition often requires a pure insertion-point range)
    if (hr != S_OK && pCaret != nullptr)
    {
        ITfRange *pZero = nullptr;
        if (pCaret->Clone(&pZero) == S_OK)
        {
            pZero->Collapse(ec, TF_ANCHOR_START);
            HRESULT hrB = pCompCtx->StartComposition(ec, pZero, _pSink, _ppComposition);
            wchar_t dbgB[200];
            swprintf_s(dbgB, 200, L"  Start: B StartComp=%08X", (unsigned)hrB);
            TsDbg(dbgB);
            pZero->Release();
            if (hrB == S_OK) hr = hrB;
        }
    }

    // Pose C: the native range at the context document start (diagnostic: distinguish a GetSelection range issue from a state/ec issue)
    if (hr != S_OK)
    {
        ITfRange *pStart = nullptr;
        if (_pContext->GetStart(ec, &pStart) == S_OK)
        {
            HRESULT hrC = pCompCtx->StartComposition(ec, pStart, _pSink, _ppComposition);
            wchar_t dbgC[200];
            swprintf_s(dbgC, 200, L"  Start: C StartComp=%08X", (unsigned)hrC);
            TsDbg(dbgC);
            pStart->Release();
            if (hrC == S_OK) hr = hrC;
        }
    }

    // Pose D: NULL range (Microsoft docs mark pCompositionRange as in_opt; diagnostic of whether the range is the problem)
    if (hr != S_OK)
    {
        ITfComposition *pCompD = nullptr;
        HRESULT hrD = pCompCtx->StartComposition(ec, nullptr, _pSink, &pCompD);
        wchar_t dbgD[200];
        swprintf_s(dbgD, 200, L"  Start: D(NULL) StartComp=%08X comp=%p", (unsigned)hrD, (void*)pCompD);
        TsDbg(dbgD);
        if (hrD == S_OK && pCompD != nullptr)
        {
            *_ppComposition = pCompD;   // return the composition to the caller
            hr = hrD;
        }
        else if (pCompD) pCompD->Release();
    }

    pCompCtx->Release();
    if (hr != S_OK)
        return hr;

    // write the display text (pinyin buffer) into the composition range and apply the "composing" underline
    ITfRange *pCompRange = nullptr;
    hr = (*_ppComposition)->GetRange(&pCompRange);
    if (hr == S_OK && pCompRange != nullptr)
    {
        pCompRange->SetText(ec, 0, _text.c_str(), (LONG)_text.length());
        ApplyDisplayAttribute(ec, _pContext, pCompRange, GUID_TSATTR_INPUT);
        pCompRange->Release();
    }
    return S_OK;
}

HRESULT CEditSession::DoUpdateText(TfEditCookie ec)
{
    if (_ppComposition == nullptr || *_ppComposition == nullptr)
        return E_FAIL;
    ITfRange *pCompRange = nullptr;
    HRESULT hr = (*_ppComposition)->GetRange(&pCompRange);
    if (hr == S_OK && pCompRange != nullptr)
    {
        pCompRange->SetText(ec, 0, _text.c_str(), (LONG)_text.length());
        ApplyDisplayAttribute(ec, _pContext, pCompRange, GUID_TSATTR_INPUT);
        pCompRange->Release();
    }
    return S_OK;
}

HRESULT CEditSession::DoCommitComposition(TfEditCookie ec)
{
    if (_ppComposition == nullptr || *_ppComposition == nullptr)
        return S_OK; // no composition object: treat as a no-op

    // first write the text to be committed, then end the composition
    ITfRange *pCompRange = nullptr;
    HRESULT hr = (*_ppComposition)->GetRange(&pCompRange);
    if (hr == S_OK && pCompRange != nullptr)
    {
        pCompRange->SetText(ec, 0, _text.c_str(), (LONG)_text.length());
        pCompRange->Release();
    }
    hr = (*_ppComposition)->EndComposition(ec);
    if (_ppComposition != nullptr)
    {
        (*_ppComposition)->Release();
        *_ppComposition = nullptr;
    }
    return hr;
}

HRESULT CEditSession::DoCancelComposition(TfEditCookie ec)
{
    if (_ppComposition == nullptr || *_ppComposition == nullptr)
        return S_OK;
    // end the composition without writing text -> equivalent to cancel (clears the composition string)
    HRESULT hr = (*_ppComposition)->EndComposition(ec);
    if (_ppComposition != nullptr)
    {
        (*_ppComposition)->Release();
        *_ppComposition = nullptr;
    }
    return hr;
}

HRESULT CEditSession::DoInsertPlain(TfEditCookie ec)
{
    // write plain text directly at the insertion point (e.g. fullwidth punctuation)
    ITfRange *pRange = nullptr;
    HRESULT hr = GetCaretRange(ec, &pRange);
    if (hr == S_OK && pRange != nullptr)
    {
        HRESULT hrSet = pRange->SetText(ec, 0, _text.c_str(), (LONG)_text.length());
        // read-back verification: did the text really land in this context document (distinguishes "written but client did not refresh" from "fake success")
        wchar_t rbuf[80] = {0}; ULONG cgot = 0;
        HRESULT hrRead = pRange->GetText(ec, 0, rbuf, 79, &cgot);
        wchar_t dbg[320];
        swprintf_s(dbg, 320, L"  Insert: caret=%08X set=%08X read=%08X n=%d rb=[%ls]",
                   (unsigned)hr, (unsigned)hrSet, (unsigned)hrRead, (int)cgot, rbuf);
        TsDbg(dbg);
        ITfContext *rctx = nullptr;
        if (pRange->GetContext(&rctx) == S_OK && rctx != nullptr)
        {
            wchar_t dbg3[160];
            swprintf_s(dbg3, 160, L"  InsertCtx=%p", (void*)rctx);
            TsDbg(dbg3);
            rctx->Release();
        }
        pRange->Release();
        return hrSet; // return SetText's actual result
    }
    wchar_t dbg[200];
    swprintf_s(dbg, 200, L"  Insert: caret-fail=%08X", (unsigned)hr);
    TsDbg(dbg);
    return hr;
}

STDMETHODIMP CEditSession::DoEditSession(TfEditCookie ec)
{
    switch (_op)
    {
        case ComposeOp::Start:
        {
            ITfRange *pCaret = nullptr;
            HRESULT hr = GetCaretRange(ec, &pCaret);
            if (hr == S_OK && pCaret != nullptr)
            {
                hr = DoStartComposition(ec, pCaret);
                pCaret->Release();
            }
            return hr;
        }
        case ComposeOp::UpdateText:
            return DoUpdateText(ec);
        case ComposeOp::Commit:
            // when no composition object exists (StartComposition failed / degraded), insert the committed text directly at the caret,
            // so that "commit" does not depend on a composition object (the candidate window keeps working).
            if (_ppComposition == nullptr || *_ppComposition == nullptr)
                return DoInsertPlain(ec);
            return DoCommitComposition(ec);
        case ComposeOp::Cancel:
            return DoCancelComposition(ec);
        case ComposeOp::InsertPlain:
            return DoInsertPlain(ec);
        default:
            return E_INVALIDARG;
    }
}

HRESULT RunComposeAction(TfClientId tid, ITfContext *pContext, const ComposeAction& action,
                         ITfComposition **ppComposition, ITfCompositionSink *pSink)
{
    if (pContext == nullptr || action.op == ComposeOp::None)
        return E_INVALIDARG;

    CEditSession *pSession = new (std::nothrow) CEditSession(action.op, action.text,
                                                              pContext, ppComposition, pSink);
    if (pSession == nullptr)
        return E_OUTOFMEMORY;

    HRESULT hrExec = S_OK;
    // use a synchronous read-write edit session: execute immediately, release the lock and notify the client to refresh (OnEndEdit) at once.
    // Async sessions queued inside the OnKeyDown callback have unreliable lock-release / client-refresh timing,
    // manifesting as SetText writing into the document but the UI not refreshing and the caret not blinking.
    // tid must be TextService's real TfClientId, not 0:
    // tid=0 makes the edit cookie granted by the system lack write permission; reads (GetSelection) pass,
    // but writes (StartComposition/SetText) return E_INVALIDARG.
    HRESULT hr = pContext->RequestEditSession(tid, pSession,
                                              TF_ES_SYNC | TF_ES_READWRITE, &hrExec);
    wchar_t msg[200];
    swprintf_s(msg, 200,
               L"RunComposeAction op=%d req=%08X exec=%08X comp=%s text=[%ls]",
               (int)action.op, (unsigned)hr, (unsigned)hrExec,
               (ppComposition && *ppComposition) ? L"YES" : L"null",
               action.text.c_str());
    TsDbg(msg);
    if (hr == S_OK)
        hr = hrExec;

    pSession->Release();
    return hr;
}

// Candidate window follows the caret: inside the edit session, use the composition range (or the current selection
// when there is no composition) GetTextExt to compute the insertion-point screen coordinates and write them back to the caller.
// This is how commercial IMEs (Weasel) position the candidate window.
class CCaretPosEditSession : public ITfEditSession
{
public:
    CCaretPosEditSession(ITfContext *ctx, ITfComposition *comp, POINT *out)
        : _ctx(ctx), _comp(comp), _out(out), _refCnt(1) {}
    virtual ~CCaretPosEditSession() {}

    STDMETHODIMP QueryInterface(REFIID riid, void **ppvObj) override
    {
        if (ppvObj == nullptr) return E_POINTER;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_ITfEditSession))
        {
            *ppvObj = this;
            AddRef();
            return S_OK;
        }
        *ppvObj = nullptr;
        return E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&_refCnt); }
    STDMETHODIMP_(ULONG) Release() override
    {
        LONG c = InterlockedDecrement(&_refCnt);
        if (c == 0) { delete this; return 0; }
        return (ULONG)c;
    }

    STDMETHODIMP DoEditSession(TfEditCookie ec) override
    {
        _out->x = _out->y = 0;
        ITfRange *pRange = nullptr;
        if (_comp != nullptr)
            _comp->GetRange(&pRange);
        if (pRange == nullptr)
        {
            TF_SELECTION sel; ULONG c = 0;
            if (_ctx->GetSelection(ec, TF_DEFAULT_SELECTION, 1, &sel, &c) == S_OK && c >= 1)
                pRange = sel.range;
        }
        if (pRange != nullptr)
        {
            pRange->Collapse(ec, TF_ANCHOR_END);
            ITfContextView *pView = nullptr;
            if (_ctx->GetActiveView(&pView) == S_OK && pView != nullptr)
            {
                RECT rc{}; BOOL fClipped = FALSE;
                if (pView->GetTextExt(ec, pRange, &rc, &fClipped) == S_OK)
                {
                    _out->x = rc.left;
                    _out->y = rc.bottom;   // candidate window shows at the bottom edge of the composition
                }
                pView->Release();
            }
            pRange->Release();
        }
        return S_OK;
    }

private:
    LONG _refCnt;
    ITfContext *_ctx;
    ITfComposition *_comp;
    POINT *_out;
};

HRESULT CalcCompositionPos(TfClientId tid, ITfContext *pContext, ITfComposition *pComp, POINT *pOut)
{
    if (pContext == nullptr || pOut == nullptr)
        return E_INVALIDARG;
    CCaretPosEditSession *pS = new (std::nothrow) CCaretPosEditSession(pContext, pComp, pOut);
    if (pS == nullptr)
        return E_OUTOFMEMORY;
    HRESULT hrExec = S_OK;
    HRESULT hr = pContext->RequestEditSession(tid, pS, TF_ES_SYNC | TF_ES_READWRITE, &hrExec);
    pS->Release();
    return (hr == S_OK) ? hrExec : hr;
}
