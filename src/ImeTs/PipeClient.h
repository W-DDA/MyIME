// PipeClient.h — named-pipe client on the C++ TSF service side (Phase 6).
//
// Protocol (UTF-8 text, '\n' framed):
//   query   : <pinyin>\n
//   reply   : <cand1>\t<cand2>\t...\n     (an empty line when there are no candidates)
//   show candidate window : @SHOW\t<x>\t<y>\t<locked>\t<total>\t<pageIndex>\t<pageSize>\t<pinyin>\t<c1>\t<c2>...\n (no reply)
//   hide candidate window : @HIDE\n                   (no reply)
//   pipe name : \\.\pipe\MyIME_Engine
//
// Called by the C++ TSF service (CTextService) to fetch candidates from the C# ImeApp/ImeCore engine,
// and to push candidate-window show/hide state back to ImeApp's WPF candidate window.
#ifndef PIPE_CLIENT_H
#define PIPE_CLIENT_H

#include <windows.h>
#include <string>
#include <vector>
#include "CandidateProvider.h"

// UTF-8 <-> wide conversion helpers (shared by client/tests)
std::string WideToUtf8(const std::wstring& s);
std::wstring Utf8ToWide(const std::string& s);

class CPipeClient
{
public:
    CPipeClient();
    ~CPipeClient();

    // connect to the named pipe (synchronous, timing out after connectTimeoutMs milliseconds)
    bool Connect(const std::wstring& pipeName, DWORD connectTimeoutMs = 2000);
    // send the pinyin buffer and fetch candidates; returns empty if not connected or on error.
    // readTimeoutMs: response read timeout in milliseconds. If the engine hangs and stops responding, the connection
    // is automatically dropped after the timeout and empty returned — the TSF composition thread must never block forever (hard requirement of the isolation model).
    std::vector<std::wstring> Query(const std::wstring& pinyin, DWORD readTimeoutMs = 800);
    // send the show-candidate-window command (fire-and-forget, no reply read)
    bool SendShow(int x, int y, int locked, int total, int pageIndex, int pageSize,
                  const std::wstring& pinyin, const std::vector<std::wstring>& candidates);
    // send the hide-candidate-window command (fire-and-forget)
    bool SendHide();
    // commit learning / word-frequency report (fire-and-forget): @LEARN\t<pinyin>\t<word>
    bool SendLearn(const std::wstring& pinyin, const std::wstring& word);
    void Close();

    bool IsConnected() const { return _pipe != INVALID_HANDLE_VALUE; }

private:
    // write one line (terminated with '\n'); returns whether it was fully written
    bool WriteLine(const std::string& line);
    HANDLE _pipe;
};

// Wrap the pipe client as an ICandidateProvider; falls back to the builtin source on failure.
class CPipeProvider : public ICandidateProvider, public ICandidateWindowSink
{
public:
    CPipeProvider(const std::wstring& pipeName = L"\\\\.\\pipe\\MyIME_Engine");
    std::vector<std::wstring> GetCandidates(const std::wstring& pinyin) override;

    // ensure connected (lazy connect); returns whether ready
    bool EnsureConnected(DWORD timeoutMs = 2000);
    // candidate window show/hide (push UI command; silent on failure)
    bool SendShowWindow(int x, int y, int locked, int total, int pageIndex, int pageSize,
                        const std::wstring& pinyin, const std::vector<std::wstring>& candidates);
    bool SendHideWindow();
    // commit learning / word-frequency report (fire-and-forget; silent on failure, does not affect composition flow)
    bool SendLearn(const std::wstring& pinyin, const std::wstring& word)
    {
        if (!EnsureConnected(100))  // short-timeout quick attempt, does not block the composition thread
            return false;
        return _client.SendLearn(pinyin, word);
    }

    // ICandidateWindowSink (adapter: Show->SendShowWindow, Hide->SendHideWindow)
    bool Show(int x, int y, int locked, int total, int pageIndex, int pageSize,
              const std::wstring& pinyin, const std::vector<std::wstring>& candidates) override
    {
        return SendShowWindow(x, y, locked, total, pageIndex, pageSize, pinyin, candidates);
    }
    bool Hide() override { return SendHideWindow(); }

private:
    std::wstring _pipeName;
    CPipeClient _client;
    bool _tried;          // whether a connection has been attempted (paired with cooldown to allow the engine to start late and reconnect)
    DWORD _lastTryTick;   // last connect attempt time (GetTickCount)
    DWORD _failStreak = 0;    // consecutive failure count (used to declare the engine dead)
    DWORD _deadUntilTick = 0; // engine declared dead; before this time directly use the builtin fallback and skip connect (moat: never block the host)
    static const DWORD kRetryCoolDownMs = 2000;   // cooldown after a connect failure
    static const DWORD kDeadThreshold = 3;        // consecutive failures to declare the engine dead
    static const DWORD kDeadCooldownMs = 30000;   // after a 30s dead cooldown, probe a reconnect once
    static std::vector<std::wstring> Builtin(const std::wstring& pinyin); // builtin fallback source
};

#endif // PIPE_CLIENT_H

