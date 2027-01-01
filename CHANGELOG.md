# Changelog

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

For the versions before TouristAuto, see [Tourist](https://github.com/foophoof/Tourist) and [TouristMod](https://github.com/alydevs/TouristMod).

## [0.1.0.4] - 2027-01-01

### Added

- A heart in the title bar of the main window opens my Ko-fi page, if you want to leave a tip. Tips unlock nothing: everyone gets the same plugin

## [0.1.0.3] - 2027-01-01

### Changed

- vnavmesh is no longer needed: its author declared it obsolete, and MappingTheRealm now does its part. "Tour" and "Jump puzzles" work without it. If you keep it enabled, it is still used

## [0.1.0.2] - 2026-12-31

### Fixed

- Main window that could stay invisible when another plugin used the same window name. The route editor, "Tour" and "Jump puzzles" windows are protected in the same way
- These four windows lose their place and size once, with this update

## [0.1.0.1] - 2026-12-28

### Fixed

- Icon missing in the list of installed plugins

## [0.1.0.0] - 2026-12-28

First version of TouristAuto, rewritten from TouristMod.

### Added

- Go: travel to a vista, land, and perform its emote
- Automatic tour of the remaining vistas, following their time and weather, which goes on after most failures
- Recorded routes for the vistas that need jumps, with up to 3 new tries after a fall
- Route recorder and editor, and a window for the jump puzzles
- Exact zone of each vista, read from the game files, so that the emote is performed where it counts
- Check of the 340 vistas, and a report window with the reason of each failure
- List of the plugins it works with, showing which ones are missing
- Option to keep the screen on during a tour

### Changed

- Much smaller: the game data libraries are no longer shipped with the plugin
- Trips go through MappingTheRealm, with vnavmesh as a second try
