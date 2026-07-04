using System.Security.Cryptography;
using System.Text;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Windows DPAPI wrapper for protecting sensitive strings at rest.
/// Encrypted values are bound to the current Windows user account (CurrentUser scope).
/// Encrypted output is prefixed with "DPAPI:" so unencrypted legacy values can be
/// detected and re-encrypted transparently on first load.
/// </summary>
public static class DataSecrets
{
    private const string Prefix = "DPAPI:";

    /// Encrypt a plaintext string. Returns the original string if DPAPI is unavailable.
    public static string Protect(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext)) return plaintext;
        if (IsProtected(plaintext)) return plaintext; // already encrypted

        try
        {
            var bytes     = Encoding.UTF8.GetBytes(plaintext);
            var encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
            return Prefix + Convert.ToBase64String(encrypted);
        }
        catch
        {
            return plaintext; // DPAPI unavailable (e.g. sandbox) — return as-is
        }
    }

    /// Decrypt a DPAPI-protected string. Returns the original string if not encrypted.
    public static string Unprotect(string value)
    {
        if (!IsProtected(value)) return value; // plaintext or empty

        try
        {
            var base64    = value[Prefix.Length..];
            var encrypted = Convert.FromBase64String(base64);
            var decrypted = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(decrypted);
        }
        catch
        {
            return value; // decryption failed — return raw (handles cross-user/migration edge cases)
        }
    }

    public static bool IsProtected(string value) =>
        !string.IsNullOrEmpty(value) && value.StartsWith(Prefix);
}
