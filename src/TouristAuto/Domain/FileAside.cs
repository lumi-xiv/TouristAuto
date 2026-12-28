using System;
using System.Globalization;
using System.IO;

namespace TouristAuto.Domain;

/// <summary>Keeps a file that cannot be used, before the plugin writes a new one in its place.</summary>
public static class FileAside
{
    /// <summary>Copies the file beside itself (<c>name.invalid-date</c>).</summary>
    /// <param name="copy">Path of the copy, or null when there was no file or it could not be copied.</param>
    /// <returns>True when nothing can be lost by writing the file: it was copied, or there was none.</returns>
    public static bool Copy(string path, DateTime now, out string? copy)
    {
        copy = null;
        try
        {
            if (!File.Exists(path))
            {
                return true;
            }

            var target = path + ".invalid-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            File.Copy(path, target, overwrite: true);
            copy = target;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
