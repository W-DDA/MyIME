// DisplayAttrs.h — display-attribute data layer (Phase 5, pure data, unit-testable).
//
// Responsibilities: define the display styles for the composition stage (pinyin underline / selected-candidate highlight),
// returned by the TSF display attribute provider (ITfDisplayAttributeProvider). No COM calls; only describes data.
#ifndef DISPLAY_ATTRS_H
#define DISPLAY_ATTRS_H

#include <windows.h>
#include <msctf.h>
#include <string>

// display-attribute table entry: GUID -> TF_DISPLAYATTRIBUTE style
struct SDisplayAttrEntry
{
    const GUID *guid;
    TF_DISPLAYATTRIBUTE attr;
};

// while composing (pinyin string): gray text + single underline
const TF_DISPLAYATTRIBUTE* GetAttrInput();
// selected candidate: target highlight (dark blue text + double underline)
const TF_DISPLAYATTRIBUTE* GetAttrTargetConverted();
// look up a style by GUID; returns nullptr if not registered
const TF_DISPLAYATTRIBUTE* FindDisplayAttr(REFGUID rguid);

#endif // DISPLAY_ATTRS_H
