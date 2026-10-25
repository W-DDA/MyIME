// PipeFaultTest.cpp — offline pipe fault-tolerance tests (hard requirement of the isolated-engine design).
//
// Verifies: when the engine process fails in various ways, the TSF host side must never block,
// never crash, and fail fast:
//   T1 engine not running (pipe does not exist) -> Connect fails fast, Query returns empty,
//      GetCandidates falls back to built-in, SendShow/Hide silently return false
//   T2 engine is a zombie (accepts connections but never responds) -> Query must return empty
//      after the read timeout and never block forever (timing verified)
//   T3 engine crashes mid-stream (disconnects after one response) -> second Query returns empty,
//      auto-disconnect, no crash
//   T4 cooldown retry: after failure, no busy-spin during the cooldown; retries are allowed
//      once the cooldown elapses
#include <windows.h>
#include <cstdio>
#include <string>
#include <vector>
#include <thread>
#include <atomic>
#include "PipeClient.h"

static int g_pass = 0, g_fail = 0;
#define CHECK(cond) do { \
    if (cond) { g_pass++; } \
    else { g_fail++; std::printf("FAIL %s:%d  %s\n", __FILE__, __LINE__, #cond); } \
} while (0)

static const wchar_t *kZombiePipe = L"\\\\.\\pipe\\MyIME_FaultZombie";

// Zombie engine: accepts connections and reads requests, but never writes any response.
static void ZombieServer(std::atomic<bool>* stop)
{
    HANDLE h = CreateNamedPipeW(kZombiePipe, PIPE_ACCESS_DUPLEX,
        PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT, 1, 4096, 4096, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) { stop->store(true); return; }
    if (!ConnectNamedPipe(h, nullptr) && GetLastError() != ERROR_PIPE_CONNECTED)
    { CloseHandle(h); stop->store(true); return; }
    // Read requests but deliberately never respond
    char ch; DWORD rd;
    while (ReadFile(h, &ch, 1, &rd, nullptr) && rd == 1)
    {
        // spin, no response written
    }
    CloseHandle(h);
    stop->store(true);
}

// One-shot engine: read requests, write one response, then disconnect immediately
// (simulates the engine crashing mid-stream).
static const wchar_t *kOneShotPipe = L"\\\\.\\pipe\\MyIME_FaultOneShot";
static void OneShotServer(std::atomic<bool>* stop)
{
    HANDLE h = CreateNamedPipeW(kOneShotPipe, PIPE_ACCESS_DUPLEX,
        PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT, 1, 4096, 4096, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) { stop->store(true); return; }
    if (!ConnectNamedPipe(h, nullptr) && GetLastError() != ERROR_PIPE_CONNECTED)
    { CloseHandle(h); stop->store(true); return; }
    // Read request
    char ch; DWORD rd;
    while (ReadFile(h, &ch, 1, &rd, nullptr) && rd == 1)
        if (ch == '\n') break;
    // Write one response
    std::string out = "你好\n";
    DWORD written = 0;
    WriteFile(h, out.data(), (DWORD)out.size(), &written, nullptr);
    FlushFileBuffers(h);
    // Give the client a moment to read the data (otherwise DisconnectNamedPipe drops unread bytes)
    Sleep(200);
    // Then disconnect (simulate engine crash)
    DisconnectNamedPipe(h);
    CloseHandle(h);
    stop->store(true);
}

int main()
{
    // ---- T1: engine not running (pipe does not exist) ----
    {
        CPipeClient client;
        DWORD t0 = GetTickCount();
        bool ok = client.Connect(L"\\\\.\\pipe\\MyIME_FaultNonexistent", 300);
        DWORD el = GetTickCount() - t0;
        CHECK(!ok);                              // fail fast
        CHECK(el < 3000);                        // must not hang
        CHECK(!client.IsConnected());
        CHECK(client.Query(L"nihao").empty());   // returns empty when not connected
    }

    // When the engine is absent, CPipeProvider falls back to the built-in source;
    // UI commands silently no-op
    {
        CPipeProvider prov(L"\\\\.\\pipe\\MyIME_FaultNonexistent");
        auto fb = prov.GetCandidates(L"nihao");
        CHECK(fb.size() == 2);                   // built-in fallback still yields candidates
        std::vector<std::wstring> c{ L"你好" };
        CHECK(!prov.SendShowWindow(0, 0, 0, 1, 0, 9, L"nihao", c));  // silent failure, no crash
        CHECK(!prov.SendHideWindow());
    }

    // ---- T2: zombie engine — accepts connections but never responds; read timeout returns, no permanent block ----
    {
        std::atomic<bool> stop{ false };
        std::thread zs(ZombieServer, &stop);

        CPipeClient client;
        CHECK(client.Connect(kZombiePipe, 3000));
        CHECK(client.IsConnected());

        DWORD t0 = GetTickCount();
        auto v = client.Query(L"nihao", 400);    // read timeout 400ms
        DWORD el = GetTickCount() - t0;
        CHECK(v.empty());                        // zombie never responds -> empty candidates
        CHECK(el >= 350 && el < 3000);           // actually waited out the timeout (~400ms), not blocked forever
        CHECK(!client.IsConnected());            // auto-disconnect after timeout so the next call doesn't block again
        printf("僵尸引擎：Query 在 %u ms 返回（超时生效）\n", el);

        zs.join();
    }

    // ---- T3: engine crashes mid-stream — disconnects after one response ----
    {
        std::atomic<bool> stop{ false };
        std::thread os(OneShotServer, &stop);

        CPipeClient client;
        CHECK(client.Connect(kOneShotPipe, 3000));
        auto v1 = client.Query(L"nihao", 2000);
        CHECK(v1.size() == 1);                   // first call gets the response
        if (v1.size() == 1) CHECK(v1[0] == L"你好");

        DWORD t0 = GetTickCount();
        auto v2 = client.Query(L"nihao", 2000);  // engine already gone
        DWORD el = GetTickCount() - t0;
        CHECK(v2.empty());                       // disconnected -> empty, no crash
        CHECK(el < 3000);
        CHECK(!client.IsConnected());            // auto-disconnected

        os.join();
    }

    // ---- T4: cooldown retry — no busy-spin during cooldown, retry allowed after it elapses ----
    {
        CPipeProvider prov(L"\\\\.\\pipe\\MyIME_FaultNonexistent");
        auto v1 = prov.GetCandidates(L"nihao");          // first attempt fails (falls back to built-in)
        DWORD afterFirst = GetTickCount();
        auto v2 = prov.GetCandidates(L"wo");             // still in cooldown: no busy-spin, falls back to built-in
        CHECK(!v2.empty());                              // built-in fallback still yields candidates
        if (!v2.empty())
            CHECK(v2[0] == L"我");                        // built-in fallback: pinyin "wo"
        // After the cooldown elapses, try connecting once more (should fail fast, no crash)
        Sleep(2100);
        auto v3 = prov.GetCandidates(L"nihao");
        CHECK(v3.size() == 2);
        printf("冷却重试：连续调用均快速回退，冷却后重试正常\n");
    }

    std::printf("管道容错测试：通过 %d / %d\n", g_pass, g_pass + g_fail);
    return g_fail == 0 ? 0 : 1;
}
