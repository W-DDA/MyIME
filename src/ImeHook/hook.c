#include "hook.h"
#include <windows.h>

static HHOOK g_hook = NULL;
static KeyCallback g_cb = NULL;

static LRESULT CALLBACK LowLevelKeyboardProc(int nCode, WPARAM wParam, LPARAM lParam) {
    if (nCode == HC_ACTION && g_cb) {
        KBDLLHOOKSTRUCT* k = (KBDLLHOOKSTRUCT*)lParam;
        int isDown = (wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN) ? 1 : 0;
        int isUp   = (wParam == WM_KEYUP   || wParam == WM_SYSKEYUP)   ? 1 : 0;

        if (isDown || isUp) {
            int swallow = g_cb((int)k->vkCode, (int)k->scanCode, (int)k->flags, isDown);
            if (swallow) return 1;
        }
    }
    return CallNextHookEx(g_hook, nCode, wParam, lParam);
}

IMEHOOK_API int Hook_Install(KeyCallback cb) {
    g_cb = cb;
    g_hook = SetWindowsHookExW(WH_KEYBOARD_LL, LowLevelKeyboardProc, NULL, 0);
    return g_hook != NULL;
}

IMEHOOK_API void Hook_Uninstall(void) {
    if (g_hook) {
        UnhookWindowsHookEx(g_hook);
        g_hook = NULL;
    }
    g_cb = NULL;
}