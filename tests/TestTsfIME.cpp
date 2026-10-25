// TestTsfIME.cpp — automated TSF IME test program
// Purpose: create a real TSF edit box, then use ITfInputProcessorProfiles::ActivateLanguageProfile
//          to force-activate MyIME (bypassing the system "enable IME" list) -> SendInput to send nihao+space ->
//          read the edit-box text and verify the expected Chinese phrase was committed -> print the result and dump the diagnostic log.
// Build: cl TestTsfIME.cpp /EHsc /link tsf.lib user32.lib ole32.lib advapi32.lib
#include <windows.h>
#include <msctf.h>
#include <stdio.h>
#include <string>
#include <shlwapi.h>

#pragma comment(lib, "shlwapi.lib")

// MyIME TSF text service CLSID {7A1B2C3D-4E5F-6A7B-8C9D-0E1F2A3B4C5D}
static const CLSID CLSID_ImeTs = {
    0x7A1B2C3D, 0x4E5F, 0x6A7B,
    { 0x8C, 0x9D, 0x0E, 0x1F, 0x2A, 0x3B, 0x4C, 0x5D }
};
// Language profile GUID {9D0A2B1C-3E4F-5A6B-7C8D-9E0F1A2B3C4D}
static const GUID GUID_LANGBAR_PROFILE = {
    0x9D0A2B1C, 0x3E4F, 0x5A6B,
    { 0x7C, 0x8D, 0x9E, 0x0F, 0x1A, 0x2B, 0x3C, 0x4D }
};

static HWND g_hEdit = NULL;
static bool g_done = false;

// Send real virtual keys (the TSF key-event sink only accepts WM_KEYDOWN virtual keys;
// KEYEVENTF_UNICODE does not generate WM_KEYDOWN and never reaches the IME pipeline)
static void SendVirtualKeyText(const char *s)
{
    for (const char *p = s; *p; ++p)
    {
        char c = *p;
        WORD vk = 0;
        if (c == ' ') vk = 0x20;
        else if (c >= 'a' && c <= 'z') vk = 0x41 + (c - 'a');
        else if (c >= 'A' && c <= 'Z') vk = 0x41 + (c - 'A');
        if (!vk) continue;
        INPUT in = {0};
        in.type = INPUT_KEYBOARD;
        in.ki.wVk = vk;
        SendInput(1, &in, sizeof(in));
        in.ki.dwFlags = KEYEVENTF_KEYUP;
        SendInput(1, &in, sizeof(in));
    }
}

// Force-activate MyIME via ITfThreadMgr + ITfInputProcessorProfilesEx
static HRESULT ActivateMyIME()
{
    // 1. Create and activate ThreadMgr to become a TSF client (get the tid)
    ITfThreadMgr *pTM = NULL;
    HRESULT hr = CoCreateInstance(CLSID_TF_ThreadMgr, NULL, CLSCTX_INPROC_SERVER,
                                  IID_ITfThreadMgr, (void **)&pTM);
    if (FAILED(hr) || !pTM) { printf("[tmgr] CoCreate ThreadMgr failed %08X\n", hr); return hr; }
    TfClientId tid = 0;
    hr = pTM->Activate(&tid);
    printf("[tmgr] ThreadMgr Activate tid=%u hr=%08X\n", (unsigned)tid, (unsigned)hr);
    pTM->Release();
    if (FAILED(hr)) return hr;

    // 2. InputProcessorProfiles
    ITfInputProcessorProfiles *pProfiles = NULL;
    hr = CoCreateInstance(CLSID_TF_InputProcessorProfiles, NULL, CLSCTX_INPROC_SERVER,
                          IID_ITfInputProcessorProfiles, (void **)&pProfiles);
    if (FAILED(hr) || !pProfiles) { printf("[prof] CoCreate profiles failed %08X\n", hr); return hr; }

    // 3. Activate MyIME (the plain 3-arg overload)
    HRESULT hrAct = pProfiles->ActivateLanguageProfile(CLSID_ImeTs, 0x0804, GUID_LANGBAR_PROFILE);
    printf("[activate] ActivateLanguageProfile = %08X\n", (unsigned)hrAct);
    pProfiles->Release();
    return hrAct;
}

