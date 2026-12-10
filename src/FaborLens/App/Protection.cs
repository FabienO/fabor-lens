using System;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FaborLens;

/// <summary>
/// Encrypts data with Windows DPAPI for the signed-in user, so API keys and remembered screen
/// text are not readable from a copied, backed-up or synced file. Another Windows account, or
/// another PC, cannot decrypt them. Programs running as the same user still can.
/// </summary>
internal static class Protection
{
    // Not a secret. It only keeps this app's blobs from being interchangeable with other apps'.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("FaborLens.v1");

    public static byte[] Protect(byte[] data) =>
        ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);

    public static byte[] Unprotect(byte[] data) =>
        ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);

    /// <summary>Encrypts text to base64. Empty text stays empty.</summary>
    public static string ProtectText(string? text) =>
        string.IsNullOrEmpty(text) ? "" : Convert.ToBase64String(Protect(Encoding.UTF8.GetBytes(text)));

    /// <summary>Decrypts text made by ProtectText. Returns "" when it cannot be decrypted, for example on another PC.</summary>
    public static string UnprotectText(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        try
        {
            return Encoding.UTF8.GetString(Unprotect(Convert.FromBase64String(stored)));
        }
        catch (Exception ex) when (ex is FormatException || ex is CryptographicException)
        {
            return "";
        }
    }

    /// <summary>True for the errors that reading or writing the app's own files can reasonably raise.</summary>
    public static bool IsStorageError(Exception ex) =>
        ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException
        || ex is CryptographicException || ex is JsonException || ex is NotSupportedException;
}

internal static class AtomicFile
{
    /// <summary>Writes through a temporary file, so a crash part-way never leaves a half-written file.</summary>
    public static void Write(string path, byte[] bytes)
    {
        string temporary = path + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, true);
    }
}
