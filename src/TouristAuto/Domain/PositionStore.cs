using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace TouristAuto.Domain;

/// <summary>
/// The player's own positions, by vista number, in a file with the format of Data/vistas.jsonc. A file with a mistake
/// in it is set aside; one that cannot be read for now (held by another program) stays in place, and is never written
/// before it has been read.
/// </summary>
public sealed class PositionStore
{
    private readonly string _path;
    private readonly Dictionary<int, Vector3> _positions = [];
    private bool _read;

    public PositionStore(string path)
    {
        _path = path;
        Problem = Read();
    }

    /// <summary>Why the saved positions could not be used when the plugin started, or null.</summary>
    public string? Problem { get; }

    public int Count => _positions.Count;

    public Vector3? Get(int number) => _positions.TryGetValue(number, out var p) ? p : null;

    /// <returns>Why it was not saved, or null.</returns>
    public string? Set(int number, Vector3 position) => Change(() => _positions[number] = position);

    /// <returns>Why it was not saved, or null.</returns>
    public string? Remove(int number) => Change(() => _positions.Remove(number));

    /// <summary>JSON entries ready to paste into Data/vistas.jsonc.</summary>
    public string Export()
    {
        var sb = new StringBuilder();
        sb.AppendLine("{");
        sb.AppendLine("  \"vistas\": {");
        var lines = _positions.OrderBy(p => p.Key).Select(p => string.Create(CultureInfo.InvariantCulture,
            $"    \"{p.Key}\": {{ \"position\": [{p.Value.X:0.###}, {p.Value.Y:0.###}, {p.Value.Z:0.###}] }}"));
        sb.AppendLine(string.Join("," + Environment.NewLine, lines));
        sb.AppendLine("  }");
        sb.Append('}');
        return sb.ToString();
    }

    private string? Change(Action change)
    {
        if (!_read && Read() is { } problem && !_read)
        {
            return problem;
        }

        change();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, Export());
            File.Move(temporary, _path, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }

    private string? Read()
    {
        string json;
        try
        {
            if (!File.Exists(_path))
            {
                _read = true;
                return null;
            }

            json = File.ReadAllText(_path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"{Path.GetFileName(_path)} cannot be read for now: {e.Message}";
        }

        try
        {
            foreach (var (number, entry) in VistaOverrides.Parse(json))
            {
                if (entry.Position is { } p)
                {
                    _positions[number] = p;
                }
            }

            _read = true;
            return null;
        }
        catch (Exception e)
        {
            _positions.Clear();
            _read = FileAside.Copy(_path, DateTime.Now, out var copy);
            return $"{Path.GetFileName(_path)} is invalid ({e.Message})"
                   + (copy is null ? string.Empty : $", kept as {Path.GetFileName(copy)}");
        }
    }
}
