# Letter Quest Remastered accessibility mod

Play [Letter Quest: Grimm's Journey Remastered](https://store.steampowered.com/app/373970/) with a screen reader. The mod speaks the menus, map, shop, letter board, battles and chest game through [Prism](https://github.com/ethindp/prism), which sends speech to the screen reader you are running.

This is an unofficial fan-made mod. It contains no game files, and you need your own copy of the game on Steam and 64-bit Windows.

## Install

1. Download `LetterQuestAccess-1.0.2-Setup.exe` from the [latest release](../../releases/latest).
2. Close the game and run the setup. It looks for the game in your Steam libraries. If it is not found, choose Browse and pick the folder yourself.
3. Press Install, start your screen reader, then start the game from Steam. You will hear "Letter Quest accessibility ready". Press F9 to hear the keys.

The setup is not code signed, so Windows may warn that it is from an unknown publisher. If you prefer not to run it, use the zip from the same release and extract it into the game folder.

To uninstall, run the setup again and choose Uninstall. BepInEx is kept if other mods are using it.

## Keys in battle

- Type letters to spell, Backspace to remove, Enter to attack.
- Arrow keys explore the letter board, with each letter's value and effects. Home gives full details. F11 turns column and row on or off.
- F2 your health, F3 the enemy, F4 your word and damage, F5 the board, F6 word definition, F7 progress, F8 repeat.

All keys and settings are in the [full readme](packaging/Accessibility%20readme.txt).

## Known limits

Tested with NVDA in English, in normal mode. Not tested: other screen readers, expert mode, controllers, long endless games.

When you report a problem, `BepInEx\LogOutput.log` and `BepInEx\plugins\LetterQuestAccess\speech.log` help. They can contain folder paths with your Windows username, so check them before posting.

## Building

You need Git Bash, Python 3, the .NET SDK (the scripts use the path of 8.0.428), the game, the extracted [BepInEx 5.4.23.6 x86](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6) and `prism.dll` from Prism 0.18.4.

```
bash build.sh "<game folder>" "<BepInEx folder>/BepInEx/core"
python package.py BepInEx_win_x86_5.4.23.6.zip prism.dll
```

`plugin` is the BepInEx plugin, `helper` is the 64-bit program that hosts Prism, and `installer` is the setup program.

## Licence and third-party software

This mod is released under the [MIT licence](LICENSE).

The releases include unmodified copies of Prism (MPL 2.0), BepInEx, HarmonyX, MonoMod and Mono.Cecil (MIT) and UnityDoorstop (LGPL 2.1). See [SOURCES.txt](packaging/licenses/SOURCES.txt) and the licence texts beside it. The UnityDoorstop source code is attached to each release.

Letter Quest is by Bacon Bandit Games, who are not involved with this mod.
