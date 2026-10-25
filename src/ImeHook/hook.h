#pragma once

#ifdef IMEHOOK_EXPORTS
#define IMEHOOK_API __declspec(dllexport)
#else
#define IMEHOOK_API __declspec(dllimport)
#endif

// Callback signature: isDown=1 for key-down, 0 for key-up.
// Return 1 to swallow the event, 0 to pass it through.
typedef int (*KeyCallback)(int vkCode, int scanCode, int flags, int isDown);

IMEHOOK_API int Hook_Install(KeyCallback cb);
IMEHOOK_API void Hook_Uninstall(void);