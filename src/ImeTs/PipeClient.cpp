// PipeClient.cpp — named-pipe client implementation (Phase 6).
#include <windows.h>
#include <tlhelp32.h>
#include <wchar.h>
#include <cstdlib>
#include "PipeClient.h"
#include "BuiltinProvider.h"

// ---------- UTF-8 conversion ----------

static const DWORD kWriteTimeoutMs = 800;  // write timeout: prevents the DLL from blocking the host when the engine does not consume

// ---------- engine watchdog ----------
// The engine (ImeApp, the process that renders the candidate window independently) may be force-killed by the
// system / security software, making the candidate window disappear. When the pipe connect fails (engine has not
// created the pipe), the engine is relaunched in a deduplicated way and the candidate window resumes rendering.
static void EnsureEngineRunning()
{
    // dedup: if ImeApp.exe is already in the process list, the engine is starting / just crashed, so do not relaunch it.
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap != INVALID_HANDLE_VALUE)
    {
        PROCESSENTRY32W pe; pe.dwSize = sizeof(pe);
        if (Process32FirstW(snap, &pe))
        {
            do
            {
                if (_wcsicmp(pe.szExeFile, L"ImeApp.exe") == 0)
                { CloseHandle(snap); return; }
            } while (Process32NextW(snap, &pe));
        }
        CloseHandle(snap);
    }

    // engine path: prefer ImeApp.exe in the DLL's own directory (supports arbitrary install locations / moved installs);
    // if not found (e.g. dev-time DLL in build\ while the engine lives in the source tree), fall back to the dev-machine absolute path.
    wchar_t exe[MAX_PATH] = { 0 };
    const wchar_t* fallback = L"C:\\Users\\Administrator\\Desktop\\MyIME\\src\\ImeApp\\bin\\Release\\net11.0-windows\\win-x64\\ImeApp.exe";
    {
        HMODULE hSelf = GetModuleHandleW(L"MyIMETs.dll");
        if (hSelf && GetModuleFileNameW(hSelf, exe, MAX_PATH) > 0)
        {
            wchar_t* slash = wcsrchr(exe, L'\\');
            if (slash) { *(slash + 1) = 0; wcscat_s(exe, L"ImeApp.exe"); }
            if (GetFileAttributesW(exe) == INVALID_FILE_ATTRIBUTES)
                wcscpy_s(exe, fallback);
        }
        else
            wcscpy_s(exe, fallback);
    }
    const wchar_t* exePath = exe;
    STARTUPINFOW si; PROCESS_INFORMATION pi;
    ZeroMemory(&si, sizeof(si)); ZeroMemory(&pi, sizeof(pi));
    si.cb = sizeof(si); si.dwFlags = STARTF_USESHOWWINDOW; si.wShowWindow = SW_HIDE;
    if (CreateProcessW(exePath, nullptr, nullptr, nullptr, FALSE,
                       CREATE_NO_WINDOW | DETACHED_PROCESS, nullptr, nullptr, &si, &pi))
    {
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
    }
}

std::string WideToUtf8(const std::wstring& s)
{
    if (s.empty())
        return std::string();
    int n = WideCharToMultiByte(CP_UTF8, 0, s.c_str(), (int)s.size(), nullptr, 0, nullptr, nullptr);
    if (n <= 0)
        return std::string();
    std::string out(n, '\0');
    WideCharToMultiByte(CP_UTF8, 0, s.c_str(), (int)s.size(), &out[0], n, nullptr, nullptr);
    return out;
}

std::wstring Utf8ToWide(const std::string& s)
{
    if (s.empty())
        return std::wstring();
    int n = MultiByteToWideChar(CP_UTF8, 0, s.c_str(), (int)s.size(), nullptr, 0);
    if (n <= 0)
        return std::wstring();
    std::wstring out(n, L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.c_str(), (int)s.size(), &out[0], n);
    return out;
}

// ---------- CPipeClient ----------

CPipeClient::CPipeClient()
    : _pipe(INVALID_HANDLE_VALUE)
{
}

CPipeClient::~CPipeClient()
{
    Close();
}

