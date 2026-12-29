using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace FlowDesk.Services;

/// <summary>
/// JSON files that survive crashes. A write goes to a temporary file first and then
/// replaces the real one in a single step, keeping the previous version as .bak.
/// </summary>
public static class SafeFile
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static bool Write<T>(string path, T value)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Options)));
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(path)) File.Replace(temp, path, path + ".bak", ignoreMetadataErrors: true);
            else File.Move(temp, path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads the file, or its backup when the file is damaged or missing. A damaged file is
    /// set aside, never overwritten, so nothing in it is lost for good.
    /// </summary>
    public static T? Read<T>(string path, out bool restored) where T : class
    {
        restored = false;
        var existed = File.Exists(path);
        if (existed)
        {
            if (TryParse<T>(path, out var value, out var damaged)) return value;
            if (!damaged) throw new IOException($"{path} could not be opened.");
            try { File.Move(path, $"{path}.damaged-{DateTime.Now:yyyyMMdd-HHmmss-fff}"); } catch (IOException) { }
        }

        if (!TryParse<T>(path + ".bak", out var backup, out _)) return null;
        restored = true;
        return backup;
    }

    public static void Delete(string path)
    {
        foreach (var file in new[] { path, path + ".bak" })
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool TryParse<T>(string path, out T? value, out bool damaged) where T : class
    {
        value = null;
        damaged = false;
        try
        {
            if (!File.Exists(path)) return false;
            value = JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);
            damaged = value == null;
            return value != null;
        }
        catch (JsonException)
        {
            damaged = true;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
