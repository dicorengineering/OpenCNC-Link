using System.IO;
using Microsoft.Win32;

namespace OpenCnc.Desktop;

internal static class SignInStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Entry = "OpenCNCLink";

    public static string? RegisteredCommand()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(Entry) as string;
    }

    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (!enabled)
        {
            key.DeleteValue(Entry, throwOnMissingValue: false);
            return;
        }

        var exe = Environment.ProcessPath;
        if (exe is null || !string.Equals(Path.GetFileName(exe), "OpenCnc.Desktop.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Run OpenCnc.Desktop.exe from its permanent installation or portable location before enabling startup.");
        var command = $"\"{exe}\" --startup";
        if (command.Length > 260) throw new InvalidOperationException("Move the portable app to a shorter path before enabling startup.");
        key.SetValue(Entry, command, RegistryValueKind.String);
    }

    internal static void RestoreCommand(string? original)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (original == null) key.DeleteValue(Entry, throwOnMissingValue: false);
        else key.SetValue(Entry, original, RegistryValueKind.String);
    }
}
