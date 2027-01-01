using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Gnomeworks.Game;

/// <summary>
/// Shared System.Text.Json settings and helpers of the game core (pure C#).
/// Data files: camelCase names, read case-insensitively, comments and trailing commas allowed.
/// </summary>
internal static class GameJson
{
    /// <summary>Options for reading data files and saves.</summary>
    public static readonly JsonSerializerOptions Read = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Options for writing saves (compact, camelCase).</summary>
    public static readonly JsonSerializerOptions Write = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    /// <summary>Options for writing small human-readable saves (indented, camelCase).</summary>
    public static readonly JsonSerializerOptions WriteIndented = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public static readonly JsonDocumentOptions Document = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Reads a data list that is either a JSON array or an object holding the array under
    /// <paramref name="wrapperKey"/> (e.g. {"items": [...]}). Malformed JSON throws
    /// <see cref="JsonException"/>; single entries that cannot be read are skipped and reported
    /// in <paramref name="warnings"/>.
    /// </summary>
    public static List<T> ReadList<T>(string json, string wrapperKey, List<string> warnings) where T : class
    {
        using var doc = JsonDocument.Parse(StripBom(json), Document);
        JsonElement list = doc.RootElement;
        if (list.ValueKind == JsonValueKind.Object)
        {
            bool found = false;
            foreach (var p in list.EnumerateObject())
            {
                if (!string.Equals(p.Name, wrapperKey, StringComparison.OrdinalIgnoreCase)) continue;
                list = p.Value;
                found = true;
                break;
            }
            if (!found) throw new JsonException($"expected an array or an object with \"{wrapperKey}\"");
        }
        if (list.ValueKind != JsonValueKind.Array)
            throw new JsonException($"\"{wrapperKey}\" must be an array");

        var result = new List<T>();
        int index = 0;
        foreach (var element in list.EnumerateArray())
        {
            try
            {
                var value = element.Deserialize<T>(Read);
                if (value != null) result.Add(value);
                else warnings?.Add($"{wrapperKey}[{index}]: null entry skipped");
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException)
            {
                warnings?.Add($"{wrapperKey}[{index}]: {e.Message}");
            }
            index++;
        }
        return result;
    }

    /// <summary>Control characters and invisible format characters (direction marks, zero width): not allowed in names, they would let a name imitate another one.</summary>
    public static bool IsInvisible(char c) =>
        char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format;

    /// <summary>Strips a UTF-8 byte order mark that survived decoding.</summary>
    public static string StripBom(string text) =>
        string.IsNullOrEmpty(text) || text[0] != '﻿' ? text ?? "" : text.Substring(1);

    /// <summary>
    /// Atomic file write (concept 17): bytes go to "path.tmp", which is flushed to disk and
    /// checked by <paramref name="validate"/> (reads the temp file back) before it replaces the target.
    /// A failed validation deletes the temp file and throws; the old file stays untouched.
    /// </summary>
    public static void WriteAtomic(string path, byte[] bytes, Action<string> validate)
    {
        string tmp = path + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            validate?.Invoke(tmp);
            SaveWriter.Commit(tmp, path); // retries while something else reads the old file
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    public static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
