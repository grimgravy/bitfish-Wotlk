# Bitfish 🎣

[![Build Bitfish](https://github.com/grimgravy/bitfish-Wotlk/actions/workflows/build-bitfish.yml/badge.svg)](https://github.com/grimgravy/bitfish-Wotlk/actions/workflows/build-bitfish.yml)

Bitfish is a fish bot that only works for the WotLK 3.3.5a build 12340 client. The bot is reading/writing process memory which means it can run in the background. It does not require any specific key bindings and has several config features such as:

* Timer
* Logout
* Hearthstone
* Nearby player tracker
  * Bot stores player id of close players and if a player id has been too close for too long it will stop the fishing.
* Inventory tracker (stop when inventory is full — ERROR #132 crash fixed)
* Wintergrasp timer
* Auto equip fishing pole
* Interrupt if player moved
* Interrupt if player took damage
* Stop AFK
* Automatic reconnect when logging out and back in with the program open
* Stops fishing when Wow is closed (waits up to 60s for Wow to reopen/reconnect, then stops)
* Fixed ERROR #132 crash when looting the bobber (direct click on the object instead of InteractUnit)
* Session stats: fish caught, fish/hour, last catch, stop count with reason
* Log window in the app (also saved to `bitfish.log`, Open Log button)
* Sound alerts (optional): whisper received, rare+ loot, bot stopped on its own
* Minimize to tray with Start/Stop menu
* Global hotkey Ctrl+F9 to start/stop fishing
* Automatic update check against GitHub releases (also in the tray menu: Check for updates)
* Seasonal icon by calendar event (Santa hat at Christmas, witch hat at Hallow's End, bunny ears at Noblegarden, hearts on Valentine's, party hat on New Year, flames at Midsummer)

### Seasonal icon events

The window and tray icon changes automatically on the in-game WoW calendar holiday dates and goes back to normal when the event ends:

| Event | Dates | Icon |
|---|---|---|
| Feast of Winter Veil (Christmas) | Dec 15 - Jan 2 | Santa hat |
| New Year | Dec 31 - Jan 1 | Party hat with confetti |
| Love is in the Air (Valentine's) | Feb 7-20 | Hearts |
| Noblegarden (Easter) | Easter Sunday + 1 week | Bunny ears |
| Midsummer Fire Festival | Jun 21 - Jul 5 | Flames |
| Hallow's End (Halloween) | Oct 18 - Nov 1 | Witch hat |

## Download

Download the ready-to-use build from the [latest release](https://github.com/grimgravy/bitfish-Wotlk/releases/latest) — no Visual Studio needed. Unzip, start WoW, then run `Bitfish.exe`.

## How to

1. Start WoW and enter world, please wait for loading screen
2. Start Bitfish
3. Hit start fishing

### Options

When clicking the *Start fishing* button, the program will read current option state from UI and use that for the session. The save button saves the option state to `fish-config.json`, which lies in the same folder as the executable. This will make sure the bot remembers the option state after closing the program.

## Building

Clone the repository and open it with Visual Studio. Make sure to manually add references to `BlackMagic.dll` and `fasmdll_managed.dll`, both located in the `BlackMagic/` folder. Other needed DLL files can be found via NuGet packages.

Or let GitHub compile it for you: open the **Actions** tab > **Build Bitfish** > **Run workflow**, then download the **Bitfish-package** artifact when the run finishes. Running it with a tag (for example `v1.2.0`), or pushing a `v*` tag, also publishes a GitHub Release with the zip attached. See [ACTIONS-BUILD.md](ACTIONS-BUILD.md).

## Demo

![GUI](bitfish-demo.gif "GUI")

## Disclaimer

I made this for fun and educational purposes only. I do not recommend using it because it will get you banned.
