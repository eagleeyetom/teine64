using System;
using System.IO;
using System.Runtime.InteropServices;

internal static class StartMenuShortcut
{
    private static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Teine64.lnk");

    internal static void CreateForInstalledApp(string executablePath) =>
        Create(executablePath, ShortcutPath);

    internal static void RemoveForInstalledApp() =>
        Remove(ShortcutPath);

    internal static void Create(string executablePath, string shortcutPath)
    {
        if (!Path.IsPathFullyQualified(executablePath))
            throw new ArgumentException("The executable path must be absolute.", nameof(executablePath));
        if (!Path.IsPathFullyQualified(shortcutPath))
            throw new ArgumentException("The shortcut path must be absolute.", nameof(shortcutPath));

        Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath)!);
        object? shell = null;
        object? shortcut = null;
        try
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
            shell = Activator.CreateInstance(shellType)
                ?? throw new InvalidOperationException("Could not create the Windows Script Host shell object.");
            dynamic shellDispatch = shell;
            shortcut = shellDispatch.CreateShortcut(shortcutPath);
            dynamic link = shortcut;
            link.TargetPath = executablePath;
            link.WorkingDirectory = Path.GetDirectoryName(executablePath);
            link.IconLocation = $"{executablePath},0";
            link.Description = "Teine64";
            link.Save();
        }
        finally
        {
            ReleaseComObject(shortcut);
            ReleaseComObject(shell);
        }
    }

    internal static void Remove(string shortcutPath)
    {
        if (File.Exists(shortcutPath))
            File.Delete(shortcutPath);
    }

    private static void ReleaseComObject(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
            Marshal.FinalReleaseComObject(value);
    }
}
