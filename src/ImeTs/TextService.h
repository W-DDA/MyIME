// TextService.h — MyIME TSF text service class declaration.
#ifndef TEXT_SERVICE_H
#define TEXT_SERVICE_H

#include <windows.h>
#include <msctf.h>
#include "InputSession.h"
#include "Composer.h"
#include "CandidateModel.h"
#include "PipeClient.h"

// gate for enabling "real keypress interception":
// Phase 2 defaults to off (still passes all keys through, safe). Turn it on once compose/commit (Phase 3) is ready.
#ifndef MYIME_TS_PHASE3
#define MYIME_TS_PHASE3 1
#endif

// MyIME TSF text service: Phase 1 skeleton.
// Implements ITfTextInputProcessor + ITfThreadMgrEventSink + ITfKeyEventSink.
// At this stage it swallows no keys and does no compose/commit (skeleton); later iterations wire in the ImeCore engine here.
class CTextService : public ITfTextInputProcessor,
                     public ITfThreadMgrEventSink,
                     public ITfKeyEventSink,
                     public ITfCompositionSink
{
public:
    CTextService();
    ~CTextService();

    // IUnknown
    STDMETHODIMP QueryInterface(REFIID riid, void **ppvObj) override;
    STDMETHODIMP_(ULONG) AddRef() override;
    STDMETHODIMP_(ULONG) Release() override;

    // ITfTextInputProcessor
    STDMETHODIMP Activate(ITfThreadMgr *pThreadMgr, TfClientId tid) override;
    STDMETHODIMP Deactivate() override;

    // ITfThreadMgrEventSink
    STDMETHODIMP OnInitDocumentMgr(ITfDocumentMgr *pDocMgr) override;
    STDMETHODIMP OnUninitDocumentMgr(ITfDocumentMgr *pDocMgr) override;
    STDMETHODIMP OnSetFocus(ITfDocumentMgr *pDocMgrFocus,
                            ITfDocumentMgr *pDocMgrPrevFocus) override;
    STDMETHODIMP OnPushContext(ITfContext *pContext) override;
    STDMETHODIMP OnPopContext(ITfContext *pContext) override;

    // ITfKeyEventSink
    STDMETHODIMP OnSetFocus(BOOL fForeground) override;
    STDMETHODIMP OnTestKeyDown(ITfContext *pContext, WPARAM wParam,
                               LPARAM lParam, BOOL *pfEaten) override;
    STDMETHODIMP OnKeyDown(ITfContext *pContext, WPARAM wParam,
                           LPARAM lParam, BOOL *pfEaten) override;
    STDMETHODIMP OnTestKeyUp(ITfContext *pContext, WPARAM wParam,
                             LPARAM lParam, BOOL *pfEaten) override;
    STDMETHODIMP OnKeyUp(ITfContext *pContext, WPARAM wParam,
                         LPARAM lParam, BOOL *pfEaten) override;

    // ITfCompositionSink
    STDMETHODIMP OnCompositionTerminated(TfEditCookie ecWrite, ITfComposition *pComposition) override;
    STDMETHODIMP OnPreservedKey(ITfContext *pContext, REFGUID rguid,
                                BOOL *pfEaten) override;

    // test-only: replace the candidate source and candidate-window sink (both default to the real pipe implementation)
    void SetForTest(ICandidateProvider *candSrc, ICandidateWindowSink *winSink)
    {
        if (candSrc != nullptr) _candSrc = candSrc;
        if (winSink != nullptr) _winSink = winSink;
    }

private:
    // clean up thread-manager-related sinks
    void UninitSinks();

    // input state machine
    CInputSession _session;
    // composition state machine
    CComposer _composer;
    // current composition object (created by Start, released by Commit/Cancel)
    ITfComposition *_pComposition;
    // candidate data model + candidate source (pipes to the ImeCore engine, falls back to builtin on failure)
    CCandidateModel _cands;
    CPipeProvider _provider;
    // candidate source / candidate-window sink (injectable; defaults to the real _provider; replaceable in tests)
    ICandidateProvider *_candSrc;
    ICandidateWindowSink *_winSink;
    // screen coordinates of the composition / caret insertion point (candidate window follows the caret; updated by GetTextExt inside the edit session)
    POINT _candPos{0, 0};
    // last known good position (used as fallback: restore it when CalcCompositionPos returns (0,0), to keep the candidate window from jumping to the top-left corner)
    POINT _lastGoodPos{0, 0};
    // whether a valid position has ever been obtained (fallback: avoids the candidate window jumping to the top-left when the caret coordinate cannot be read on first typing)
    bool _candPosValid = false;

    // hand the key to the state machine to decide whether the IME should intercept it (Phase 2 passes through by default)
    bool ShouldEatKey(UINT vk, BOOL *pfEaten);
    // Phase 3: produce a compose action from the key and state machine, then execute the edit session
    void ProcessComposition(UINT vk, ITfContext *pContext);
    // Phase 4: refresh candidates from the current pinyin buffer, and set the default candidate as the commit text
    void RefreshCandidates();
    // Phase 5: push the current candidates + caret coordinates to the ImeApp engine to show the candidate window (hide if the buffer is empty)
    void UpdateCandidateWindow(ITfContext *pContext);

    LONG _refCnt;
    ITfThreadMgr *_pThreadMgr;   // weak reference, no AddRef
    TfClientId _tid;
    DWORD _dwThreadMgrSinkCookie;
    DWORD _dwKeyEventSinkCookie;
    bool _threadMgrSinkAdvised;
    bool _keySinkAdvised;
};

// entry that creates a text-service instance (called by the class factory)
HRESULT CreateTextService(IUnknown *pUnkOuter, REFIID riid, void **ppvObj);

#endif // TEXT_SERVICE_H
