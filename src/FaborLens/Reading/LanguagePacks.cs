using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace FaborLens;

internal enum PackInstallResult { Installed, Cancelled, Failed }

/// <summary>
/// Installs the Windows language packs the built-in text reader needs. Windows only lets an
/// administrator add one, so the install runs in an elevated PowerShell and Windows shows its
/// usual permission prompt first. Nothing is run unless the user asks for a language.
/// </summary>
internal static class LanguagePacks
{
    /// <summary>The languages Windows offers a text reader for. Only these can be requested.</summary>
    public static readonly (string Tag, string Name)[] Known =
    {
        ("ja-JP", "Japanese"), ("zh-CN", "Chinese (Simplified)"), ("zh-TW", "Chinese (Traditional)"), ("ko-KR", "Korean"),
        ("en-US", "English"), ("fr-FR", "French"), ("de-DE", "German"), ("es-ES", "Spanish"), ("it-IT", "Italian"),
        ("pt-BR", "Portuguese"), ("nl-NL", "Dutch"), ("pl-PL", "Polish"), ("ru-RU", "Russian"), ("tr-TR", "Turkish"),
        ("sv-SE", "Swedish"), ("el-GR", "Greek"), ("ar-SA", "Arabic")
    };

    public static Task<PackInstallResult> InstallAsync(string tag)
    {
        // Only the fixed values above can be installed.
        if (!Known.Any(known => known.Tag == tag)) return Task.FromResult(PackInstallResult.Failed);
        return RunElevatedAsync("Add-WindowsCapability", tag);
    }

    /// <summary>
    /// Removes a language's text reader from Windows. This affects the whole PC: other apps that
    /// read text from the screen lose it too, so the caller must confirm with the user first.
    /// </summary>
    public static Task<PackInstallResult> UninstallAsync(string capabilityTag)
    {
        return IsSafeTag(capabilityTag)
            ? RunElevatedAsync("Remove-WindowsCapability", capabilityTag)
            : Task.FromResult(PackInstallResult.Failed);
    }

    /// <summary>
    /// The name Windows files a language pack under (such as "ja-JP") for a language the reader
    /// reports as installed (such as "ja"), or null when it cannot be worked out.
    /// </summary>
    public static string? CapabilityTagFor(string installedTag)
    {
        foreach ((string Tag, string Name) known in Known)
        {
            if (string.Equals(known.Tag, installedTag, StringComparison.OrdinalIgnoreCase)) return known.Tag;
        }
        // A full tag such as "en-GB" is already the pack's name.
        if (installedTag.Length == 5 && installedTag[2] == '-' && IsSafeTag(installedTag)) return installedTag;
        foreach ((string Tag, string Name) known in Known)
        {
            if (string.Equals(LanguageCodes.Google(known.Tag), LanguageCodes.Google(installedTag), StringComparison.OrdinalIgnoreCase))
                return known.Tag;
        }
        return null;
    }

    /// <summary>The tag becomes part of a command line, so only letters, digits and hyphens are allowed.</summary>
    private static bool IsSafeTag(string tag) =>
        tag.Length >= 2 && tag.Length <= 20 && tag.All(c => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-');

    private static async Task<PackInstallResult> RunElevatedAsync(string command, string tag)
    {
        // The full path, so a different "powershell" earlier on the PATH can never be run elevated.
        string powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var start = new ProcessStartInfo(powershell)
        {
            Arguments = "-NoProfile -NonInteractive -Command \"" + command + " -Online -Name 'Language.OCR~~~"
                        + tag + "~0.0.1.0' -ErrorAction Stop\"",
            Verb = "runas", // asks Windows for administrator rights
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        try
        {
            using Process? process = Process.Start(start);
            if (process == null) return PackInstallResult.Failed;
            await process.WaitForExitAsync();
            return process.ExitCode == 0 ? PackInstallResult.Installed : PackInstallResult.Failed;
        }
        catch (Win32Exception)
        {
            return PackInstallResult.Cancelled; // the permission prompt was declined
        }
        catch (InvalidOperationException)
        {
            return PackInstallResult.Failed;
        }
    }
}
