// TsfHostTest.cpp — offline test against a simulated TSF host (no system registration, no real system process).
//
// Focuses on two root causes of "host-process crashes":
//   1) CTextService multiple-inheritance QueryInterface pointer adjustment:
//      QI(ITfKeyEventSink / ITfThreadMgrEventSink) must return the adjusted base-class address;
//      returning `this` directly makes the host call through the wrong vtable -> explorer/notepad crashes.
//      (Verified: the three interface addresses must differ, and calling interface methods through
//      the returned pointers must behave correctly.)
//   2) ITfKeystrokeMgr standard 4-argument call:
//      the SDK header mis-declares AdviseKeyEventSink as taking 3 arguments; we manually invoke
//      the real system vtable with a 4-argument signature, and the cookie must be written out and
//      handed back by Unadvise.
// Bonus: repeated Activate/Deactivate loops stay stable.
#include <windows.h>
#include <msctf.h>
#include <cstdio>
#include "TextService.h"
#include "ImeTs.h"

extern "C" STDAPI DllGetClassObject(REFCLSID rclsid, REFIID riid, void **ppv);

static bool g_errors = false;
#define CHECK(cond) do { if (!(cond)) { printf("FAIL: %s (line %d)\n", #cond, __LINE__); g_errors = true; } } while (0)

// ---------- Mock ITfSource (records ThreadMgr event-sink advisement) ----------
class MockSource : public ITfSource
{
public:
    MockSource() : _ref(1), _sinkAdvises(0) {}
    STDMETHODIMP QueryInterface(REFIID riid, void **ppv) override {
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_ITfSource)) { *ppv = this; AddRef(); return S_OK; }
        *ppv = nullptr; return E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&_ref); }
    STDMETHODIMP_(ULONG) Release() override { LONG c = InterlockedDecrement(&_ref); if (c == 0) { delete this; } return (ULONG)c; }
    STDMETHODIMP AdviseSink(REFIID riid, IUnknown *punk, DWORD *pdwCookie) override {
        if (IsEqualIID(riid, IID_ITfThreadMgrEventSink)) _sinkAdvises++;
        static DWORD s_c = 0;
        if (pdwCookie) *pdwCookie = ++s_c;
        return S_OK;
    }
    STDMETHODIMP UnadviseSink(DWORD dwCookie) override { return S_OK; }
    int SinkAdvises() const { return _sinkAdvises; }
private:
    LONG _ref;
    int _sinkAdvises;
};

// ---------- Mock ITfKeystrokeMgr (hand-written vtable, mimics the system's real 4-arg signature) ----------
struct MockKeystrokeMgr
{
    struct Vtbl
    {
        HRESULT (STDMETHODCALLTYPE *QI)(void *, REFIID, void **);
        ULONG   (STDMETHODCALLTYPE *Add)(void *);
        ULONG   (STDMETHODCALLTYPE *Rel)(void *);
        HRESULT (STDMETHODCALLTYPE *Advise)(void *, TfClientId, ITfKeyEventSink *, BOOL, DWORD *);
        HRESULT (STDMETHODCALLTYPE *Unadvise)(void *, DWORD);
    };
    Vtbl *vt;
    ITfKeyEventSink *sink;
    DWORD cookie;
    DWORD unadviseCookie;
    bool advised;

    MockKeystrokeMgr() : sink(nullptr), cookie(0), unadviseCookie(0), advised(false) {
        vt = new Vtbl();
        vt->QI = QIStub; vt->Add = AddStub; vt->Rel = RelStub;
        vt->Advise = AdviseImpl; vt->Unadvise = UnadviseImpl;
    }
    ~MockKeystrokeMgr() { delete vt; }

    static HRESULT STDMETHODCALLTYPE QIStub(void *self, REFIID, void **ppv) { *ppv = self; return S_OK; }
    static ULONG STDMETHODCALLTYPE AddStub(void *) { return 1; }
    static ULONG STDMETHODCALLTYPE RelStub(void *) { return 1; }
    static HRESULT STDMETHODCALLTYPE AdviseImpl(void *self, TfClientId, ITfKeyEventSink *pSink, BOOL, DWORD *pdwCookie) {
        MockKeystrokeMgr *m = (MockKeystrokeMgr *)self;
        m->sink = pSink;
        m->advised = true;
        static DWORD s_cookieCounter = 100;
        m->cookie = ++s_cookieCounter;
        if (pdwCookie) *pdwCookie = m->cookie;
        return S_OK;
    }
    static HRESULT STDMETHODCALLTYPE UnadviseImpl(void *self, DWORD dwCookie) {
        MockKeystrokeMgr *m = (MockKeystrokeMgr *)self;
        m->unadviseCookie = dwCookie;
        m->advised = false;
        return S_OK;
    }
};

