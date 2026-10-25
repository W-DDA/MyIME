// TextService.cpp — MyIME TSF text service implementation (Phase 1 skeleton).
//
// Goal at this stage: correctly set up / tear down the TSF lifecycle (Activate/Deactivate, thread-manager
// event and key-event sinks), but swallow no keys and do no composing. Even if registered and loaded,
// it passes every key through and does not break existing input; the engine is wired in later.
#include <windows.h>
#include <msctf.h>
#include <new>
#include "TextService.h"
#include "TfEditSession.h"
#include <string>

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

extern const GUID GUID_LBI_IME = {
    0x9E0A2B1C, 0x3D4F, 0x5A6B,
    { 0x7C, 0x8D, 0x9E, 0x0F, 0x1A, 0x2B, 0x3C, 0x4D }
};

CTextService::CTextService()
    : _refCnt(1)
    , _pThreadMgr(nullptr)
    , _tid(0)
    , _dwThreadMgrSinkCookie(0)
    , _dwKeyEventSinkCookie(0)
    , _threadMgrSinkAdvised(false)
    , _keySinkAdvised(false)
    , _pComposition(nullptr)
    , _candSrc(&_provider)
    , _winSink(&_provider)
{
}

CTextService::~CTextService()
{
    UninitSinks();
}

STDMETHODIMP CTextService::QueryInterface(REFIID riid, void **ppvObj)
{
    if (ppvObj == nullptr)
        return E_POINTER;

    // Note: CTextService multiply-inherits from three TSF interfaces; each base class's vtable pointer sits at a
    // different offset within the object. We must use static_cast to adjust the pointer before returning the base address;
    // returning this directly would make the host call methods through the wrong vtable -> the host process (explorer/notepad) crashes.
    if (IsEqualIID(riid, IID_IUnknown))
    {
        *ppvObj = static_cast<IUnknown *>(static_cast<ITfTextInputProcessor *>(this));
        AddRef();
        return S_OK;
    }
    if (IsEqualIID(riid, IID_ITfTextInputProcessor))
    {
        *ppvObj = static_cast<ITfTextInputProcessor *>(this);
        AddRef();
        return S_OK;
    }
    if (IsEqualIID(riid, IID_ITfThreadMgrEventSink))
    {
        *ppvObj = static_cast<ITfThreadMgrEventSink *>(this);
        AddRef();
        return S_OK;
    }
    if (IsEqualIID(riid, IID_ITfKeyEventSink))
    {
        *ppvObj = static_cast<ITfKeyEventSink *>(this);
        AddRef();
        return S_OK;
    }
    if (IsEqualIID(riid, IID_ITfCompositionSink))
    {
        *ppvObj = static_cast<ITfCompositionSink *>(this);
        AddRef();
        return S_OK;
    }
    *ppvObj = nullptr;
    return E_NOINTERFACE;
}

STDMETHODIMP_(ULONG) CTextService::AddRef()
{
    return InterlockedIncrement(&_refCnt);
}

STDMETHODIMP_(ULONG) CTextService::Release()
{
    LONG c = InterlockedDecrement(&_refCnt);
    if (c == 0)
    {
        delete this;
        return 0;
    }
    return (ULONG)c;
}

// ---------- ITfTextInputProcessor ----------

