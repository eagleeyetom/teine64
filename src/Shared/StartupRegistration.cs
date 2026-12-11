using System;
using System.IO;
using System.Text;

internal static class StartupRegistration
{
    private static string StartupPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Teine64.cmd");

    internal static bool IsEnabled => File.Exists(StartupPath);

    internal static void SetEnabled(bool enabled, string executablePath)
    {
        if (!enabled)
        {
            File.Delete(StartupPath);
            return;
        }

        string command = CreateCommand(executablePath);
        Directory.CreateDirectory(Path.GetDirectoryName(StartupPath)!);
        File.WriteAllText(StartupPath, command, new UTF8Encoding(false));
    }

    internal static string CreateCommand(string executablePath)
    {
        if (!Path.IsPathFullyQualified(executablePath) ||
            executablePath.IndexOfAny(['"', '\r', '\n']) >= 0)
            throw new ArgumentException("Autostart requires an absolute executable path without quotes or newlines.", nameof(executablePath));

        return $"@echo off\r\nchcp 65001 >nul\r\nsetlocal DisableDelayedExpansion\r\nstart \"\" \"{executablePath.Replace("%", "%%")}\"\r\n";
    }
}
