using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace FaborLens;

/// <summary>Turns text such as "Ctrl+Alt+S" into the values Windows needs to register a hotkey.</summary>
internal static class Hotkey
{
    public static bool TryParse(string? text, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        foreach (string raw in text.Split('+'))
        {
            string part = raw.Trim();
            if (part.Length == 0) continue;
            switch (part.ToLowerInvariant())
            {
                case "ctrl": case "control": modifiers |= Native.MOD_CONTROL; continue;
                case "alt": modifiers |= Native.MOD_ALT; continue;
                case "shift": modifiers |= Native.MOD_SHIFT; continue;
                case "win": case "windows": modifiers |= Native.MOD_WIN; continue;
            }

            string key = part.ToUpperInvariant();
            if (key.Length == 1 && ((key[0] >= 'A' && key[0] <= 'Z') || (key[0] >= '0' && key[0] <= '9')))
            {
                virtualKey = key[0];
            }
            else if (key.Length >= 2 && key[0] == 'F' && int.TryParse(key.Substring(1), out int n) && n >= 1 && n <= 12)
            {
                virtualKey = (uint)(0x70 + n - 1);
            }
            else
            {
                return false;
            }
        }

        // A hotkey with no modifier would swallow ordinary typing.
        return virtualKey != 0 && modifiers != 0;
    }
}

/// <summary>Adds or removes the app from the list Windows runs at sign-in (current user only).</summary>
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "FaborLens";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey, false);
                return key?.GetValue(ValueName) != null;
            }
            catch (Exception ex) when (IsRegistryError(ex)) { return false; }
        }
    }

    /// <summary>Best effort: read IsEnabled afterwards to see whether the change took.</summary>
    public static void Set(bool enabled)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (key == null) return;
            if (enabled)
            {
                // The path is quoted so that a folder name with spaces cannot be read as a different program.
                string? exe = Environment.ProcessPath;
                if (exe != null) key.SetValue(ValueName, "\"" + exe + "\" --minimized");
            }
            else
            {
                key.DeleteValue(ValueName, false);
            }
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            // Left as it was; the caller shows the real state.
        }
    }

    private static bool IsRegistryError(Exception ex) =>
        ex is SecurityException || ex is UnauthorizedAccessException || ex is IOException;
}