STDMETHODIMP CTextService::Activate(ITfThreadMgr *pThreadMgr, TfClientId tid)
{
    HRESULT hr = E_FAIL;
    ITfSource *pSource = nullptr;

    if (pThreadMgr == nullptr)
        return E_INVALIDARG;

    _pThreadMgr = pThreadMgr;
    _tid = tid;

    // 1) thread-manager event sink (document focus changes, etc.)
    if (pThreadMgr->QueryInterface(IID_ITfSource, (void **)&pSource) == S_OK)
    {
        hr = pSource->AdviseSink(IID_ITfThreadMgrEventSink,
                                 (ITfThreadMgrEventSink *)this,
                                 &_dwThreadMgrSinkCookie);
        if (hr == S_OK)
            _threadMgrSinkAdvised = true;
        pSource->Release();
    }

    // 2) key-event sink: uses ITfKeystrokeMgr (thread-manager-level global interception).
    //    Note: this machine's SDK msctf.h misdeclares AdviseKeyEventSink as 3-arg,
    //    while the system msctf.dll runtime uses the standard 4-arg signature (with an out pdwCookie).
    //    Calling it directly per the header would make the system write a stack garbage value as a cookie pointer to a random address,
    //    crashing the host (explorer). So we manually call it through the vtable slot with the standard signature.
    ITfKeystrokeMgr *pKeystrokeMgr = nullptr;
    HRESULT hrKm = pThreadMgr->QueryInterface(IID_ITfKeystrokeMgr, (void **)&pKeystrokeMgr);
    if (hrKm == S_OK)
    {
        // ITfKeystrokeMgr vtable: slots 0-2 = IUnknown (Q/A/R); 3 = AdviseKeyEventSink; 4 = UnadviseKeyEventSink
        struct KmVtbl
        {
            HRESULT (STDMETHODCALLTYPE *Q)(void *, REFIID, void **);
            ULONG   (STDMETHODCALLTYPE *Add)(void *);
            ULONG   (STDMETHODCALLTYPE *Rel)(void *);
            HRESULT (STDMETHODCALLTYPE *Advise)(void *, TfClientId, ITfKeyEventSink *, BOOL, DWORD *);
            HRESULT (STDMETHODCALLTYPE *Unadvise)(void *, DWORD);
        };
        KmVtbl *vt = *(KmVtbl **)pKeystrokeMgr;
        hr = vt->Advise(pKeystrokeMgr, _tid, (ITfKeyEventSink *)this, TRUE, &_dwKeyEventSinkCookie);
        if (hr == S_OK)
            _keySinkAdvised = true;
        pKeystrokeMgr->Release();
    }

    // host identifier: records the name of the process that loaded this DLL (chrome/msedge/notepad/WINWORD, etc.),
    // for diagnostics + differentiated handling of special hosts (sandboxed browsers / games / UAC).
    wchar_t hostName[96] = L"?";
    {
        wchar_t buf[512] = L"";
        DWORD n = GetModuleFileNameW(nullptr, buf, 512);
        if (n > 0)
        {
            wchar_t *slash = wcsrchr(buf, L'\\');
            wchar_t *name = slash ? slash + 1 : buf;
            wcscpy_s(hostName, 96, name);
        }
    }
    wchar_t act[280];
    swprintf_s(act, 280, L"TSF Activate: tid=%u tmsink=%s km=0x%08X keysink=%s cookie=%u advhr=0x%08X host=%ls",
               (unsigned)tid, _threadMgrSinkAdvised ? L"Y" : L"N",
               (unsigned)hrKm, _keySinkAdvised ? L"Y" : L"N",
               (unsigned)_dwKeyEventSinkCookie, (unsigned)hr, hostName);
    TsDbg(act);
    return S_OK;
}

STDMETHODIMP CTextService::Deactivate()
{
    UninitSinks();
    _pThreadMgr = nullptr;
    return S_OK;
}

void CTextService::UninitSinks()
{
    if (_threadMgrSinkAdvised && _pThreadMgr != nullptr)
    {
        ITfSource *pSource = nullptr;
        if (_pThreadMgr->QueryInterface(IID_ITfSource, (void **)&pSource) == S_OK)
        {
            pSource->UnadviseSink(_dwThreadMgrSinkCookie);
            pSource->Release();
        }
        _threadMgrSinkAdvised = false;
    }

    // The key sink is registered on KeystrokeMgr; unadvise it here through the thread manager.
    // System runtime signature: UnadviseKeyEventSink(DWORD dwCookie), called manually via vtable slot 4.
    if (_keySinkAdvised && _pThreadMgr != nullptr)
    {
        ITfKeystrokeMgr *pKeystrokeMgr = nullptr;
        if (_pThreadMgr->QueryInterface(IID_ITfKeystrokeMgr, (void **)&pKeystrokeMgr) == S_OK)
        {
            struct KmVtbl
            {
                HRESULT (STDMETHODCALLTYPE *Q)(void *, REFIID, void **);
                ULONG   (STDMETHODCALLTYPE *Add)(void *);
                ULONG   (STDMETHODCALLTYPE *Rel)(void *);
                HRESULT (STDMETHODCALLTYPE *Advise)(void *, TfClientId, ITfKeyEventSink *, BOOL, DWORD *);
                HRESULT (STDMETHODCALLTYPE *Unadvise)(void *, DWORD);
            };
            KmVtbl *vt = *(KmVtbl **)pKeystrokeMgr;
            vt->Unadvise(pKeystrokeMgr, _dwKeyEventSinkCookie);
            pKeystrokeMgr->Release();
        }
        _keySinkAdvised = false;
    }
}

