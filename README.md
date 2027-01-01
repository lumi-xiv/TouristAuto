# TouristAuto

A Dalamud plugin for Final Fantasy XIV that helps you complete the sightseeing log, up to doing it for you: it picks the vistas that are open, travels to them and performs the emote.

![Numbered points and coloured lines drawn along the front of a tower in Kugane](docs/images/route.jpg)

*Part of the route of vista #168, Shiokaze Hostelry, with its 51 jumps: green lines are walked, yellow lines are jumped.*

> [!WARNING]
> TouristAuto can move your character on its own. Square Enix forbids third-party tools, and automation can get your account suspended or banned. Use it at your own risk, and stay in front of the game while it runs.

## What it does

- Shows when each vista is available (Eorzea time and weather), with countdowns
- Warns you before a vista opens or closes, in the chat or with a Windows notification
- Travels to a vista when you press **Go**, and performs its emote
- Runs a **tour** of the vistas you have not done, in an order that follows their time and weather
- Plays recorded routes for the vistas that need jumps
- Adds markers for the A Realm Reborn vistas, and hides the vistas you have not unlocked yet

All 340 vistas were reached and checked in game with version 0.1.0.0, on one computer running at about 50 fps.

### The list of vistas

![The main window, with the vista #002 open: its emote, its time, its weather and when it opens next](docs/images/main.jpg)

*The yellow line is a test mode, where vistas already done count as not done.*

### Jump puzzles

![The jump puzzles window: seven vistas with their zone, number of jumps, tries and a Go button](docs/images/jump-puzzles.jpg)

### Alerts

![The notification settings, and below them two examples of alerts in the chat](docs/images/notifications.jpg)

## Installation

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this address, click **+**, then save:

   ```text
   https://raw.githubusercontent.com/lumi-xiv/DalamudPlugins/main/pluginmaster.json
   ```

3. Type `/xlplugins`, search for **TouristAuto** and install it.
4. Type `/tauto plugins`: it shows the other plugins it needs, and installs the missing ones.

## Other plugins it needs

| Plugin | | What for |
| --- | --- | --- |
| [MappingTheRealm](https://github.com/PunishXIV/MappingTheRealm) | required | the trips to the vistas, and walking the recorded jump routes |
| [Lifestream](https://github.com/NightmareXIV/Lifestream) | recommended | the aethernet in cities; 16 vistas cannot be reached without it |
| [NotificationMaster](https://github.com/NightmareXIV/NotificationMaster) | optional | Windows notifications |

`/tauto plugins` shows which ones are missing:

![The plugins window: two plugins found, NotificationMaster missing with a button to install it](docs/images/plugins.jpg)

## Commands

`/tauto` is short for `/touristauto`.

| Command | |
| --- | --- |
| `/tauto` | open the sightseeing log window |
| `/tauto tour` | open the automatic tour |
| `/tauto puzzles` | open the jump puzzles |
| `/tauto plugins` | list the plugins it works with |
| `/tauto report` | open the report window, useful when something fails |

## Good to know

- Entering a duty, or pressing Stop, ends a tour.
- Jumps depend on the frame rate. Below 25 fps the plugin refuses to jump. Frame rates between 25 and 45, and above 51, have not been tested.
- A tour can keep the screen on: with the screen off, the game may slow down and miss its jumps.
- Turn off TouristMod while you use TouristAuto: both watch the same function of the game.

## Credits

TouristAuto is based on the work of:

- **Anna**, who wrote the original Tourist
- **foophoof**, who maintains [Tourist](https://github.com/foophoof/Tourist)
- **alydev**, who wrote [TouristMod](https://github.com/alydevs/TouristMod), the version this one started from

The weather forecast is ported from [FFXIVWeather.Lumina](https://github.com/karashiiro/FFXIVWeather.Lumina) by karashiiro (MIT).

If you only want to know when vistas are open, without any automation, use the original Tourist: it is in the official plugin list.

## Support

TouristAuto is free. If you like it, you can [leave a tip on Ko-fi](https://ko-fi.com/lumi_xiv). Tips unlock nothing: everyone gets the same plugin.

## Licence

[EUPL-1.2](LICENSE), like the projects it comes from.

FINAL FANTASY XIV © SQUARE ENIX. This project is not affiliated with Square Enix.