bool CPipeClient::Connect(const std::wstring& pipeName, DWORD connectTimeoutMs)
{
    Close();

    DWORD start = GetTickCount();
    while (true)
    {
        // FILE_FLAG_OVERLAPPED: allows async reads (Query needs a read timeout).
        // Synchronous writes (WriteLine/SendShow/SendHide pass a null OVERLAPPED) remain valid.
        _pipe = CreateFileW(pipeName.c_str(), GENERIC_READ | GENERIC_WRITE,
                            0, nullptr, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr);
        if (_pipe != INVALID_HANDLE_VALUE)
            return true;

        DWORD err = GetLastError();
        if (err == ERROR_PIPE_BUSY)
        {
            if (!WaitNamedPipeW(pipeName.c_str(), 50))
            {
                // not enough server instances; wait and retry
                if (GetTickCount() - start > connectTimeoutMs)
                    return false;
                Sleep(20);
                continue;
            }
            continue;
        }
        if (err == ERROR_FILE_NOT_FOUND)
        {
            // server has not created the pipe yet: the engine may not be running or was force-killed externally.
            // engine watchdog: after dedup, relaunch ImeApp so the candidate window can resume rendering.
            EnsureEngineRunning();
            if (GetTickCount() - start > connectTimeoutMs)
                return false;
            Sleep(20);
            continue;
        }
        return false;
    }
}

std::vector<std::wstring> CPipeClient::Query(const std::wstring& pinyin, DWORD readTimeoutMs)
{
    std::vector<std::wstring> out;
    if (!IsConnected())
        return out;

    // send request: <pinyin>\n
    if (!WriteLine(WideToUtf8(pinyin)))
        return out;

    // read response: read until '\n'. Use OVERLAPPED async read + timeout; if the engine hangs and stops
    // responding, the connection is dropped after the timeout and returned — the TSF composition thread must never block forever.
    std::string resp;
    char ch;
    DWORD rd = 0;
    OVERLAPPED ov = {};
    ov.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (!ov.hEvent)
        return out;

    while (true)
    {
        ResetEvent(ov.hEvent);
        rd = 0;
        BOOL ok = ReadFile(_pipe, &ch, 1, &rd, &ov);
        if (!ok)
        {
            DWORD err = GetLastError();
            if (err == ERROR_IO_PENDING)
            {
                DWORD wr = WaitForSingleObject(ov.hEvent, readTimeoutMs);
                if (wr == WAIT_OBJECT_0)
                {
                    if (!GetOverlappedResult(_pipe, &ov, &rd, FALSE))
                    {
                        Close(); // read failed (e.g. engine crashed / disconnected)
                        break;
                    }
                }
                else
                {
                    // read timeout: engine hung and stopped responding. Cancel pending IO and drop the connection to avoid blocking next time.
                    CancelIoEx(_pipe, &ov);
                    Close();
                    break;
                }
            }
            else
            {
                Close(); // pipe error / disconnect
                break;
            }
        }

        if (rd != 1)
        {
            Close(); // EOF (server has closed)
            break;
        }
        if (ch == '\n')
            break;
        resp.push_back(ch);
        if (resp.size() > 8192)
            break; // prevent runaway data from blowing the buffer
    }
    CloseHandle(ov.hEvent);

    // split by '\t'
    std::string cur;
    for (char c : resp)
    {
        if (c == '\t')
        {
            if (!cur.empty())
                out.push_back(Utf8ToWide(cur));
            cur.clear();
        }
        else
        {
            cur.push_back(c);
        }
    }
    if (!cur.empty())
        out.push_back(Utf8ToWide(cur));

    return out;
}

bool CPipeClient::WriteLine(const std::string& line)
{
    if (!IsConnected())
        return false;
    std::string frame = line + "\n";
    DWORD written = 0;

    // async write + timeout: when the engine does not consume the pipe, a full write buffer blocks WriteFile synchronously;
    // if the DLL is injected into a host, this would freeze Word/Chrome. Must use OVERLAPPED + timeout, and drop on timeout —
    // the host process must never block forever (hard requirement of the isolation moat).
    OVERLAPPED ov = {};
    ov.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (!ov.hEvent)
        return false;
    BOOL ok = WriteFile(_pipe, frame.data(), (DWORD)frame.size(), &written, &ov);
    if (!ok)
    {
        DWORD err = GetLastError();
        if (err == ERROR_IO_PENDING)
        {
            DWORD wr = WaitForSingleObject(ov.hEvent, kWriteTimeoutMs);
            if (wr == WAIT_OBJECT_0)
            {
                if (!GetOverlappedResult(_pipe, &ov, &written, FALSE))
                {
                    CloseHandle(ov.hEvent);
                    Close();
                    return false;
                }
            }
            else
            {
                // write timeout: engine not consuming. Cancel pending IO and drop the connection to avoid blocking next time.
                CancelIoEx(_pipe, &ov);
                CloseHandle(ov.hEvent);
                Close();
                return false;
            }
        }
        else
        {
            CloseHandle(ov.hEvent);
            Close();
            return false;
        }
    }
    CloseHandle(ov.hEvent);
    return written == frame.size();
}

