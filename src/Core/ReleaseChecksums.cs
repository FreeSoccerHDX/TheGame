using System;
using System.IO;
using System.Security.Cryptography;

namespace Gnomeworks.Core;

/// <summary>
/// 0.43: SHA-256 checks of the in-game updater. Every release carries SHA256SUMS ("&lt;sha256&gt;  &lt;asset&gt;" per line,
/// tools/build_release.ps1); GitHub also gives a "digest" ("sha256:...") per asset. A download whose checksum is
/// missing or different is not installed. Godot-free (CoreTests).
/// </summary>
public static class ReleaseChecksums
{
    public const string SumsAsset = "SHA256SUMS";

    public const string TextMissing = "Das Release hat keine Prüfsumme (SHA256SUMS) – Update abgebrochen.";
    public const string TextMismatch = "Die Prüfsumme des Downloads stimmt nicht – die Datei ist beschädigt oder verändert. Update abgebrochen.";

    /// <summary>The checksum of <paramref name="asset"/> in a SHA256SUMS text ("hash  name" or "hash *name"), lower case, or null.</summary>
    public static string Find(string sumsText, string asset)
    {
        if (string.IsNullOrEmpty(sumsText) || string.IsNullOrEmpty(asset)) return null;
        foreach (string raw in sumsText.Split('\n'))
        {
            string line = raw.Trim().TrimEnd('\r');
            int space = line.IndexOf(' ');
            if (space != 64) continue;
            string hash = line[..64];
            string name = line[64..].TrimStart();
            if (name.StartsWith('*')) name = name[1..];
            if (IsHex(hash) && string.Equals(name, asset, StringComparison.OrdinalIgnoreCase)) return hash.ToLowerInvariant();
        }
        return null;
    }

    /// <summary>"sha256:&lt;hex&gt;" (GitHub's asset digest) → hex lower case, else null.</summary>
    public static string FromDigest(string digest)
    {
        if (string.IsNullOrEmpty(digest) || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return null;
        string hex = digest[7..].Trim();
        return hex.Length == 64 && IsHex(hex) ? hex.ToLowerInvariant() : null;
    }

    public static string OfFile(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    /// <summary>True when the file's SHA-256 equals <paramref name="expected"/> (hex, any case).</summary>
    public static bool Matches(string path, string expected) =>
        !string.IsNullOrEmpty(expected) && string.Equals(OfFile(path), expected.Trim(), StringComparison.OrdinalIgnoreCase);

    static bool IsHex(string s)
    {
        if (s.Length != 64) return false;
        foreach (char c in s)
        {
            if (!Uri.IsHexDigit(c)) return false;
        }
        return true;
    }
}
