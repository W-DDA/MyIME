// Server.cpp — COM server: DllGetClassObject, class factory, DllRegisterServer,
// DllUnregisterServer, DllCanUnloadNow.
//
// Registration goes through HKCU (user-level), requires no admin rights, and only affects the current user. Risk is contained.
// Note: registering a TSF text service adds it to the system IME list; use register.bat to register explicitly,
// enable it once mature, and unregister/roll back anytime with unregister.bat.
#include <windows.h>
#include <msctf.h>
#include <shlwapi.h>
#include <strsafe.h>
#include <new>
#include "ImeTs.h"
#include "TextService.h"

// ---------- class factory ----------

class CTextServiceClassFactory : public IClassFactory
{
public:
    CTextServiceClassFactory() : _refCnt(1) {}
    virtual ~CTextServiceClassFactory() {}

    STDMETHODIMP QueryInterface(REFIID riid, void **ppvObj) override
    {
        if (ppvObj == nullptr)
            return E_POINTER;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IClassFactory))
        {
            *ppvObj = (IClassFactory *)this;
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
        if (c == 0)
        {
            delete this;
            return 0;
        }
        return (ULONG)c;
    }

    STDMETHODIMP CreateInstance(IUnknown *pUnkOuter, REFIID riid, void **ppvObj) override
    {
        return CreateTextService(pUnkOuter, riid, ppvObj);
    }

    STDMETHODIMP LockServer(BOOL fLock) override { return S_OK; }

private:
    LONG _refCnt;
};

// ---------- exported functions ----------

// Note: exports come from ImeTs.def (link time); the source keeps STDAPI as-is; regsvr32 looks up the .def export names.
extern "C" {

STDAPI DllGetClassObject(REFCLSID rclsid, REFIID riid, void **ppv)
{
    if (!IsEqualCLSID(rclsid, CLSID_ImeTs))
        return CLASS_E_CLASSNOTAVAILABLE;

    CTextServiceClassFactory *pFactory = new (std::nothrow) CTextServiceClassFactory();
    if (pFactory == nullptr)
        return E_OUTOFMEMORY;

    HRESULT hr = pFactory->QueryInterface(riid, ppv);
    pFactory->Release();
    return hr;
}

STDAPI DllCanUnloadNow()
{
    return S_OK;
}

} // extern "C"

// ---------- registration helpers ----------

static void RegSetStr(HKEY root, const wchar_t *sub, const wchar_t *name, const wchar_t *val)
{
    HKEY hk = nullptr;
    if (RegCreateKeyExW(root, sub, 0, nullptr, 0, KEY_SET_VALUE, nullptr, &hk, nullptr) == ERROR_SUCCESS)
    {
        RegSetValueExW(hk, name, 0, REG_SZ, (const BYTE *)val, (DWORD)((wcslen(val) + 1) * sizeof(wchar_t)));
        RegCloseKey(hk);
    }
}

static void RegSetDword(HKEY root, const wchar_t *sub, const wchar_t *name, DWORD val)
{
    HKEY hk = nullptr;
    if (RegCreateKeyExW(root, sub, 0, nullptr, 0, KEY_SET_VALUE, nullptr, &hk, nullptr) == ERROR_SUCCESS)
    {
        RegSetValueExW(hk, name, 0, REG_DWORD, (const BYTE *)&val, sizeof(val));
        RegCloseKey(hk);
    }
}

// create the key only (empty subkey; required by the TSF Category structure)
static void RegCreateKey(HKEY root, const wchar_t *sub)
{
    HKEY hk = nullptr;
    if (RegCreateKeyExW(root, sub, 0, nullptr, 0, 0, nullptr, &hk, nullptr) == ERROR_SUCCESS)
        RegCloseKey(hk);
}

// format a GUID as a "{xxxxxxxx-xxxx-...}" string
static void GuidToStr(const GUID &g, wchar_t *buf, size_t n)
{
    StringCchPrintfW(buf, (DWORD)n, L"{%08X-%04X-%04X-%02X%02X-%02X%02X%02X%02X%02X%02X}",
        (unsigned)g.Data1, (unsigned)g.Data2, (unsigned)g.Data3,
        g.Data4[0], g.Data4[1], g.Data4[2], g.Data4[3],
        g.Data4[4], g.Data4[5], g.Data4[6], g.Data4[7]);
}

