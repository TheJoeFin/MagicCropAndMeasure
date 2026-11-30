using Microsoft.Win32;
using System.IO;

namespace MagickCrop.Services;

internal static class AppProfile
{
    internal static string? OverrideRoot { get; } = ReadOverride();

    internal static string DataRoot { get; } = OverrideRoot ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MagickCrop");

    internal static void IsolateFileDialog(CommonItemDialog dialog)
    {
        if (OverrideRoot is not { } root)
            return;
        dialog.AddToRecent = false;
        dialog.InitialDirectory = root;
        dialog.ClientGuid = new("6B10FC9B-144F-441D-BCDF-3C136FB78F18");
    }

    private static string? ReadOverride()
    {
        string? path = Environment.GetEnvironmentVariable("MAGICKCROP_PROFILE_ROOT");
        if (string.IsNullOrWhiteSpace(path))
            return null;
        if (!Path.IsPathFullyQualified(path))
            throw new InvalidOperationException("MAGICKCROP_PROFILE_ROOT must be an absolute path.");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }
}
