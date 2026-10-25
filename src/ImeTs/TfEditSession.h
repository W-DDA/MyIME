// TfEditSession.h — translates compose actions into TSF edit sessions (Phase 3 adapter layer).
#ifndef TF_EDIT_SESSION_H
#define TF_EDIT_SESSION_H

#include <windows.h>
#include <msctf.h>
#include "Composer.h"

// Execute one compose edit action (Start/Update/Commit/Cancel/InsertPlain) on an ITfContext.
// Runs synchronously through ITfContext::RequestEditSession; the edit happens inside DoEditSession.
// ppComposition is the service's slot for the composition object: created and written back on Start, reused on Update/Commit/Cancel.
class CEditSession : public ITfEditSession
{
public:
    CEditSession(ComposeOp op, const std::wstring& text,
                 ITfContext *pContext, ITfComposition **ppComposition,
                 ITfCompositionSink *pSink);
    virtual ~CEditSession();

    // IUnknown
    STDMETHODIMP QueryInterface(REFIID riid, void **ppvObj) override;
    STDMETHODIMP_(ULONG) AddRef() override;
    STDMETHODIMP_(ULONG) Release() override;

    // ITfEditSession
    STDMETHODIMP DoEditSession(TfEditCookie ec) override;

private:
    HRESULT DoStartComposition(TfEditCookie ec, ITfRange *pCaret);
    HRESULT DoUpdateText(TfEditCookie ec);
    HRESULT DoCommitComposition(TfEditCookie ec);
    HRESULT DoCancelComposition(TfEditCookie ec);
    HRESULT DoInsertPlain(TfEditCookie ec);

    // get the insertion-point range (start of the current selection)
    HRESULT GetCaretRange(TfEditCookie ec, ITfRange **ppRange);

    LONG _refCnt;
    ComposeOp _op;
    std::wstring _text;
    ITfContext *_pContext;      // weak reference
    ITfComposition **_ppComposition; // the service's slot for the composition object
    ITfCompositionSink *_pSink;  // composition-end callback sink (weak reference)
};

// convenience entry: synchronously run one compose action on a context.
// tid must be a valid TfClientId owned by TextService (otherwise the edit cookie has no write permission,
// causing StartComposition to fail with E_INVALIDARG).
HRESULT RunComposeAction(TfClientId tid, ITfContext *pContext, const ComposeAction& action,
                         ITfComposition **ppComposition, ITfCompositionSink *pSink);

// compute the screen coordinates of the composition (or caret) insertion point, used to follow the caret.
// pComp may be null: with no composition it falls back to the current selection.
HRESULT CalcCompositionPos(TfClientId tid, ITfContext *pContext, ITfComposition *pComp, POINT *pOut);

#endif // TF_EDIT_SESSION_H