bool CPipeClient::SendShow(int x, int y, int locked, int total, int pageIndex, int pageSize,
                           const std::wstring& pinyin, const std::vector<std::wstring>& candidates)
{
    if (!IsConnected())
        return false;

    std::string line = "@SHOW\t"
        + std::to_string(x) + "\t" + std::to_string(y) + "\t"
        + (locked ? "1" : "0") + "\t" + std::to_string(total) + "\t"
        + std::to_string(pageIndex) + "\t" + std::to_string(pageSize) + "\t"
        + WideToUtf8(pinyin);
    for (const auto& c : candidates)
        line += "\t" + WideToUtf8(c);

    return WriteLine(line);
}

bool CPipeClient::SendHide()
{
    return WriteLine("@HIDE");
}

bool CPipeClient::SendLearn(const std::wstring& pinyin, const std::wstring& word)
{
    if (!IsConnected())
        return false;
    std::string line = "@LEARN\t" + WideToUtf8(pinyin) + "\t" + WideToUtf8(word);
    return WriteLine(line);
}

void CPipeClient::Close()
{
    if (_pipe != INVALID_HANDLE_VALUE)
    {
        CloseHandle(_pipe);
        _pipe = INVALID_HANDLE_VALUE;
    }
}

// ---------- CPipeProvider ----------

// builtin fallback source: when the engine is unreachable / dead, the DLL silently degrades to builtin pinyin (never blocks the host).
static CBuiltinProvider& BuiltinProviderRef()
{
    static CBuiltinProvider s;
    return s;
}

std::vector<std::wstring> CPipeProvider::Builtin(const std::wstring& pinyin)
{
    return BuiltinProviderRef().GetCandidates(pinyin);
}

CPipeProvider::CPipeProvider(const std::wstring& pipeName)
    : _pipeName(pipeName)
    , _tried(false)
    , _lastTryTick(0)
{
}

bool CPipeProvider::EnsureConnected(DWORD timeoutMs)
{
    if (_client.IsConnected())
        return true;
    // retry only after the cooldown, so a late-starting engine can still connect; avoids spinning Connect on every keypress.
    DWORD now = GetTickCount();
    if (_tried && (now - _lastTryTick) < kRetryCoolDownMs)
        return false;
    _tried = true;
    _lastTryTick = now;
    return _client.Connect(_pipeName, timeoutMs);
}

std::vector<std::wstring> CPipeProvider::GetCandidates(const std::wstring& pinyin)
{
    DWORD now = GetTickCount();
    // engine declared dead: during the cooldown, directly use the builtin fallback and skip connect/Query (moat: keypress never blocks the host).
    // But the watchdog must still relaunch the engine, otherwise after the cooldown there is still no engine and the candidate window can never recover.
    if (now < _deadUntilTick)
    {
        EnsureEngineRunning();
        return Builtin(pinyin);
    }

    if (EnsureConnected())
    {
        std::vector<std::wstring> v = _client.Query(pinyin);
        if (!v.empty())
        {
            _failStreak = 0;   // engine healthy, reset the failure count
            return v;
        }
    }
    _failStreak++;
    if (_failStreak >= kDeadThreshold)
        _deadUntilTick = GetTickCount() + kDeadCooldownMs;  // consecutive failures reached threshold, declare dead cooldown
    return Builtin(pinyin);
}

bool CPipeProvider::SendShowWindow(int x, int y, int locked, int total, int pageIndex, int pageSize,
                                   const std::wstring& pinyin, const std::vector<std::wstring>& candidates)
{
    if (GetTickCount() < _deadUntilTick)   // engine dead cooldown: silently drop, do not block, but relaunch the engine
    {
        EnsureEngineRunning();
        return false;
    }
    if (!EnsureConnected())
        return false;
    return _client.SendShow(x, y, locked, total, pageIndex, pageSize, pinyin, candidates);
}

bool CPipeProvider::SendHideWindow()
{
    if (GetTickCount() < _deadUntilTick)
    {
        EnsureEngineRunning();
        return false;
    }
    if (!EnsureConnected())
        return false;
    return _client.SendHide();
}
