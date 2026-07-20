using Newtonsoft.Json;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace GustavosCompanion.App.Services;

/// Manages the Unity companion process: process launch, HWND embedding, Named Pipe IPC.
public sealed class UnityBridge : IDisposable
{
    // ── Win32 ─────────────────────────────────────────────────────────────
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] static extern int  SetWindowLong(IntPtr hwnd, int idx, int val);
    [DllImport("user32.dll")] static extern bool MoveWindow(IntPtr hwnd, int x, int y, int w, int h, bool repaint);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr param);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);

    // Job Object — guarantees Unity dies when WPF dies (even on crash), so no orphan holds the pipe.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string? name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint len);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr param);

    const int GWL_STYLE = -16;
    const int WS_VISIBLE = 0x10000000;
    const int WS_CHILD   = 0x40000000;
    const int WS_POPUP   = unchecked((int)0x80000000);
    const int SW_HIDE    = 0;
    const int SW_SHOW    = 5;

    const int  JobObjectExtendedLimitInformation = 9;
    const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct IO_COUNTERS
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    // ── State ─────────────────────────────────────────────────────────────
    Process?               _process;
    IntPtr                 _unityHwnd;
    IntPtr                 _job;

    NamedPipeClientStream? _pipe;
    StreamWriter?          _writer;
    Thread?                _readerThread;
    bool                   _disposed;

    // Pending ack tracking: msgId → TaskCompletionSource
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _pending = new();
    // StreamWriter is not thread-safe; lock every write (NAudio callback + UI thread may collide)
    private readonly object _writeLock = new();

    public event Action?         Ready;
    public event Action<string>? MessageReceived;
    public event Action?         ProcessExited;
    public bool                  IsReady { get; private set; }

    // ── Start ─────────────────────────────────────────────────────────────
    public async Task StartAsync(IntPtr containerHwnd, int w, int h, CancellationToken ct = default)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "UnityPlayer", "GustavosCompanion3D.exe");
        if (!File.Exists(exe))
            throw new FileNotFoundException("Unity player not found.", exe);

        // Clear any orphaned Unity processes from a previous crashed session — they hold the
        // named pipe and would otherwise block this launch ("Alle Pipeinstanzen sind ausgelastet").
        KillOrphanedUnity();

        _process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName        = exe,
                Arguments       = $"-screen-width {w} -screen-height {h} -popupwindow",
                WorkingDirectory = Path.GetDirectoryName(exe)!,
                UseShellExecute  = false,
            },
            EnableRaisingEvents = true,
        };
        _process.Exited += (_, _) =>
        {
            if (_disposed) return;
            IsReady = false;
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => ProcessExited?.Invoke());
        };
        _process.Start();

        // Bind Unity to a kill-on-close job so it can never outlive WPF (crash-safe orphan prevention).
        SetupKillOnCloseJob();

        // Wait for Unity to show a window (up to 20 s)
        _unityHwnd = await WaitForWindowAsync(_process.Id, ct);

        // Reparent Unity into our HwndHost container
        SetParent(_unityHwnd, containerHwnd);
        SetWindowLong(_unityHwnd, GWL_STYLE, WS_CHILD | WS_VISIBLE);
        MoveWindow(_unityHwnd, 0, 0, w, h, true);

        // Connect Named Pipe
        _pipe = new NamedPipeClientStream(".", "GustavosCompanion3D",
            PipeDirection.InOut, PipeOptions.Asynchronous);
        await _pipe.ConnectAsync(15_000, ct);

        _writer = new StreamWriter(_pipe, Encoding.UTF8) { AutoFlush = true };

        _readerThread = new Thread(ReadLoop) { IsBackground = true, Name = "UnityPipeReader" };
        _readerThread.Start();
    }

    // ── Orphan prevention ─────────────────────────────────────────────────
    static void KillOrphanedUnity()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("GustavosCompanion3D"))
            {
                try { p.Kill(); p.WaitForExit(2000); } catch { }
                p.Dispose();
            }
        }
        catch { }
    }

    void SetupKillOnCloseJob()
    {
        try
        {
            _job = CreateJobObject(IntPtr.Zero, null);
            if (_job == IntPtr.Zero) return;

            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
            {
                BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
                {
                    LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                }
            };
            int len = Marshal.SizeOf(info);
            IntPtr ptr = Marshal.AllocHGlobal(len);
            try
            {
                Marshal.StructureToPtr(info, ptr, false);
                SetInformationJobObject(_job, JobObjectExtendedLimitInformation, ptr, (uint)len);
                AssignProcessToJobObject(_job, _process!.Handle);
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }
        catch { /* job objects unavailable — Dispose() still kills on graceful exit */ }
    }

    // ── Resize / Visibility ───────────────────────────────────────────────
    public void Resize(int w, int h)
    {
        if (_unityHwnd != IntPtr.Zero) MoveWindow(_unityHwnd, 0, 0, w, h, true);
    }

    public void SetVisible(bool visible)
    {
        if (_unityHwnd != IntPtr.Zero) ShowWindow(_unityHwnd, visible ? SW_SHOW : SW_HIDE);
    }

    // ── DAZ character loading ─────────────────────────────────────────────

    /// Load a DAZ Genesis 9 character by prefab name or path.
    /// Path can be: a prefab name in Resources, or full path to an AssetBundle.
    public void LoadDazCharacter(string pathOrName)
        => Send(new { cmd = "loadDaz", path = pathOrName });

    /// Load a VRM file (legacy / fallback path).
    public void LoadVrm(string path)
        => Send(new { cmd = "loadVrm", path });

    /// Send real-time lip-sync amplitude (0-1) to Unity.
    /// High-frequency (~20Hz) — fire-and-forget, avoids JsonConvert allocation on the hot path.
    public void SendLipSync(float amp)
    {
        if (_writer == null || _disposed) return;
        var a = Math.Clamp(amp, 0f, 1f).ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        try { lock (_writeLock) _writer.WriteLine($"{{\"cmd\":\"lipSync\",\"amp\":{a}}}"); }
        catch { }
    }

    /// Switch the character's active outfit (DAZ mesh visibility groups).
    public void SetOutfit(string outfitName)
        => Send(new { cmd = "setOutfit", outfit = outfitName });

    // ── Send commands ─────────────────────────────────────────────────────

    /// Fire-and-forget send (existing behavior, used by most callers).
    public void Send(object cmd)
    {
        if (_writer == null || _disposed) return;
        try { lock (_writeLock) _writer.WriteLine(JsonConvert.SerializeObject(cmd)); }
        catch { }
    }

    public void SendRaw(string json)
    {
        if (_writer == null || _disposed) return;
        try { lock (_writeLock) _writer.WriteLine(json); }
        catch { }
    }

    /// Sends a command with a unique msgId and waits for Unity to send back {"ack":"<msgId>"}.
    /// Times out after <paramref name="timeoutMs"/> ms and returns false — never throws.
    /// Use for commands where delivery matters (outfit change, scene load, etc.).
    public async Task<bool> SendAndWaitAckAsync(object cmd, int timeoutMs = 5_000)
    {
        if (_writer == null || _disposed) return false;

        var msgId = Guid.NewGuid().ToString("N")[..12];
        var tcs   = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[msgId] = tcs;

        try
        {
            // Wrap the command with a msgId field
            var json = JsonConvert.SerializeObject(cmd);
            var node = Newtonsoft.Json.Linq.JObject.Parse(json);
            node["msgId"] = msgId;
            lock (_writeLock) _writer.WriteLine(node.ToString(Formatting.None));
        }
        catch
        {
            _pending.TryRemove(msgId, out _);
            return false;
        }

        // Wait for ack or timeout
        using var cts = new CancellationTokenSource(timeoutMs);
        cts.Token.Register(() => tcs.TrySetResult(false));

        return await tcs.Task;
    }

    // ── Read loop ─────────────────────────────────────────────────────────
    void ReadLoop()
    {
        if (_pipe == null) return;
        try
        {
            using var reader = new StreamReader(_pipe, Encoding.UTF8, leaveOpen: true);
            while (!_disposed)
            {
                var line = reader.ReadLine();
                if (line == null) break;

                // Handle ack inline (reader thread — no UI dispatch needed)
                if (line.Contains("\"ack\""))
                {
                    try
                    {
                        var obj = Newtonsoft.Json.Linq.JObject.Parse(line);
                        var ackId = obj["ack"]?.ToString();
                        if (ackId != null && _pending.TryRemove(ackId, out var tcs2))
                            tcs2.TrySetResult(true);
                        continue;
                    }
                    catch { /* fall through to MessageReceived */ }
                }

                // BeginInvoke: non-blocking, reader thread never waits for UI
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    bool isReady = line.Contains("\"event\"") && line.Contains("\"ready\"");
                    if (isReady) { IsReady = true; Ready?.Invoke(); }
                    else MessageReceived?.Invoke(line);
                });
            }
        }
        catch when (_disposed) { }
        catch (Exception ex) { Debug.WriteLine($"[UnityBridge] Reader: {ex.Message}"); }
    }

    // ── Window discovery ──────────────────────────────────────────────────
    static async Task<IntPtr> WaitForWindowAsync(int pid, CancellationToken ct)
    {
        for (int i = 0; i < 200; i++) // 20 s
        {
            ct.ThrowIfCancellationRequested();
            var hwnd = FindProcessWindow((uint)pid);
            if (hwnd != IntPtr.Zero) return hwnd;
            await Task.Delay(100, ct);
        }
        throw new TimeoutException("Unity window did not appear within 20 s.");
    }

    static IntPtr FindProcessWindow(uint targetPid)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == targetPid && IsWindowVisible(hwnd))
            {
                found = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    // ── IDisposable ───────────────────────────────────────────────────────
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsReady   = false;
        _writer?.Dispose();
        _pipe?.Dispose();
        try { if (_process?.HasExited == false) _process.Kill(); } catch { }
        _process?.Dispose();
        // Closing the job handle also force-kills anything still in it.
        try { if (_job != IntPtr.Zero) { CloseHandle(_job); _job = IntPtr.Zero; } } catch { }
    }
}
