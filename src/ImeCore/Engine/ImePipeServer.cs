using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace ImeCore.Engine;

/// <summary>
/// Candidate-window show request (parsed from the @SHOW command).
/// </summary>
public sealed class ShowRequest
{
    public int X;
    public int Y;
    public bool Locked;
    public int Total;
    public int PageIndex;
    public int PageSize;
    public string Pinyin = "";
    public List<string> Candidates = new();
}

/// <summary>
/// Named-pipe server: receives requests from the C++ TSF service (ImeTs).
/// Protocol (aligned with src/ImeTs/PipeClient.h, UTF-8, framed by '\n'):
///   Query    : <pinyin>\n
///   Response : <cand1>\t<cand2>...\n   (an empty line when there are no candidates)
///   Show win : @SHOW\t<x>\t<y>\t<locked>\t<total>\t<pageIndex>\t<pageSize>\t<pinyin>\t<c1>\t<c2>...\n
///   Hide win : @HIDE\n
///   Commands (starting with @) produce no response; queries write a candidate response.
/// Pipe name: \\.\pipe\MyIME_Engine
/// </summary>
public class ImePipeServer
{
    private readonly Func<string, List<string>> _query;
    private readonly string _pipeName;
    private Thread? _thread;
    private volatile bool _running;

    /// <summary>Callback when @SHOW is received (candidate window shown). Called on the server thread.</summary>
    public Action<ShowRequest>? OnShowCandidates;
    /// <summary>Callback when @HIDE is received (candidate window hidden).</summary>
    public Action? OnHideCandidates;
    /// <summary>Callback when @LEARN is received (commit learning / word frequency +1). Args: pinyin, committed word.</summary>
    public Action<string, string>? OnLearn;

