// DisplayAttrs.cpp — display-attribute data layer implementation (Phase 5).
#include <windows.h>
#include <msctf.h>
#include "DisplayAttrs.h"
#include "ImeTs.h"

// while composing (pinyin string): gray text + gray solid underline
static const TF_DISPLAYATTRIBUTE& GetInput()
{
    static TF_DISPLAYATTRIBUTE a = {};
    a.crText.type = TF_CT_SYSCOLOR; a.crText.cr = COLOR_GRAYTEXT;
    a.crBk.type = TF_CT_NONE;       a.crBk.cr = 0;
    a.lsStyle = TF_LS_SOLID;
    a.fBoldLine = TRUE;
    a.crLine.type = TF_CT_SYSCOLOR; a.crLine.cr = COLOR_GRAYTEXT;
    a.bAttr = TF_ATTR_INPUT;
    return a;
}

// selected candidate: blue text + blue solid line (target state)
static const TF_DISPLAYATTRIBUTE& GetTarget()
{
    static TF_DISPLAYATTRIBUTE a = {};
    a.crText.type = TF_CT_COLORREF; a.crText.cr = RGB(0, 0, 255);
    a.crBk.type = TF_CT_NONE;       a.crBk.cr = 0;
    a.lsStyle = TF_LS_SOLID;
    a.fBoldLine = TRUE;
    a.crLine.type = TF_CT_COLORREF; a.crLine.cr = RGB(0, 0, 255);
    a.bAttr = TF_ATTR_TARGET_CONVERTED;
    return a;
}

static const SDisplayAttrEntry kTable[] = {
    { &GUID_TSATTR_INPUT,            GetInput()  },
    { &GUID_TSATTR_TARGET_CONVERTED, GetTarget() },
};

const TF_DISPLAYATTRIBUTE* GetAttrInput() { return &kTable[0].attr; }
const TF_DISPLAYATTRIBUTE* GetAttrTargetConverted() { return &kTable[1].attr; }

const TF_DISPLAYATTRIBUTE* FindDisplayAttr(REFGUID rguid)
{
    for (const auto& e : kTable)
        if (IsEqualGUID(*e.guid, rguid))
            return &e.attr;
    return nullptr;
}