// ---------- ITfThreadMgrEventSink ----------

STDMETHODIMP CTextService::OnInitDocumentMgr(ITfDocumentMgr *pDocMgr)
{ return S_OK; }

STDMETHODIMP CTextService::OnUninitDocumentMgr(ITfDocumentMgr *pDocMgr)
{ return S_OK; }

STDMETHODIMP CTextService::OnSetFocus(ITfDocumentMgr *pDocMgrFocus,
                                      ITfDocumentMgr *pDocMgrPrevFocus)
{ return S_OK; }

STDMETHODIMP CTextService::OnPushContext(ITfContext *pContext)
{ return S_OK; }

STDMETHODIMP CTextService::OnPopContext(ITfContext *pContext)
{ return S_OK; }

// Hand a keypress to the input state machine to decide whether the IME should intercept it.
// Phase 2 passes all keys through by default (safe); keys are actually swallowed once Phase 3 compose/commit is ready.
bool CTextService::ShouldEatKey(UINT vk, BOOL *pfEaten)
{
#if MYIME_TS_PHASE3
    bool ctrl = (GetKeyState(VK_CONTROL) & 0x8000) != 0;
    bool shift = (GetKeyState(VK_SHIFT) & 0x8000) != 0;
    bool caps = (GetKeyState(VK_CAPITAL) & 0x0001) != 0;

    KeyResult r = _session.Peek(vk, ctrl, shift, caps);
    if (pfEaten != nullptr)
        *pfEaten = (r.action == KeyAction::Eat) ? TRUE : FALSE;
    return r.action == KeyAction::Eat;
#else
    if (pfEaten != nullptr) *pfEaten = FALSE;
    return false;
#endif
}

