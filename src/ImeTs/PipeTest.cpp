// PipeTest.cpp — named-pipe client loopback test (Phase 6).
//
// Spins up a dedicated test pipe-server thread; the client connects, sends pinyin / candidate-window
// commands, and we verify the protocol works end to end.
// Protocol (see PipeClient.h):
//   query : <pinyin>\n          -> response <c1>\t<c2>...\n (UTF-8)
//   @SHOW / @HIDE : no response (recorded into `commands` for assertions)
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

static const wchar_t *kTestPipe = L"\\\\.\\pipe\\MyIME_TestPipe";

// Server: loop over a single connection reading requests;
//   lines not starting with '@' -> look up and return candidates ('\t' separated, UTF-8)
//   lines starting with '@'    -> no response; record the raw line into `commands`
// until the client closes the connection.
static void ServerLoop(std::atomic<bool>* stop, std::vector<std::string>* commands)
{
    HANDLE h = CreateNamedPipeW(kTestPipe,
        PIPE_ACCESS_DUPLEX,
        PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT,
        1, 4096, 4096, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE)
    {
        stop->store(true);
        return;
    }

    if (!ConnectNamedPipe(h, nullptr) && GetLastError() != ERROR_PIPE_CONNECTED)
    {
        CloseHandle(h);
        stop->store(true);
        return;
    }

    while (true)
    {
        // Read one request line
        std::string req;
        char ch;
        DWORD rd;
        bool got = false;
        while (ReadFile(h, &ch, 1, &rd, nullptr) && rd == 1)
        {
            if (ch == '\n') { got = true; break; }
            req.push_back(ch);
            if (req.size() > 8192) { got = true; break; }
        }
        if (!got)
            break; // client closed or error

        // Command: record, no response (mirrors the C# ImePipeServer behavior)
        if (!req.empty() && req[0] == '@')
        {
            commands->push_back(req);
            continue;
        }

        std::wstring py = Utf8ToWide(req);
        std::wstring resp;
        if (py == L"nihao")       resp = L"你好\t你好呀";   // multiple candidates
        else if (py == L"wo")     resp = L"我";             // single candidate
        else if (py == L"beijing")resp = L"北京\t背景";      // multiple candidates
        // any other pinyin returns empty

        std::string out = WideToUtf8(resp) + "\n";
        DWORD written = 0;
        if (!WriteFile(h, out.data(), (DWORD)out.size(), &written, nullptr))
            break;
    }

    DisconnectNamedPipe(h);
    CloseHandle(h);
    stop->store(true);
}

int main()
{
    std::atomic<bool> stop{false};
    std::vector<std::string> commands;
    std::thread server(ServerLoop, &stop, &commands);

    CPipeClient client;
    CHECK(client.Connect(kTestPipe, 3000));
    CHECK(client.IsConnected());

    // Baseline: nihao -> 2 candidates
    auto v1 = client.Query(L"nihao");
    CHECK(v1.size() == 2);
    if (v1.size() == 2)
    {
        CHECK(v1[0] == L"你好");
        CHECK(v1[1] == L"你好呀");
    }

    // Candidate-window show command (fire-and-forget)
    std::vector<std::wstring> cands{ L"你好", L"你号", L"你哈" };
    CHECK(client.SendShow(100, 50, 1, 3, 0, 9, L"nihao", cands));

    // Candidate-window hide command
    CHECK(client.SendHide());

    // Commit-learning / word-frequency report command
    CHECK(client.SendLearn(L"nihao", L"你好"));

    // Queries after commands stay aligned (the server sends no response for @ commands,
    // so the stream cannot get out of step)
    auto v4 = client.Query(L"beijing");
    CHECK(v4.size() == 2);
    if (v4.size() == 2)
        CHECK(v4[0] == L"北京");

    client.Close();
    server.join();

    // Assert the exact command bytes the server actually received
    CHECK(commands.size() == 3);
    if (commands.size() == 3)
    {
        CHECK(commands[0] == "@SHOW\t100\t50\t1\t3\t0\t9\tnihao\t你好\t你号\t你哈");
        CHECK(commands[1] == "@HIDE");
        CHECK(commands[2] == "@LEARN\tnihao\t你好");
    }

    // After disconnect, SendShow/SendHide should return false (not connected)
    CHECK(!client.SendShow(0, 0, 0, 0, 0, 9, L"nihao", cands));
    CHECK(!client.SendHide());

    // CPipeProvider: when connecting fails, fall back to the built-in source
    CPipeProvider prov(L"\\\\.\\pipe\\MyIME_NoSuchPipe_ZZZ");
    auto fallback = prov.GetCandidates(L"nihao");
    CHECK(fallback.size() == 2);           // built-in fallback for nihao
    if (fallback.size() == 2)
        CHECK(fallback[0] == L"你好");

    // Built-in prefix matching: typing "n" alone should already yield candidates
    // (candidates appear as you type, without waiting for the full pinyin)
    auto pref = prov.GetCandidates(L"n");
    CHECK(!pref.empty());                  // prefix hit: words starting with ni/nihao
    if (!pref.empty())
        CHECK(pref[0] == L"你");           // length-2 "ni" sorts first

    std::printf("管道测试：通过 %d / %d\n", g_pass, g_pass + g_fail);
    return g_fail == 0 ? 0 : 1;
}
