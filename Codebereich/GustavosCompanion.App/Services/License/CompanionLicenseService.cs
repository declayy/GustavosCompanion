namespace GustavosCompanion.App.Services.License;

/// License validation for GustavosCompanion.
/// Delegates all security-critical work to the native gc_auth.dll core.
public sealed class CompanionLicenseService
{
    private const string ApiBase  = "https://broken-shape-80af.declay.workers.dev";
    private const string Product  = "GustavosCompanion";

    private LicenseResult? _current;
    public  LicenseResult? Current => _current;

    /// <summary>
    /// Validate <paramref name="key"/> against the license server.
    /// Pass a previously-stored <paramref name="cachedToken"/> so the native layer can use it
    /// for the ECDSA signature check.  Fail-closed: if gc_auth.dll is missing, returns Failure.
    /// </summary>
    public async Task<LicenseResult> ValidateAsync(string key, string? cachedToken = null)
    {
        var native = await Task.Run(() =>
            NativeLicense.Validate(key, cachedToken, ApiBase, Product));

        if (native != null) { _current = native; return native; }

        _current = LicenseResult.Failure(
            "Sicherheitskomponente (gc_auth.dll) fehlt oder ist blockiert. " +
            "Bitte GustavosCompanion neu installieren.");
        return _current;
    }

    public static string? GetHwid() => NativeLicense.GetHwid();
}