// Dump the diagnostic log
static void DumpDiagnosticLog()
{
    wchar_t log[MAX_PATH];
    DWORD n = GetTempPathW(MAX_PATH, log);
    wcscat_s(log, MAX_PATH, L"MyIME_ts_dbg.log");
    FILE *f = _wfopen(log, L"r, ccs=UTF-8");
    if (!f) { printf("[log] 无诊断日志文件\n"); return; }
    wchar_t line[512];
    printf("[log] === %ls ===\n", log);
    while (fgetws(line, 512, f)) { fputws(line, stdout); }
    fclose(f);
}

static std::wstring GetEditText()
{
    int len = GetWindowTextLengthW(g_hEdit);
    std::wstring s(len, L'\0');
    if (len > 0) GetWindowTextW(g_hEdit, &s[0], len + 1);
    return s;
}

static LRESULT CALLBACK WndProc(HWND hWnd, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg)
    {
    case WM_CREATE:
        g_hEdit = CreateWindowW(L"EDIT", L"", WS_CHILD | WS_VISIBLE | WS_BORDER | ES_MULTILINE,
                                10, 10, 600, 200, hWnd, NULL, GetModuleHandleW(NULL), NULL);
        break;
    case WM_DESTROY:
        PostQuitMessage(0);
        break;
    }
    return DefWindowProcW(hWnd, msg, wp, lp);
}

int WINAPI WinMain(HINSTANCE hInst, HINSTANCE, LPSTR, int)
{
    SetConsoleOutputCP(CP_UTF8);
    printf("=== TestTsfIME 启动 ===\n");

    CoInitializeEx(NULL, COINIT_MULTITHREADED);

    // Create the test window (a TSF edit box)
    WNDCLASSW wc = {0};
    wc.lpfnWndProc = WndProc;
    wc.hInstance = hInst;
    wc.lpszClassName = L"MyIMETestWnd";
    wc.hCursor = LoadCursorW(NULL, IDC_ARROW);
    RegisterClassW(&wc);
    HWND hWnd = CreateWindowW(L"MyIMETestWnd", L"MyIME TSF 测试", WS_OVERLAPPEDWINDOW,
                              CW_USEDEFAULT, CW_USEDEFAULT, 640, 280, NULL, NULL, hInst, NULL);
    ShowWindow(hWnd, SW_SHOW);
    UpdateWindow(hWnd);

    // Focus the window (creating the context) — when launched in the background the foreground
    // may be stolen, so we retry aggressively
    for (int i = 0; i < 6; i++) {
        SetForegroundWindow(hWnd);
        SetActiveWindow(hWnd);
        SetFocus(g_hEdit);
        Sleep(120);
    }
    printf("[focus] fg=%p hWnd=%p editFocus=%p\n",
           (void *)GetForegroundWindow(), (void *)hWnd, (void *)GetFocus());

    // Clear the diagnostic log
    {
        wchar_t log[MAX_PATH]; DWORD n = GetTempPathW(MAX_PATH, log);
        wcscat_s(log, MAX_PATH, L"MyIME_ts_dbg.log");
        _wremove(log);
    }

    // Force-activate MyIME
    HRESULT hrAct = ActivateMyIME();

    // Refocus the Edit control (belt-and-suspenders)
    for (int i = 0; i < 4; i++) {
        SetForegroundWindow(hWnd);
        SetActiveWindow(hWnd);
        SetFocus(g_hEdit);
        Sleep(100);
    }
    printf("[focus2] editFocus=%p\n", (void *)GetFocus());
    Sleep(200);

    // Send nihao + space (commit)
    printf("[input] 发送: nihao + 空格\n");
    SendVirtualKeyText("nihao ");

    // Wait for the commit + candidate window to appear
    for (int i = 0; i < 20 && !g_done; i++) Sleep(150);
    Sleep(800);

    std::wstring txt = GetEditText();
    wprintf(L"[result] 输入框文本 = [%ls]\n", txt.c_str());

    bool hasZh = txt.find(L"你好") != std::wstring::npos;
    bool onlyLetters = txt == L"nihao " || txt == L"nihao";
    if (hasZh) printf("RESULT=PASS (出现「你好」)\n");
    else if (onlyLetters) printf("RESULT=FAIL (只上屏了英文字母, MyIME 未接管)\n");
    else printf("RESULT=PARTIAL (文本=[%ls])\n", txt.c_str());

    printf("[activate] 激活返回=%08X\n", (unsigned)hrAct);
    DumpDiagnosticLog();

    DestroyWindow(hWnd);
    CoUninitialize();
    return 0;
}