// ---------- Mock ITfThreadMgr (all methods stubbed; QI returns Source/KeystrokeMgr) ----------
class MockThreadMgr : public ITfThreadMgr
{
public:
    MockThreadMgr() : _ref(1) {}
    MockSource src;
    MockKeystrokeMgr km;

    STDMETHODIMP QueryInterface(REFIID riid, void **ppv) override {
        if (IsEqualIID(riid, IID_IUnknown)) { *ppv = static_cast<IUnknown *>(this); AddRef(); return S_OK; }
        if (IsEqualIID(riid, IID_ITfSource)) { *ppv = static_cast<ITfSource *>(&src); src.AddRef(); return S_OK; }
        if (IsEqualIID(riid, IID_ITfKeystrokeMgr)) { *ppv = &km; return S_OK; }  // mimic the system: return the hand-written vtable
        *ppv = nullptr; return E_NOINTERFACE;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&_ref); }
    STDMETHODIMP_(ULONG) Release() override { LONG c = InterlockedDecrement(&_ref); if (c == 0) { delete this; } return (ULONG)c; }
    STDMETHODIMP Activate(TfClientId *ptid) override { if (ptid) *ptid = 1; return S_OK; }
    STDMETHODIMP Deactivate() override { return S_OK; }
    STDMETHODIMP CreateDocumentMgr(ITfDocumentMgr **ppdim) override { *ppdim = nullptr; return E_NOTIMPL; }
    STDMETHODIMP EnumDocumentMgrs(IEnumTfDocumentMgrs **ppEnum) override { *ppEnum = nullptr; return E_NOTIMPL; }
    STDMETHODIMP GetFocus(ITfDocumentMgr **ppdimFocus) override { *ppdimFocus = nullptr; return E_FAIL; }  // simulate no focus; proves Activate does not depend on it
    STDMETHODIMP SetFocus(ITfDocumentMgr *pdimFocus) override { return S_OK; }
    STDMETHODIMP AssociateFocus(HWND hwnd, ITfDocumentMgr *pdim, ITfDocumentMgr **ppdimPrev) override { if (ppdimPrev) *ppdimPrev = nullptr; return S_OK; }
    STDMETHODIMP IsThreadFocus(BOOL *pfThreadFocus) override { if (pfThreadFocus) *pfThreadFocus = TRUE; return S_OK; }
    STDMETHODIMP GetFunctionProvider(REFCLSID clsid, ITfFunctionProvider **ppFuncProv) override { *ppFuncProv = nullptr; return E_NOTIMPL; }
    STDMETHODIMP EnumFunctionProviders(IEnumTfFunctionProviders **ppEnum) override { *ppEnum = nullptr; return E_NOTIMPL; }
    STDMETHODIMP GetGlobalCompartment(ITfCompartmentMgr **ppCompMgr) override { *ppCompMgr = nullptr; return E_NOTIMPL; }
private:
    LONG _ref;
};

