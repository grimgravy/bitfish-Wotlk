# Bitfish 🎣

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
* Fixed ERROR #132 crash when looting the bobber (direct click on the object instead of InteractUnit)
* Session stats: fish caught, fish/hour, last catch, stop count with reason
* Log window in the app (also saved to `bitfish.log`, Open Log button)
* Sound alerts (optional): whisper received, rare+ loot, bot stopped on its own
* Minimize to tray with Start/Stop menu
* Global hotkey Ctrl+F9 to start/stop fishing
* Seasonal icon by calendar event (Santa hat at Christmas, witch hat at Hallow's End, bunny ears at Noblegarden, hearts on Valentine's, party hat on New Year, flames at Midsummer)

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

## Demo

![GUI](bitfish-demo.gif "GUI")

## Disclaimer

I made this for fun and educational purposes only. I do not recommend using it because it will get you banned.