    public ImePipeServer(Func<string, List<string>> query,
                         string pipeName = @"\\.\pipe\MyIME_Engine")
    {
        _query = query ?? throw new ArgumentNullException(nameof(query));
        // .NET NamedPipeServerStream requires the bare pipe name without the "\\.\pipe\" prefix
        _pipeName = pipeName;
        const string prefix = @"\\.\pipe\";
        if (_pipeName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            _pipeName = _pipeName.Substring(prefix.Length);
    }

    public void Start()
    {
        if (_running) return;
        _running = true;
        _thread = new Thread(Loop) { IsBackground = true, Name = "ImePipeServer" };
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
    }

    private void Loop()
    {
        while (_running)
        {
            var pipe = CreatePipe();
            if (pipe == null)
            {
                Thread.Sleep(30);
                continue;
            }
            using (pipe)
            {
                if (!WaitForClient(pipe)) continue;
                ServeOne(pipe);
            }
        }
    }

    // Pipe flag constants (aligned with CreateNamedPipeW)
    private const uint PipeAccessDuplex = 0x00000003;   // PIPE_ACCESS_DUPLEX
    private const uint FileFlagOverlapped = 0x40000000; // FILE_FLAG_OVERLAPPED
    private const uint PipeTypeByte = 0x00000000;        // PIPE_TYPE_BYTE
    private const uint PipeReadmodeByte = 0x00000000;    // PIPE_READMODE_BYTE
    private const uint PipeWait = 0x00000000;            // PIPE_WAIT

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        public bool bInheritHandle;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafePipeHandle CreateNamedPipe(
        string lpName, uint dwOpenMode, uint dwPipeMode, uint nMaxInstances,
        uint nOutBufferSize, uint nInBufferSize, uint nDefaultTimeOut,
        ref SECURITY_ATTRIBUTES lpSecurityAttributes);

    private NamedPipeServerStream? CreatePipe()
    {
        try
        {
            // Key: the default pipe DACL only allows the current user, so sandboxed processes
            // (AppContainer) like Edge/Chrome/Settings cannot connect and the candidate window never
            // pops up. Explicitly open it up here:
            //   - Current user
            //   - ALL APPLICATION PACKAGES (all packaged/sandboxed apps, e.g. Edge)
            //   - Restricted code (some services / managed processes)
            var ps = new PipeSecurity();
            var curUser = WindowsIdentity.GetCurrent().User;
            if (curUser != null)
                ps.AddAccessRule(new PipeAccessRule(curUser, PipeAccessRights.ReadWrite, AccessControlType.Allow));
            ps.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier("S-1-15-2-1"), // ALL APPLICATION PACKAGES
                PipeAccessRights.ReadWrite, AccessControlType.Allow));
            ps.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.RestrictedCodeSid, null),
                PipeAccessRights.ReadWrite, AccessControlType.Allow));

            // This SDK preview lacks the NamedPipeServerStream overload that takes a PipeSecurity,
            // so we manually create the pipe (with DACL) via CreateNamedPipeW and wrap it into a stream.
            byte[] sd = ps.GetSecurityDescriptorBinaryForm();
            var sa = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>() };
            GCHandle h = GCHandle.Alloc(sd, GCHandleType.Pinned);
            sa.lpSecurityDescriptor = h.AddrOfPinnedObject();
            try
            {
                string fullName = _pipeName.StartsWith(@"\\.\pipe\", StringComparison.OrdinalIgnoreCase)
                    ? _pipeName : @"\\.\pipe\" + _pipeName;
                SafePipeHandle handle = CreateNamedPipe(
                    fullName,
                    PipeAccessDuplex | FileFlagOverlapped,
                    PipeTypeByte | PipeReadmodeByte | PipeWait,
                    1, 4096, 4096, 0, ref sa);
                if (handle.IsInvalid) return null;
                return new NamedPipeServerStream(PipeDirection.InOut, false, false, handle);
            }
            finally { h.Free(); }
        }
        catch (Exception)
        {
            return null;
        }
    }

    private bool WaitForClient(NamedPipeServerStream pipe)
    {
        try
        {
            pipe.WaitForConnection();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void ServeOne(NamedPipeServerStream pipe)
    {
        try
        {
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 256, leaveOpen: true);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 256, leaveOpen: true)
            {
                AutoFlush = true,
                NewLine = "\n",
            };

            // Read requests line by line
            string? line;
            while (_running && (line = reader.ReadLine()) != null)
            {
                if (line.Length == 0) continue;
                if (line[0] == '@')
                {
                    HandleCommand(line);
                    continue; // Commands produce no response
                }

                // Query engine candidates
                var cands = _query(line);
                writer.Write(string.Join("\t", cands));
                writer.Write("\n");
            }
        }
        catch (Exception)
        {
        // Client disconnected or errored: ignore and wait for the next connection
        }
    }

    private void HandleCommand(string line)
    {
        var parts = line.Split('\t');
        if (parts.Length == 0) return;

        if (parts[0] == "@SHOW" && parts.Length >= 8 && OnShowCandidates != null)
        {
            var req = new ShowRequest();
            if (!int.TryParse(parts[1], out req.X)) return;
            if (!int.TryParse(parts[2], out req.Y)) return;
            req.Locked = parts[3] == "1";
            if (!int.TryParse(parts[4], out req.Total)) return;
            if (!int.TryParse(parts[5], out req.PageIndex)) return;
            if (!int.TryParse(parts[6], out req.PageSize)) return;
            req.Pinyin = parts[7];
            for (int i = 8; i < parts.Length; i++)
            {
                if (parts[i].Length > 0)
                    req.Candidates.Add(parts[i]);
            }
            OnShowCandidates(req);
        }
        else if (parts[0] == "@HIDE")
        {
            OnHideCandidates?.Invoke();
        }
        else if (parts[0] == "@LEARN" && parts.Length >= 3)
        {
            // Commit learning / frequency adjustment: record pinyin -> word
            OnLearn?.Invoke(parts[1], parts[2]);
        }
    }
}