// Phase 3: once a key is intercepted, produce a compose action from the input state machine and execute the TSF edit session.
// The commit text currently defaults to the pinyin buffer (placeholder); injected after Phase 4/6 wires in candidates/the engine.
void CTextService::ProcessComposition(UINT vk, ITfContext *pContext)
{
#if MYIME_TS_PHASE3
    bool ctrl = (GetKeyState(VK_CONTROL) & 0x8000) != 0;
    bool shift = (GetKeyState(VK_SHIFT) & 0x8000) != 0;
    bool caps = (GetKeyState(VK_CAPITAL) & 0x0001) != 0;

    // update the input state machine (buffer changed)
    KeyResult r = _session.OnKeyDown(vk, ctrl, shift, caps);

    if (r.toggleMode)
    {
        _session.SetMode(_session.Mode() == ImeMode::Chinese ? ImeMode::English : ImeMode::Chinese);
        return; // mode toggle, no compose action
    }

    ComposeAction a;

    // plain punctuation insert (not composing) or commit-with-punctuation (while composing)
    if (!r.immediate.empty())
    {
        a = _composer.OnPunct(r.immediate, _session.Buffer());
        if (a.op != ComposeOp::None)
            RunComposeAction(_tid, pContext, a, &_pComposition, static_cast<ITfCompositionSink*>(this));
        if (a.op == ComposeOp::Commit)
            _session.Clear();
        _winSink->Hide();   // after punctuation is committed the buffer is cleared; hide the candidate window
        return;
    }

    const std::wstring buf = _session.Buffer();

    // letter key (r.startComposition): start or append a composition.
    // Note: do NOT use _composer.IsActive() to decide — while composing, pressing space/enter/backspace/Esc/digits/page keys
    // leaves _composer still active, which would misclassify commit keys as "append letter" and swallow them, making commit impossible.
    if (r.startComposition)
    {
        // letter: start or append a composition.
        // If the host/application previously terminated the composition (_pComposition cleared but composer still active,
        // common in apps such as Doubao), reset the compose state machine first, forcing a "new composition" rather than
        // "updating" an already-terminated one (otherwise RunComposeAction updates a null object -> E_FAIL, leaving only the letter passed through).
        if (_pComposition == nullptr)
            _composer.Reset();
        a = _composer.OnLetter(buf);
        RunComposeAction(_tid, pContext, a, &_pComposition, static_cast<ITfCompositionSink*>(this));
        RefreshCandidates();
        UpdateCandidateWindow(pContext);
        return;
    }

    // space / enter while composing: commit
    if (_composer.IsActive())
    {
        switch (vk)
        {
            case VK_SPACE:
            case VK_RETURN:
                a = _composer.OnCommit(buf);
                break;
            case VK_ESCAPE:
                a = _composer.OnCancel();
                break;
            case VK_BACK:
                a = _composer.OnBackspace(buf);
                RefreshCandidates(); // refresh / clear candidates after the buffer changes
                break;
            case '1': case '2': case '3': case '4': case '5':
            case '6': case '7': case '8': case '9':
                // digit picks a candidate: market standard — commit the chosen candidate immediately (also lets candidate-window clicks simulate digit-key commit)
                {
                    std::wstring sel = _cands.Select(vk - '0');
                    if (!sel.empty())
                    {
                        _composer.SetCommitOverride(sel);
                        ComposeAction ca = _composer.OnCommit(buf);
                        if (ca.op != ComposeOp::None)
                            RunComposeAction(_tid, pContext, ca, &_pComposition, static_cast<ITfCompositionSink*>(this));
                        _session.Clear();
                        if (!buf.empty() && !ca.text.empty())
                            _provider.SendLearn(buf, ca.text); // word-frequency learning
                        _winSink->Hide();
                    }
                    else
                    {
                        UpdateCandidateWindow(pContext);
                    }
                    return;
                }
            case VK_NEXT:   // PgDn
            case VK_ADD:
            case VK_OEM_PLUS:
                _cands.NextPage();
                UpdateCandidateWindow(pContext);
                return;
            case VK_PRIOR:  // PgUp
            case VK_SUBTRACT:
            case VK_OEM_MINUS:
                _cands.PrevPage();
                UpdateCandidateWindow(pContext);
                return;
            default:
                return;
        }
        if (a.op != ComposeOp::None)
            RunComposeAction(_tid, pContext, a, &_pComposition, static_cast<ITfCompositionSink*>(this));
        // after commit (putting text on screen) or cancel (abandoning the composition), the pinyin buffer should be cleared
        if (a.op == ComposeOp::Commit || a.op == ComposeOp::Cancel)
            _session.Clear();
        // user lexicon / word frequency: on commit, report pinyin+committed word to the engine (fire-and-forget, silent on failure).
        // Only learn on pure space/enter commits; punctuation-carried compositions are not learned (to keep punctuation out of the lexicon).
        if (a.op == ComposeOp::Commit && !buf.empty() && !a.text.empty())
            _provider.SendLearn(buf, a.text);
        // candidate-window sync: commit/cancel/empty buffer -> hide; otherwise (e.g. buffer still non-empty after backspace) refresh the display
        if (_session.Buffer().empty())
            _winSink->Hide();
        else
            UpdateCandidateWindow(pContext);
        return;
    }
#else
    (void)vk;
    (void)pContext;
#endif
}

