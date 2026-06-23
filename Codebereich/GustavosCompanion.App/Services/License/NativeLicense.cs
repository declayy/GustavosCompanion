using System.Reflection;
using System.Runtime.InteropServices;

namespace GustavosCompanion.App.Services.License;

/// Thin P/Invoke wrapper around gc_auth.dll (shared native auth core).
/// The DLL is embedded as a resource and extracted to a temp folder on first call.
/// If it is missing or errors, methods return null → validation is fail-closed.
internal static class NativeLicense
{
    // ── Self-loading from embedded resource ───────────────────────────────────
    static NativeLicense() =>
        NativeLibrary.SetDllImportResolver(typeof(NativeLicense).Assembly, ResolveNative);

    private static IntPtr _nativeHandle;
    private static readonly object _loadGate = new();

    private static IntPtr ResolveNative(string name, Assembly asm, DllImportSearchPath? path)
    {
        if (!name.StartsWith("gc_auth", StringComparison.OrdinalIgnoreCase))
            return IntPtr.Zero;
        lock (_loadGate)
        {
            if (_nativeHandle != IntPtr.Zero) return _nativeHandle;
            _nativeHandle = LoadEmbedded(asm);
            return _nativeHandle;
        }
    }

    private static IntPtr LoadEmbedded(Assembly asm)
    {
        try
        {
            byte[]? dll = ReadResource(asm, "gc_auth.dll") ?? ScanForPe(asm);
            if (dll == null || dll.Length < 1024) return IntPtr.Zero;

            var dir  = Path.Combine(Path.GetTempPath(), "gc_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "gc_auth.dll");
            File.WriteAllBytes(file, dll);
            var handle = NativeLibrary.Load(file);
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            { try { Directory.Delete(dir, true); } catch { } };
            return handle;
        }
        catch { return IntPtr.Zero; }
    }

    private static byte[]? ReadResource(Assembly asm, string suffix)
    {
        var name = Array.Find(asm.GetManifestResourceNames(),
            n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        if (name == null) return null;
        using var s  = asm.GetManifestResourceStream(name);
        if (s == null) return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static byte[]? ScanForPe(Assembly asm)
    {
        foreach (var name in asm.GetManifestResourceNames())
        {
            using var s  = asm.GetManifestResourceStream(name);
            if (s == null) continue;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            var b = ms.ToArray();
            if (b.Length > 1024 && b[0] == 'M' && b[1] == 'Z') return b;
        }
        return null;
    }

    // ── P/Invoke ──────────────────────────────────────────────────────────────
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct GcAuthResult
    {
        public int isValid;
        public int isOffline;
        public int tier;
        public long expiresUnix;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]  public string username;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 4096)] public string token;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]  public string error;
    }

    [DllImport("gc_auth.dll", CharSet = CharSet.Unicode)]
    private static extern int gc_get_hwid([Out] char[] buffer, int len);

    [DllImport("gc_auth.dll", CharSet = CharSet.Unicode)]
    private static extern int gc_validate(string licenseKey, string? cachedToken, string apiBase,
                                          string? product, out GcAuthResult result);

    // ── Public API ────────────────────────────────────────────────────────────
    private static bool? _available;
    public static bool Available
    {
        get
        {
            if (_available.HasValue) return _available.Value;
            try { var b = new char[33]; gc_get_hwid(b, b.Length); _available = true; }
            catch { _available = false; }
            return _available.Value;
        }
    }

    public static string? GetHwid()
    {
        if (!Available) return null;
        try
        {
            var b = new char[64];
            int n = gc_get_hwid(b, b.Length);
            return n > 0 ? new string(b, 0, Math.Min(n, 64)).TrimEnd('\0') : null;
        }
        catch { return null; }
    }

    public static LicenseResult? Validate(string key, string? cachedToken, string apiBase, string? product)
    {
        if (!Available) return null;
        try
        {
            if (gc_validate(key, cachedToken, apiBase, product, out var r) != 0) return null;
            return Map(r);
        }
        catch { return null; }
    }

    private static LicenseResult Map(GcAuthResult r)
    {
        if (r.isValid == 0)
            return LicenseResult.Failure(
                string.IsNullOrEmpty(r.error) ? "Lizenz ungültig." : r.error.TrimEnd('\0'));

        var tier = r.tier is >= 0 and <= 2 ? (LicenseTier)r.tier : LicenseTier.None;
        DateTime? exp = r.expiresUnix > 0
            ? DateTimeOffset.FromUnixTimeSeconds(r.expiresUnix).UtcDateTime : null;
        return LicenseResult.Success(
            tier, (r.username ?? "").TrimEnd('\0'), exp,
            (r.token ?? "").TrimEnd('\0'), r.isOffline != 0);
    }
}
