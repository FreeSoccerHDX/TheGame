using System;
using System.Collections.Generic;

namespace ModularSandbox.Core;

/// <summary>
/// 0.35: names and layout of the release assets (Godot-free, used by the in-game updater, tools/build_release.ps1
/// writes the same names). Every GitHub release carries
///   ModularSandbox-&lt;version&gt;-windows.zip   exported game for Windows x86_64 (ModularSandbox.exe)
///   ModularSandbox-&lt;version&gt;-linux.zip     exported game for Linux x86_64 (ModularSandbox.x86_64)
///   ModularSandbox-&lt;version&gt;.zip           source package for modders (needs Godot .NET and the .NET SDK)
/// A player build contains build_info.txt ("version=…", "platform=…") next to the binary; all files sit below one
/// top-level folder "ModularSandbox/".
/// </summary>
public static class ReleaseAssets
{
    public const string BuildInfoFile = "build_info.txt";
    public const string PackFile = "ModularSandbox.pck";
    public const string Windows = "windows";
    public const string Linux = "linux";

    /// <summary>"windows", "linux" or null (no player build for this OS).</summary>
    public static string CurrentPlatform => OperatingSystem.IsWindows() ? Windows : OperatingSystem.IsLinux() ? Linux : null;

    public static string SourceZip(string version) => $"ModularSandbox-{version}.zip";

    public static string BuildZip(string version, string platform) => $"ModularSandbox-{version}-{platform}.zip";

    /// <summary>The binary the player starts.</summary>
    public static string Binary(string platform) => platform == Windows ? "ModularSandbox.exe" : "ModularSandbox.x86_64";

    /// <summary>Binaries of a build (Windows also ships the console wrapper the server script uses).</summary>
    public static IReadOnlyList<string> Binaries(string platform) =>
        platform == Windows ? new[] { "ModularSandbox.exe", "ModularSandbox.console.exe" } : new[] { "ModularSandbox.x86_64" };

    /// <summary>
    /// Folder with the .NET assemblies and runtime that Godot's .NET export puts next to the binary
    /// (Godot names the Linux one after its platform "linuxbsd").
    /// </summary>
    public static string DotnetFolder(string platform) => $"data_ModularSandbox_{(platform == Linux ? "linuxbsd" : platform)}_x86_64";

    public static string BuildInfoText(string version, string platform) =>
        $"# Modulare Sandbox player build (read by the in-game updater)\nname=ModularSandbox\nversion={version}\nplatform={platform}\n";

    /// <summary>Version and platform from the text of build_info.txt; null parts if missing.</summary>
    public static (string Version, string Platform) ParseBuildInfo(string text)
    {
        string version = null, platform = null;
        foreach (var raw in (text ?? "").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim(), value = line[(eq + 1)..].Trim();
            if (key.Equals("version", StringComparison.OrdinalIgnoreCase)) version = value;
            else if (key.Equals("platform", StringComparison.OrdinalIgnoreCase)) platform = value.ToLowerInvariant();
        }
        return (string.IsNullOrEmpty(version) ? null : version, string.IsNullOrEmpty(platform) ? null : platform);
    }

    /// <summary>
    /// The asset a copy installs: the player build of <paramref name="platform"/>, or the source package when
    /// <paramref name="platform"/> is null (game started from its source folder).
    /// </summary>
    public static string WantedAsset(string version, string platform) =>
        platform == null ? SourceZip(version) : BuildZip(version, platform);
}