// register as a TSF text service (HKCU, user-level).
// Structure mirrors a real system TIP (e.g. Microsoft Pinyin): the TIP root is CTF\TIP (singular),
// with the standard two-level Category\Category\{GUID_TFCAT_TIP_KEYBOARD}\{CLSID} + Category\Item\{CLSID}.
STDAPI DllRegisterServer()
{
    // get this DLL's own path (locate the module via its own function address, without depending on the DLL file name)
    wchar_t dllPath[MAX_PATH] = { 0 };
    HMODULE hSelf = nullptr;
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                       (LPCWSTR)&DllRegisterServer, &hSelf);
    if (hSelf == nullptr)
        hSelf = GetModuleHandleW(nullptr);
    GetModuleFileNameW(hSelf, dllPath, MAX_PATH);

    // CLSID InprocServer32 (HKCU\Software\Classes, user-level)
    wchar_t clsidG[80], clsidSub[128], inproc[160];
    GuidToStr(CLSID_ImeTs, clsidG, 80);
    StringCchPrintfW(clsidSub, 128, L"Software\\Classes\\CLSID\\%s", clsidG);
    StringCchPrintfW(inproc, 160, L"%s\\InprocServer32", clsidSub);
    RegSetStr(HKEY_LOCAL_MACHINE, clsidSub, nullptr, L"MyIME TSF Text Service");
    RegSetStr(HKEY_LOCAL_MACHINE, inproc, nullptr, dllPath);
    RegSetStr(HKEY_LOCAL_MACHINE, inproc, L"ThreadingModel", L"Apartment");

    // TIP root: Software\Microsoft\CTF\TIP\{CLSID} (singular TIP, matching the system)
    wchar_t tipRoot[200];
    StringCchPrintfW(tipRoot, 200, L"Software\\Microsoft\\CTF\\TIP\\%s", clsidG);

    // category GUID string (GUID_TFCAT_TIP_KEYBOARD)
    wchar_t catG[80];
    GuidToStr(GUID_TFCAT_TIP_KEYBOARD, catG, 80);

    // Category\Category\{GUID_TFCAT_TIP_KEYBOARD}\{CLSID} (empty subkey)
    wchar_t catCat[320];
    StringCchPrintfW(catCat, 320, L"%s\\Category\\Category\\%s\\%s", tipRoot, catG, clsidG);
    RegCreateKey(HKEY_LOCAL_MACHINE, catCat);

    // Category\Item\{CLSID} (Description) + Category\Item\{CLSID}\{GUID_TFCAT_TIP_KEYBOARD} (empty subkey)
    wchar_t catItem[320], catItemCat[360];
    StringCchPrintfW(catItem, 320, L"%s\\Category\\Item\\%s", tipRoot, clsidG);
    RegSetStr(HKEY_LOCAL_MACHINE, catItem, L"Description", L"MyIME");
    StringCchPrintfW(catItemCat, 360, L"%s\\%s", catItem, catG);
    RegCreateKey(HKEY_LOCAL_MACHINE, catItemCat);

    // LanguageProfile: 0x00000804 = Simplified Chinese (zh-CN)
    wchar_t profG[80], langProf[280];
    GuidToStr(GUID_LANGBAR_PROFILE, profG, 80);
    StringCchPrintfW(langProf, 280, L"%s\\LanguageProfile\\0x00000804\\%s", tipRoot, profG);
    RegSetStr(HKEY_LOCAL_MACHINE, langProf, L"Description", L"MyIME");
    RegSetStr(HKEY_LOCAL_MACHINE, langProf, L"Display Description", L"MyIME 输入法 (TSF)");
    RegSetStr(HKEY_LOCAL_MACHINE, langProf, L"IconFile", L"");
    RegSetDword(HKEY_LOCAL_MACHINE, langProf, L"IconIndex", 0);
    // Enable=1: third-party TSF IMEs must be enabled before the system actually adds them to the "enabled" list (Microsoft Pinyin is a built-in special case).
    RegSetDword(HKEY_LOCAL_MACHINE, langProf, L"Enable", 1);

    return S_OK;
}

STDAPI DllUnregisterServer()
{
    wchar_t clsidG[80], clsidSub[128];
    GuidToStr(CLSID_ImeTs, clsidG, 80);
    StringCchPrintfW(clsidSub, 128, L"Software\\Classes\\CLSID\\%s", clsidG);
    RegDeleteTreeW(HKEY_LOCAL_MACHINE, clsidSub);

    // clean up the TIP root (singular TIP, the current standard registration location)
    wchar_t tipRoot[200];
    StringCchPrintfW(tipRoot, 200, L"Software\\Microsoft\\CTF\\TIP\\%s", clsidG);
    RegDeleteTreeW(HKEY_LOCAL_MACHINE, tipRoot);

    // also clean up the legacy TIPs (plural) registration so rollback is thorough
    wchar_t oldTipRoot[200];
    StringCchPrintfW(oldTipRoot, 200, L"Software\\Microsoft\\CTF\\TIPs\\%s", clsidG);
    RegDeleteTreeW(HKEY_LOCAL_MACHINE, oldTipRoot);

    return S_OK;
}
