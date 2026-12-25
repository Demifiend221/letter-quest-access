LETTER QUEST REMASTERED - SCREEN READER ACCESS

An unofficial fan-made mod. You need your own copy of the game on Steam, and 64-bit Windows.

INSTALL
Easiest: close the game and run LetterQuestAccess-1.0.2-Setup.exe. It finds the game in your Steam folders, or you can choose the folder with Browse. Then press Install.
By hand: in Steam, open the game's Properties, Installed Files, Browse. Extract everything in the zip version into that folder, next to letterquestremastered.exe.

START
Start your screen reader, then start the game from Steam or its desktop shortcut. Do not open letterquestremastered.exe directly: the game then closes itself and asks Steam to start it. You will hear "Letter Quest accessibility ready".
Speech goes through Prism, which picks your running screen reader.

MENUS, MAP AND SHOP
Arrow keys: move through items. Left and Right also change sliders.
Tab, Shift+Tab: next or previous section.
Home, End: first or last item.
Enter or Space: activate.
Page Up, Page Down: change shop tab; on the map, change which star you play for.
Escape: back or close.
F5: read the whole screen.
F8: repeat the last message.
F9: hear the keys.

BATTLE
Type letters to spell a word. Backspace removes the last letter. Enter attacks.
F2: your health and potions.
F3: the enemy.
F4: your word, spelled out, and its damage.
F5: read the letter board.
F6: definition of the word.
F7: progress in the stage.
F8: repeat. F9: hear the keys.
Arrow keys: explore the board tile by tile, hearing each letter's value and any special effect. Home: full details of that tile.
F11: turn the column and row announcement on or off while exploring. Your choice is remembered.
Right Control or Delete: add that tile to your word (useful to choose between two tiles with the same letter).
1: health potion. 2: purify potion.
Left Control: swap all letters. This uses your turn, and only works with no letters chosen.
Tab: enemy details. F1: the game's own help. Escape: pause.

TREASURE CHEST
Type a letter to guess it. F5 reads the word so far. F6 lists the letters you have not tried.

SETTINGS
After the first start, edit BepInEx\config\letterquest.access.cfg to turn off reading the board every turn, speaking typed letters, or speaking tile values and effects with the arrow keys (TileDetailsOnArrows).

IF THERE IS NO SPEECH
Look at BepInEx\LogOutput.log and BepInEx\plugins\LetterQuestAccess\speech.log.

KNOWN LIMITS
Tested with NVDA in English, in normal mode. Not tested: other screen readers, expert mode, controllers, long endless games.

UNINSTALL
Close the game, run the setup program again and choose Uninstall. By hand, delete these from the game folder:
BepInEx (folder), winhttp.dll, doorstop_config.ini, .doorstop_version, Accessibility readme.txt
If you use other BepInEx mods, delete only BepInEx\plugins\LetterQuestAccess.
No original game files were changed.

CREDITS
This mod is by Demifiend221 (MIT licence).
Prism by ethindp (MPL 2.0). BepInEx (MIT), with UnityDoorstop (LGPL 2.1), HarmonyX, MonoMod and Mono.Cecil (MIT).
Licences and source links are in BepInEx\plugins\LetterQuestAccess\licenses.