// Phase 4: refresh candidates from the current pinyin buffer, and set the default candidate (first item) as the commit text.
// ---------- Armor: host / environment detection ----------
// Disable the standalone candidate window in elevated (UAC) processes: rendering a standalone WPF candidate window in elevated
// windows (Task Manager, UAC prompts, elevated system Settings) can be unstable; the armor here only commits text and never pops a window,
// so the host is never hung.
static bool IsElevatedProcess()
{
    HANDLE hToken = nullptr;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &hToken))
        return false;
    TOKEN_ELEVATION te{};
    DWORD sz = 0;
    BOOL ok = GetTokenInformation(hToken, TokenElevation, &te, sizeof(te), &sz);
    CloseHandle(hToken);
    return ok && te.TokenIsElevated;
}

void CTextService::RefreshCandidates()
{
#if MYIME_TS_PHASE3
    const std::wstring buf = _session.Buffer();
    if (buf.empty())
    {
        _cands.Reset();
        _composer.SetCommitOverride(L"");
        return;
    }
    const std::vector<std::wstring> cands = _candSrc->GetCandidates(buf);
    _cands.SetCandidates(cands, 9); // 9 items per page (number keys 1-9)
    if (!cands.empty())
        _composer.SetCommitOverride(cands[0]); // default candidate (highlighted first item)
#else
    (void)0;
#endif
}

// Phase 5: push the current candidates + caret coordinates to the ImeApp engine to show the candidate window (hide if the buffer is empty).
// Position comes from the composition range's screen coordinates (CalcCompositionPos), following the input caret rather than the mouse.
void CTextService::UpdateCandidateWindow(ITfContext *pContext)
{
#if MYIME_TS_PHASE3
    const std::wstring buf = _session.Buffer();
    if (buf.empty())
    {
        _winSink->Hide();
        return;
    }
    std::vector<std::wstring> items = _cands.CurrentPageItems();
    if (items.empty())
    {
        _winSink->Hide();
        return;
    }
    // armor: elevated (UAC/Task Manager/etc.) processes disable the standalone candidate window; commit text only, no popup, to prevent host hangs
    if (IsElevatedProcess())
    {
        _winSink->Hide();
        return;
    }
    if (pContext != nullptr)
        CalcCompositionPos(_tid, pContext, _pComposition, &_candPos);
    // coordinate fallback: on first typing the composition range is not yet locatable and CalcCompositionPos returns (0,0),
    // which would make the candidate window jump to the top-left corner of the screen. Use the last known good position instead;
    // if there has never been a valid position, use the mouse position, so the candidate window stays near the input point rather than the top-left.
    if (_candPos.x == 0 && _candPos.y == 0)
    {
        // the candidate window prefers to follow the text caret. When GetTextExt cannot get coordinates:
        // first restore the last known good text-caret coordinates (the caret is usually still nearby);
        // if there has never been a valid coordinate, fall back to the mouse position (and if the mouse is also (0,0), use screen center — never jump to the top-left).
        if (_candPosValid)
        {
            _candPos = _lastGoodPos;   // restore the last known good text-caret coordinates
        }
        else
        {
            GetCursorPos(&_candPos);
            if (_candPos.x == 0 && _candPos.y == 0)
            {
                _candPos.x = GetSystemMetrics(SM_CXSCREEN) / 2;
                _candPos.y = GetSystemMetrics(SM_CYSCREEN) / 3;
            }
            else
            {
                _candPos.y += 20;
            }
        }
    }
    else
    {
        _candPosValid = true;
        _lastGoodPos = _candPos;   // record the valid text-caret coordinates
    }
    _winSink->Show(_candPos.x, _candPos.y, 0, (int)_cands.All().size(),
                   _cands.CurrentPage(), _cands.PageSize(), buf, items);
#else
    (void)pContext;
#endif
}

// ---------- self-heal mode (ultimate diagnostic) ----------
// Enabled when the environment variable MYIME_SELFHEAL=1: intercepts letter keys and commits a hardcoded test string directly through TSF, completely bypassing the engine.
// Used to distinguish "the TSF commit pipeline is broken" from "IPC cannot reach the Server" in Chrome/Edge.
static bool SelfHealEnabled()
{
    static bool checked = false, on = false;
    if (!checked) { checked = true; on = (GetEnvironmentVariableW(L"MYIME_SELFHEAL", nullptr, 0) > 0); }
    return on;
}

