namespace GustavosCompanion.App.Services.License;

public enum LicenseTier { None, Basic, Pro }

public class LicenseResult
{
    public bool         IsValid      { get; init; }
    public LicenseTier  Tier         { get; init; }
    public string?      Username     { get; init; }
    public DateTime?    ExpiresAt    { get; init; }
    public string?      ErrorMessage { get; init; }
    public string?      Token        { get; init; }
    public bool         IsOffline    { get; init; }

    public static LicenseResult Failure(string reason) =>
        new() { IsValid = false, ErrorMessage = reason };

    public static LicenseResult Success(
        LicenseTier tier, string username, DateTime? expiresAt,
        string? token = null, bool isOffline = false) =>
        new() { IsValid = true, Tier = tier, Username = username,
                ExpiresAt = expiresAt, Token = token, IsOffline = isOffline };
}
