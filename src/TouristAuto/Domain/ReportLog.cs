using System;
using System.Collections.Generic;
using System.Linq;

namespace TouristAuto.Domain;

public enum ReportLevel
{
    Info,
    Warning,
    Error,
}

public sealed record ReportEntry(DateTimeOffset Time, ReportLevel Level, string Source, string Message);

/// <summary>
/// The plugin's own log, shown in the report window so a player can copy it without digging in /xllog.
/// Capped: the oldest entries are dropped. Thread-safe (IPC callbacks may run off the framework thread).
/// </summary>
public sealed class ReportLog(int capacity = 500)
{
    private readonly Queue<ReportEntry> _entries = new();
    private readonly object _lock = new();

    public int WarningCount
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count(e => e.Level != ReportLevel.Info);
            }
        }
    }

    public void Add(ReportLevel level, string source, string message, DateTimeOffset time)
    {
        lock (_lock)
        {
            _entries.Enqueue(new ReportEntry(time, level, source, message));
            while (_entries.Count > capacity)
            {
                _entries.Dequeue();
            }
        }
    }

    public IReadOnlyList<ReportEntry> Snapshot()
    {
        lock (_lock)
        {
            return _entries.ToArray();
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
        }
    }
}