int main()
{
    HRESULT hr = CoInitialize(nullptr);
    if (FAILED(hr)) { printf("CoInitialize failed 0x%08X\n", (unsigned)hr); return 1; }

    IClassFactory *pFactory = nullptr;
    hr = DllGetClassObject(CLSID_ImeTs, IID_IClassFactory, (void **)&pFactory);
    CHECK(hr == S_OK && pFactory != nullptr);
    if (hr != S_OK) { printf("DllGetClassObject failed 0x%08X\n", (unsigned)hr); return 1; }

    ITfTextInputProcessor *pTip = nullptr;
    hr = pFactory->CreateInstance(nullptr, IID_ITfTextInputProcessor, (void **)&pTip);
    CHECK(hr == S_OK && pTip != nullptr);
    if (hr != S_OK) { printf("CreateInstance failed 0x%08X\n", (unsigned)hr); return 1; }
    pFactory->Release();

    // ---- Root cause 1: multiple-inheritance QueryInterface pointer adjustment ----
    void *pTip2 = nullptr, *pThreadSink = nullptr, *pKeySink = nullptr, *pIu = nullptr;
    pTip->QueryInterface(IID_ITfTextInputProcessor, &pTip2);
    pTip->QueryInterface(IID_ITfThreadMgrEventSink, &pThreadSink);
    pTip->QueryInterface(IID_ITfKeyEventSink, &pKeySink);
    pTip->QueryInterface(IID_IUnknown, &pIu);
    printf("this=%p\n  ITfTextInputProcessor=%p\n  ITfThreadMgrEventSink=%p\n  ITfKeyEventSink=%p\n  IUnknown=%p\n",
           (void *)pTip, pTip2, pThreadSink, pKeySink, pIu);

    // Key: the three interface addresses must all differ (multiple-inheritance offsets),
    // and IUnknown == ITfTextInputProcessor (first base class)
    CHECK(pTip2 != nullptr && pThreadSink != nullptr && pKeySink != nullptr && pIu != nullptr);
    CHECK((void *)pTip == pTip2);
    CHECK(pIu == pTip2);
    CHECK(pThreadSink != pTip2);   // offset adjustment took effect (vtable not misaligned)
    CHECK(pKeySink != pTip2);

    // Call interface methods through the adjusted pointers to prove the vtable is correct:
    //  - ITfThreadMgrEventSink::OnInitDocumentMgr(nullptr) should return S_OK
    ITfThreadMgrEventSink *pEs = (ITfThreadMgrEventSink *)pThreadSink;
    hr = pEs->OnInitDocumentMgr(nullptr);
    CHECK(hr == S_OK);
    //  - ITfKeyEventSink::OnSetFocus(TRUE) should return S_OK
    ITfKeyEventSink *pKs = (ITfKeyEventSink *)pKeySink;
    hr = pKs->OnSetFocus(TRUE);
    CHECK(hr == S_OK);
    //  - OnTestKeyDown should return S_OK and (Chinese mode, empty buffer) eaten=TRUE
    BOOL eaten = FALSE;
    hr = pKs->OnTestKeyDown(nullptr, 'A', 0, &eaten);
    CHECK(hr == S_OK);
    CHECK(eaten == TRUE);
    printf("接口方法调用正常（vtable 正确）\n");

    // ---- Root cause 2: KeystrokeMgr standard 4-arg call (cookie written out and handed back) ----
    MockThreadMgr tm;
    hr = pTip->Activate(&tm, 1);
    CHECK(hr == S_OK);
    CHECK(tm.km.advised == true);
    CHECK(tm.km.cookie != 0);
    CHECK(tm.km.sink != nullptr);
    CHECK(tm.km.sink == (ITfKeyEventSink *)pKeySink);   // the registered sink is the adjusted, correct pointer
    CHECK(tm.src.SinkAdvises() >= 1);                    // ThreadMgr event sink was also advised
    printf("Activate OK: keystroke cookie=%u, sink=%p\n", tm.km.cookie, (void *)tm.km.sink);

    hr = pTip->Deactivate();
    CHECK(hr == S_OK);
    CHECK(tm.km.advised == false);
    CHECK(tm.km.unadviseCookie == tm.km.cookie);         // Unadvise hands back the same cookie
    printf("Deactivate OK: unadviseCookie=%u 与注册 cookie 一致\n", tm.km.unadviseCookie);

    // ---- Stress loop: Activate/Deactivate 300 times to prove stability ----
    int loopErr = 0;
    for (int i = 0; i < 300; i++)
    {
        MockThreadMgr tm2;
        if (FAILED(pTip->Activate(&tm2, 1))) { loopErr++; break; }
        if (tm2.km.sink)
        {
            BOOL e = FALSE;
            tm2.km.sink->OnTestKeyDown(nullptr, 'A', 0, &e);
        }
        if (FAILED(pTip->Deactivate())) { loopErr++; break; }
    }
    CHECK(loopErr == 0);
    printf("压力循环 300 次完成\n");

    pTip->Release();

    if (g_errors) { printf("\n===== 测试失败 =====\n"); CoUninitialize(); return 1; }
    printf("\n===== 全部通过 =====\n");
    CoUninitialize();
    return 0;
}