// ---------- ITfKeyEventSink ----------

STDMETHODIMP CTextService::OnSetFocus(BOOL fForeground)
{ return S_OK; }

// Probe: only decides whether a key is swallowed; changes no state.
STDMETHODIMP CTextService::OnTestKeyDown(ITfContext *pContext, WPARAM wParam,
                                         LPARAM lParam, BOOL *pfEaten)
{
    ShouldEatKey((UINT)wParam, pfEaten);
    return S_OK;
}

STDMETHODIMP CTextService::OnKeyDown(ITfContext *pContext, WPARAM wParam,
                                     LPARAM lParam, BOOL *pfEaten)
{
    if (ShouldEatKey((UINT)wParam, pfEaten))
    {
        // self-heal mode: intercept letter keys and commit a hardcoded test string directly through TSF, bypassing the engine. Distinguishes the commit pipeline vs IPC.
        if (SelfHealEnabled() && _pComposition == nullptr &&
            (UINT)wParam >= 'A' && (UINT)wParam <= 'Z')
        {
            ComposeAction a; a.op = ComposeOp::Commit; a.text = L"测试";
            HRESULT hr = RunComposeAction(_tid, pContext, a, &_pComposition,
                                          static_cast<ITfCompositionSink*>(this));
            wchar_t dbg[160];
            swprintf_s(dbg, 160, L"  SELFHEAL: vk=%d commit=[测试] hr=%08X comp=%p",
                       (int)wParam, (unsigned)hr, (void*)_pComposition);
            TsDbg(dbg);
            _pComposition = nullptr;   // self-heal is a one-shot commit; no composition is maintained
            return S_OK;               // swallow this key
        }
        wchar_t dbg[160];
        swprintf_s(dbg, 160, L"  KeyDown: vk=%d ctx=%p", (int)wParam, (void*)pContext);
        TsDbg(dbg);
        ProcessComposition((UINT)wParam, pContext);
    }
    return S_OK;
}

STDMETHODIMP CTextService::OnTestKeyUp(ITfContext *pContext, WPARAM wParam,
                                       LPARAM lParam, BOOL *pfEaten)
{
    if (pfEaten != nullptr) *pfEaten = FALSE;
    return S_OK;
}

STDMETHODIMP CTextService::OnKeyUp(ITfContext *pContext, WPARAM wParam,
                                   LPARAM lParam, BOOL *pfEaten)
{
    if (pfEaten != nullptr) *pfEaten = FALSE;
    return S_OK;
}

STDMETHODIMP CTextService::OnPreservedKey(ITfContext *pContext, REFGUID rguid,
                                          BOOL *pfEaten)
{
    if (pfEaten != nullptr) *pfEaten = FALSE;
    return S_OK;
}

// ---------- ITfCompositionSink ----------

STDMETHODIMP CTextService::OnCompositionTerminated(TfEditCookie ecWrite, ITfComposition *pComposition)
{
    // The host/application terminated the composition (app actively abandoned it, an empty composition string was reclaimed, etc.).
    // The composition object has already been reclaimed by the system; here we only clear the service's held pointer slot to avoid a dangling reference.
    if (pComposition != nullptr && _pComposition == pComposition)
    {
        _pComposition = nullptr;
        wchar_t dbg[160];
        swprintf_s(dbg, 160, L"  OnCompositionTerminated: cleared %p", (void*)pComposition);
        TsDbg(dbg);
    }
    return S_OK;
}

// ---------- instance creation ----------

HRESULT CreateTextService(IUnknown *pUnkOuter, REFIID riid, void **ppvObj)
{
    if (pUnkOuter != nullptr)
        return CLASS_E_NOAGGREGATION;   // aggregation is not supported
    if (ppvObj == nullptr)
        return E_POINTER;

    CTextService *pService = new (std::nothrow) CTextService();
    if (pService == nullptr)
        return E_OUTOFMEMORY;

    HRESULT hr = pService->QueryInterface(riid, ppvObj);
    pService->Release();
    return hr;
}
