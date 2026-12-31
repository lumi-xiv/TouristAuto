using System;
using TouristAuto.Domain;
using Xunit;

namespace TouristAuto.Tests;

public class VersionLabelTests
{
    [Fact]
    public void The_window_title_shows_the_plugin_version()
    {
        Assert.Equal("TouristAuto v0.1.0.0###TouristAutoMainWindow", VersionLabel.MainWindowTitle(new Version(0, 1, 0, 0)));
    }

    [Fact]
    public void An_unknown_version_is_shown_as_such()
    {
        Assert.Equal("TouristAuto v?###TouristAutoMainWindow", VersionLabel.MainWindowTitle(null));
    }
}
