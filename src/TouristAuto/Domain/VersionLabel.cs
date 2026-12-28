using System;

namespace TouristAuto.Domain;

/// <summary>
/// The plugin version in the main window title ("TouristAuto v0.1.0.0"), as other plugins show theirs. The window id
/// after "###" does not change with the version, so the game keeps the window's place and size across updates.
/// </summary>
public static class VersionLabel
{
    public static string MainWindowTitle(Version? version) => $"TouristAuto v{version?.ToString() ?? "?"}###MainWindow";
}
