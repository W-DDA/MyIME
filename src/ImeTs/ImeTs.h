// ImeTs.h — public declarations for MyIME's TSF text service.
//
// Goal: migrate MyIME from "low-level keyboard hook + SendInput commit" to Windows TSF,
// so the IME integrates natively with the system. This file is Phase 1: a service skeleton that compiles,
// is registrable (requires explicit action), but does not swallow any keys yet — to avoid breaking existing input.
#ifndef IMETS_H
#define IMETS_H

#include <windows.h>
#include <msctf.h>

// CLSID of the MyIME TSF text service (the service's own identifier)
// {7A1B2C3D-4E5F-6A7B-8C9D-0E1F2A3B4C5D}
static const CLSID CLSID_ImeTs = {
    0x7A1B2C3D, 0x4E5F, 0x6A7B,
    { 0x8C, 0x9D, 0x0E, 0x1F, 0x2A, 0x3B, 0x4C, 0x5D }
};

// language profile (Simplified Chinese) identifier
static const GUID GUID_LANGBAR_PROFILE = {
    0x9D0A2B1C, 0x3E4F, 0x5A6B,
    { 0x7C, 0x8D, 0x9E, 0x0F, 0x1A, 0x2B, 0x3C, 0x4D }
};

// keyboard layout / hotkey GUID (uses the standard IME hotkey)
extern const GUID GUID_LBI_IME;

// display-attribute (composition stage) GUID
// {5A6B7C8D-1E2F-3A4B-5C6D-7E8F9A0B1C2D} — the pinyin string being composed (underlined)
static const GUID GUID_TSATTR_INPUT = {
    0x5A6B7C8D, 0x1E2F, 0x3A4B,
    { 0x5C, 0x6D, 0x7E, 0x8F, 0x9A, 0x0B, 0x1C, 0x2D }
};

// {6B7C8D9E-2F3A-4B5C-6D7E-8F9A0B1C2D3E} — the selected candidate (bold / target state)
static const GUID GUID_TSATTR_TARGET_CONVERTED = {
    0x6B7C8D9E, 0x2F3A, 0x4B5C,
    { 0x6D, 0x7E, 0x8F, 0x9A, 0x0B, 0x1C, 0x2D, 0x3E }
};

#endif // IMETS_H
