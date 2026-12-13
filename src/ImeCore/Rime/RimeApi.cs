using System;
using System.Runtime.InteropServices;

namespace ImeCore.Rime;

// ---- structures mirrored from rime_api.h (x64, natural alignment) ----

[StructLayout(LayoutKind.Sequential)]
internal struct RimeTraits
{
    public int data_size;
    public IntPtr shared_data_dir;
    public IntPtr user_data_dir;
    public IntPtr distribution_name;
    public IntPtr distribution_code_name;
    public IntPtr distribution_version;
    public IntPtr app_name;
    public IntPtr modules;
    public int min_log_level;
    public IntPtr log_dir;
    public IntPtr prebuilt_data_dir;
    public IntPtr staging_dir;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RimeComposition
{
    public int length;
    public int cursor_pos;
    public int sel_start;
    public int sel_end;
    public IntPtr preedit;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RimeCandidate
{
    public IntPtr text;
    public IntPtr comment;
    public IntPtr reserved;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RimeMenu
{
    public int page_size;
    public int page_no;
    public int is_last_page;
    public int highlighted_candidate_index;
    public int num_candidates;
    public IntPtr candidates;
    public IntPtr select_keys;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RimeContext
{
    public int data_size;
    public RimeComposition composition;
    public RimeMenu menu;
    public IntPtr commit_text_preview;
    public IntPtr select_labels;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RimeStatus
{
    public int data_size;
    public IntPtr schema_id;
    public IntPtr schema_name;
    public int is_disabled;
    public int is_composing;
    public int is_ascii_mode;
    public int is_full_shape;
    public int is_simplified;
    public int is_traditional;
    public int is_ascii_punct;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RimeCommit
{
    public int data_size;
    public IntPtr text;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RimeCandidateListIterator
{
    public IntPtr ptr;
    public int index;
    public RimeCandidate candidate;
}

/// <summary>
/// Thin P/Invoke layer over librime. librime exposes a single exported function
/// (rime_get_api) returning a table of 100 function pointers; the table is read
/// by slot index so no header has to be replayed field by field.
/// Slot numbers are fixed by librime 1.18's rime_api.h order.
/// </summary>
internal sealed class RimeApi
{
    private const string Dll = "rime.dll";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr rime_get_api();

    // slots in rime_api_t (0-based, after the int data_size)
    public const int SlotSetup = 0;
    public const int SlotInitialize = 2;
    public const int SlotFinalize = 3;
    public const int SlotDeployerInitialize = 7;
    public const int SlotDeploy = 9;
    public const int SlotCreateSession = 13;
    public const int SlotDestroySession = 15;
    public const int SlotProcessKey = 18;
    public const int SlotCommitComposition = 19;
    public const int SlotClearComposition = 20;
    public const int SlotGetCommit = 21;
    public const int SlotGetContext = 23;
    public const int SlotFreeContext = 24;
    public const int SlotGetStatus = 25;
    public const int SlotFreeStatus = 26;
    public const int SlotSetOption = 27;
    public const int SlotGetOption = 28;
    public const int SlotSelectSchema = 34;
    public const int SlotGetInput = 69;
    public const int SlotSelectCandidate = 71;
    public const int SlotDeleteCandidate = 86;
    public const int SlotSetInput = 89;
    public const int SlotCandidateListBegin = 75;
    public const int SlotCandidateListNext = 76;
    public const int SlotCandidateListEnd = 77;
    public const int SlotChangePage = 97;

    internal delegate void TraitsFn(ref RimeTraits traits);
    internal delegate void VoidFn();
    internal delegate int BoolFn();
    internal delegate ulong CreateSessionFn();
    internal delegate int SessionFn(ulong session);
    internal delegate int ProcessKeyFn(ulong session, int keycode, int mask);
    internal delegate int GetContextFn(ulong session, ref RimeContext context);
    internal delegate int FreeContextFn(ref RimeContext context);
    internal delegate int GetStatusFn(ulong session, ref RimeStatus status);
    internal delegate int FreeStatusFn(ref RimeStatus status);
    internal delegate int GetCommitFn(ulong session, ref RimeCommit commit);
    internal delegate IntPtr GetInputFn(ulong session);
    internal delegate int SetInputFn(ulong session, [MarshalAs(UnmanagedType.LPUTF8Str)] string input);
    internal delegate int SelectCandidateFn(ulong session, UIntPtr index);
    internal delegate int DeleteCandidateFn(ulong session, UIntPtr index);
    internal delegate int ChangePageFn(ulong session, int backward);
    internal delegate int CandidateListBeginFn(ulong session, ref RimeCandidateListIterator iterator);
    internal delegate int CandidateListNextFn(ref RimeCandidateListIterator iterator);
    internal delegate void CandidateListEndFn(ref RimeCandidateListIterator iterator);
    internal delegate void SetOptionFn(ulong session, [MarshalAs(UnmanagedType.LPUTF8Str)] string option, int value);
    internal delegate int GetOptionFn(ulong session, [MarshalAs(UnmanagedType.LPUTF8Str)] string option);

    internal TraitsFn Setup = null!;
    internal TraitsFn Initialize = null!;
    internal VoidFn Finalize = null!;
    internal TraitsFn DeployerInitialize = null!;
    internal BoolFn Deploy = null!;
    internal CreateSessionFn CreateSession = null!;
    internal SessionFn DestroySession = null!;
    internal ProcessKeyFn ProcessKey = null!;
    internal SessionFn CommitComposition = null!;
    internal SessionFn ClearComposition = null!;
    internal GetCommitFn GetCommit = null!;
    internal GetContextFn GetContext = null!;
    internal FreeContextFn FreeContext = null!;
    internal GetStatusFn GetStatus = null!;
    internal FreeStatusFn FreeStatus = null!;
    internal SetOptionFn SetOption = null!;
    internal GetOptionFn GetOption = null!;
    internal GetInputFn GetInput = null!;
    internal SetInputFn SetInput = null!;
    internal SelectCandidateFn SelectCandidate = null!;
    internal DeleteCandidateFn DeleteCandidate = null!;
    internal ChangePageFn ChangePage = null!;
    internal CandidateListBeginFn CandidateListBegin = null!;
    internal CandidateListNextFn CandidateListNext = null!;
    internal CandidateListEndFn CandidateListEnd = null!;
    public IntPtr Handle { get; private set; }

    private static RimeApi? _instance;

    public static RimeApi Instance => _instance ??= Load();

    private static RimeApi Load()
    {
        var api = new RimeApi();
        api.Handle = rime_get_api();
        if (api.Handle == IntPtr.Zero) throw new InvalidOperationException("rime_get_api() returned NULL");

        T F<T>(int slot) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(api.Handle, 8 + slot * 8));

        api.Setup = F<TraitsFn>(SlotSetup);
        api.Initialize = F<TraitsFn>(SlotInitialize);
        api.Finalize = F<VoidFn>(SlotFinalize);
        api.DeployerInitialize = F<TraitsFn>(SlotDeployerInitialize);
        api.Deploy = F<BoolFn>(SlotDeploy);
        api.CreateSession = F<CreateSessionFn>(SlotCreateSession);
        api.DestroySession = F<SessionFn>(SlotDestroySession);
        api.ProcessKey = F<ProcessKeyFn>(SlotProcessKey);
        api.CommitComposition = F<SessionFn>(SlotCommitComposition);
        api.ClearComposition = F<SessionFn>(SlotClearComposition);
        api.GetCommit = F<GetCommitFn>(SlotGetCommit);
        api.GetContext = F<GetContextFn>(SlotGetContext);
        api.FreeContext = F<FreeContextFn>(SlotFreeContext);
        api.GetStatus = F<GetStatusFn>(SlotGetStatus);
        api.FreeStatus = F<FreeStatusFn>(SlotFreeStatus);
        api.SetOption = F<SetOptionFn>(SlotSetOption);
        api.GetOption = F<GetOptionFn>(SlotGetOption);
        api.GetInput = F<GetInputFn>(SlotGetInput);
        api.SetInput = F<SetInputFn>(SlotSetInput);
        api.SelectCandidate = F<SelectCandidateFn>(SlotSelectCandidate);
        api.DeleteCandidate = F<DeleteCandidateFn>(SlotDeleteCandidate);
        api.ChangePage = F<ChangePageFn>(SlotChangePage);
        api.CandidateListBegin = F<CandidateListBeginFn>(SlotCandidateListBegin);
        api.CandidateListNext = F<CandidateListNextFn>(SlotCandidateListNext);
        api.CandidateListEnd = F<CandidateListEndFn>(SlotCandidateListEnd);
        return api;
    }

    public static int DataSize<T>() where T : struct => Marshal.SizeOf<T>() - 4;
}