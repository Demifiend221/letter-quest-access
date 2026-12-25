using System;
using System.Collections.Generic;
using UnityEngine;

namespace LetterQuestAccess
{
    class BattleReader
    {
        public static BattleReader I;
        public bool ChestStarted; string chestWord;
        int col, row, prevSelected; string prevWord = "", lastDefinition = "";
        bool needBoard = true; float readySince = -1f;
        int gemDelta; float gemTime; bool gemCoins;
        readonly Dictionary<int, int> effectTurns = new Dictionary<int, int>();
        Battle seen;

        public BattleReader() { I = this; }

        public void Subscribe()
        {
            Battle.OnObstacleEngaged += Engaged;
            Battle.OnTimeRemainingModified += delegate(int s) { if (s == 60 || s == 30 || s == 10 || (s <= 5 && s > 0)) Speech.Queue(s + " seconds left"); };
            Battle.OnTimeLimitExpired += delegate { Speech.Queue("Time is up"); };
            Player.OnPlayerHpModified += delegate(int cur, int max, int delta, bool crit, bool anim)
            {
                if (delta == 0 || seen == null) return;
                Speech.Queue(delta < 0 ? "You take " + -delta + " damage" + (crit ? ", critical" : "") + ". " + cur + " of " + max + " health." : "You gain " + delta + " health. " + cur + " of " + max + ".");
            };
            ObstacleEnemy.OnEnemyHpModified += delegate(int cur, int delta, int max)
            {
                if (seen == null) return;
                if (delta == 0) { Speech.Queue("No damage to the enemy."); return; }
                if (cur <= 0) Speech.Queue("Enemy takes " + Math.Abs(delta) + " damage and is defeated.");
                else Speech.Queue(delta < 0 ? "Enemy takes " + -delta + " damage, " + cur + " health left." : "Enemy heals " + delta + ", now " + cur + " health.");
            };
            Player.OnGemsModified += delegate(int total, int d) { Money(d, false); };
            Player.OnCoinsModified += delegate(int total, int d) { Money(d, true); };
            Player.OnStatusEffectTurnsRemainingModified += delegate(int id, int turns)
            {
                int old; effectTurns.TryGetValue(id, out old); effectTurns[id] = turns;
                if (turns > old) Speech.Queue(Singleton<DefDataManager>.Instance.GetStatusEffectDef(id).name + " active, " + Txt.Plural(turns, "turn") + ".");
                else if (turns == 0 && old > 0) Speech.Queue(Singleton<DefDataManager>.Instance.GetStatusEffectDef(id).name + " has ended.");
            };
            StateEnemyAct.OnShowEnemySkillNamePanel += delegate(bool show, string skill) { if (show && !string.IsNullOrEmpty(skill)) Speech.Queue("Enemy uses " + skill + "."); };
            TileBoard.OnWordSpelled += delegate(string word, string def, bool attack)
            {
                lastDefinition = def;
                if (!attack) chestWord = word.ToLower();
            };
            GameSettings.OnChallengeValueExceeded += delegate { Speech.Queue("Challenge limit exceeded."); };
        }

        void Money(int d, bool coins) { if (seen != null && d > 0 && Plugin.SpeakGems.Value) { gemDelta += d; gemCoins = coins; gemTime = Time.realtimeSinceStartup; } }

        void Engaged(ObstacleType type)
        {
            Battle b = Singleton<Battle>.Instance;
            ObstacleEnemy e = b.curObstacle as ObstacleEnemy;
            if (e != null) { Speech.Queue(EnemyText(b, e, false)); return; }
            if (type == ObstacleType.TREASURE_CHEST) Speech.Queue("Treasure chest.");
            else if (type == ObstacleType.MERCHANT) Speech.Queue("Merchant.");
            else if (type == ObstacleType.GEM_SACK) Speech.Queue("Gem sack. Spell a word to hit it for gems.");
            else if (type == ObstacleType.SHOPKEEPER) Speech.Queue("Shopkeeper.");
        }

        static string EnemyText(Battle b, ObstacleEnemy e, bool full)
        {
            List<string> p = new List<string>();
            string kind = e.obstacleType == ObstacleType.BOSS ? "Boss: " : e.obstacleType == ObstacleType.MINIBOSS ? "Miniboss: " : "";
            p.Add(kind + e.enemyDef.name);
            p.Add(Mathf.RoundToInt(e.curHp) + " of " + Mathf.RoundToInt(e.maxHp) + " health");
            p.Add("attack " + e.damageFromDef);
            if (e.hasModifier) p.Add(Txt.Clean(e.modifierDesc));
            if (full)
            {
                p.Add(Txt.Clean(e.enemyDef.description));
                p.Add("Carries " + e.currencyToDrop + (Singleton<GameSettings>.Instance.endlessMode ? " coins" : " gems"));
            }
            return Txt.Join(". ", p) + ".";
        }

        // Called every frame while a battle scene exists, whatever is on top of it.
        public void Track(Battle b)
        {
            if (b != seen) { seen = b; needBoard = true; prevWord = ""; prevSelected = 0; effectTurns.Clear(); gemDelta = 0; col = row = 0; ChestStarted = false; lastDefinition = ""; }
            if (chestWord != null) { Speech.Queue("The word was " + chestWord + "."); chestWord = null; }
            if (gemDelta > 0 && Time.realtimeSinceStartup - gemTime > 1.2f) { Speech.Queue(gemDelta + (gemCoins ? " coins" : " gems") + " collected."); gemDelta = 0; }
        }
        public void Ended() { seen = null; }

        public void Update(Battle b)
        {
            TileBoard board = b.tileboard;
            if (board == null || board.letterTiles == null || board.wordDetails == null) return;
            StateType st = b.currentStateType;
            if (st == StateType.TREASURE_CHEST_MINIGAME) { ChestUpdate(b); return; }

            bool myTurn = st == StateType.SPELLING_WORD && !b.playerWalking && !b.inputLocked && b.curObstacle != null;
            if (!myTurn) { needBoard = true; readySince = -1f; }
            else if (needBoard)
            {
                if (readySince < 0f) readySince = Time.realtimeSinceStartup;
                if (Time.realtimeSinceStartup - readySince > 0.45f)
                {
                    needBoard = false; prevWord = Word(board); prevSelected = board.selectedTiles.Count;
                    if (Plugin.ReadBoard.Value) Speech.Queue("Your turn. " + BoardText(board)); else Speech.Queue("Your turn.");
                }
            }
            if (myTurn) { WordChanges(b, board); Refusals(b, board); }

            if (Keys.Down(KeyCode.LeftArrow)) Move(board, -1, 0);
            else if (Keys.Down(KeyCode.RightArrow)) Move(board, 1, 0);
            else if (Keys.Down(KeyCode.UpArrow)) Move(board, 0, -1);
            else if (Keys.Down(KeyCode.DownArrow)) Move(board, 0, 1);
            else if (Keys.Down(KeyCode.Home)) Speech.Now(TileText(board.letterTiles[col][row], true, true));
            else if (Keys.Down(KeyCode.RightControl) || Keys.Down(KeyCode.Delete)) PickTile(board, myTurn);
            else if (Keys.Down(KeyCode.F2)) Speech.Now(PlayerText(b));
            else if (Keys.Down(KeyCode.F3)) Speech.Now(TargetText(b));
            else if (Keys.Down(KeyCode.F4)) Speech.Now(WordText(b, board, true));
            else if (Keys.Down(KeyCode.F5)) Speech.Now(BoardText(board));
            else if (Keys.Down(KeyCode.F6)) Speech.Now(DefinitionText(board));
            else if (Keys.Down(KeyCode.F7)) Speech.Now(ProgressText(b));
            else if (Keys.Down(KeyCode.F11))
            {
                Plugin.TilePosition.Value = !Plugin.TilePosition.Value; // also saved to the settings file
                Speech.Now("Column and row " + (Plugin.TilePosition.Value ? "on" : "off"));
            }
        }

        // The game ignores these keys silently when they are not allowed, so say why. The button states are
        // those of the previous frame, because the game may already have handled this key press.
        bool noAttack, noSwap, noHealth, noPurify;
        void Refusals(Battle b, TileBoard board)
        {
            BattleHud h = b.battleHud; BattleInputHandler k = b.battleInputHandler;
            if (h == null || k == null) return;
            bool potions = Singleton<GameSettings>.Instance.allowConsumables;
            if (k.Attack.WasPressed && noAttack)
            {
                string w = Word(board);
                if (w.Length == 0) Speech.Now("No letters chosen.");
                else if (!board.wordDetails.isValidWord) Speech.Now(w.ToLower() + " is not a word.");
                else Speech.Now("You can't attack with that word.");
            }
            else if (k.SwapLetters.WasPressed && !noSwap) Speech.Now("Swapping letters.");
            else if (k.SwapLetters.WasPressed && noSwap) Speech.Now(board.selectedTiles.Count > 0 ? "Remove your letters before swapping." : "You can't swap letters now.");
            else if (k.UseHealthPotion.WasPressed && (!potions || noHealth)) Speech.Now(PotionRefusal(0, potions));
            else if (k.UsePurifyPotion.WasPressed && (!potions || noPurify)) Speech.Now(PotionRefusal(1, potions));
            noAttack = h.submitWordButton.disabled; noSwap = h.swapLettersButton.disabled;
            if (potions) { noHealth = h.healthPotionButton.isDisabled; noPurify = h.purifyPotionButton.isDisabled; }
        }
        static string PotionRefusal(int id, bool allowed)
        {
            if (!allowed) return "Potions can't be used here.";
            DefConsumable d = Singleton<DefDataManager>.Instance.GetConsumableDef(id);
            return d.consumableData.actualNumOwned <= 0 ? "You have no " + d.name + "." : "You can't use that potion now.";
        }

        static string Word(TileBoard board)
        {
            string s = "";
            foreach (LetterTile t in board.selectedTiles) s += LetterTile.GetCharFromTileType(t.type);
            return s;
        }

        void WordChanges(Battle b, TileBoard board)
        {
            string w = Word(board);
            if (w == prevWord) return;
            string old = prevWord; prevWord = w; prevSelected = board.selectedTiles.Count;
            if (!Plugin.SpeakLetters.Value && !board.wordDetails.isValidWord) return;
            if (w.Length > old.Length && w.StartsWith(old))
            {
                List<string> p = new List<string>();
                for (int i = old.Length; i < w.Length; i++) p.Add(TileShort(board.selectedTiles[i]));
                if (board.wordDetails.isValidWord) p.Add(WordText(b, board, false));
                Speech.Now(Txt.Join(". ", p));
            }
            else if (w.Length == 0) Speech.Now("Word cleared");
            else if (old.StartsWith(w)) Speech.Now("Removed " + Spaced(old.Substring(w.Length)) + ". " + WordText(b, board, false));
            else Speech.Now(WordText(b, board, false));
        }

        static string Spaced(string s) { List<string> l = new List<string>(); foreach (char c in s) l.Add(c.ToString()); return Txt.Join(" ", l); }

        static string WordText(Battle b, TileBoard board, bool spell)
        {
            string w = Word(board);
            if (w.Length == 0) return "No letters chosen.";
            WordDetails d = board.wordDetails;
            string s = spell ? w.ToLower() + ", " + Spaced(w) : w.ToLower();
            if (!d.isValidWord) return s + (spell ? ". Not a word." : "");
            ObstacleEnemy e = b.curObstacle as ObstacleEnemy;
            int dmg = e != null ? e.CalculateActualDamageDoneToEnemy(d.totalDamage) : d.totalDamage;
            s += ". " + dmg + " damage";
            if (e != null && dmg >= e.curHp) s += ", defeats the enemy";
            if (d.totalDamageToPlayer > 0) s += ". Costs you " + d.totalDamageToPlayer + " health";
            return s + ".";
        }

        public void LetterRefused(TileBoard board, char c)
        {
            if (seen == null || seen.currentStateType != StateType.SPELLING_WORD || seen.playerWalking) return;
            bool onBoard = false, used = false; char up = char.ToUpper(c);
            foreach (List<LetterTile> column in board.letterTiles)
                foreach (LetterTile t in column)
                    if (LetterTile.GetCharFromTileType(t.type) == up) { if (t.selected) used = true; else onBoard = true; }
            Speech.Now(onBoard ? up + " is blocked" : used ? "No more " + up : "No " + up);
        }

        void Move(TileBoard board, int dc, int dr)
        {
            int c = col + dc, r = row + dr;
            if (c < 0 || c >= board.letterTiles.Count || r < 0 || r >= board.letterTiles[c].Count) { Speech.Now("Edge. " + TileText(board.letterTiles[col][row], false)); return; }
            col = c; row = r;
            Speech.Now(TileText(board.letterTiles[col][row], Plugin.TileDetails.Value));
        }

        void PickTile(TileBoard board, bool myTurn)
        {
            LetterTile t = board.letterTiles[col][row];
            if (t.selected) { Speech.Now("Already in your word"); return; }
            if (!myTurn) { Speech.Now("Not your turn"); return; }
            if (!t.canBeUsed) { Speech.Now(TileShort(t) + ", cannot be used"); return; }
            t.uiItem.SimulateClick();
        }

        static string TileShort(LetterTile t)
        {
            string s = LetterTile.GetCharFromTileType(t.type).ToString();
            if (t.bgType == TileBgType.CRYSTAL) return s + " " + Singleton<DefDataManager>.Instance.GetCrystalTypeDef((int)t.crystalType).name;
            if (t.bgType == TileBgType.NORMAL) return s;
            string n = Txt.Loc("SpecialTileTypeName_" + (int)t.bgType);
            return s + " " + (n.Length > 0 ? n : Txt.Pretty(t.bgType.ToString()));
        }

        static string TileText(LetterTile t, bool full, bool everything = false)
        {
            List<string> p = new List<string>();
            p.Add(TileShort(t));
            if (t.selected) p.Add("in word");
            if (!t.canBeUsed) p.Add("cannot be used");
            if (t.turnCounter > 0) p.Add(Txt.Plural(t.turnCounter, "turn") + " left");
            if (full)
            {
                DefTileType d = F.Get<DefTileType>(t, "mCurTileTypeDef");
                if (d != null) p.Add("value " + d.letterValue);
                // The name is already spoken, so only the description is added.
                if (t.bgType == TileBgType.CRYSTAL) p.Add(Txt.Clean(Singleton<DefDataManager>.Instance.GetCrystalTypeDef((int)t.crystalType).effectDescription).TrimEnd('.', '!'));
                else if (t.bgType != TileBgType.NORMAL)
                {
                    string desc = Txt.Clean(Txt.Loc("SpecialTileTypeDesc_" + (int)t.bgType));
                    // "3 turns left" already says this, so only Home reads it.
                    if (!everything) desc = desc.Replace("Changes to a normal tile when the turn counter reaches 0.", "");
                    p.Add(desc.Trim().TrimEnd('.', '!'));
                }
            }
            if (everything || Plugin.TilePosition.Value) p.Add("column " + (t.column + 1) + ", row " + (t.row + 1));
            return Txt.Join(", ", p);
        }

        static string BoardText(TileBoard board)
        {
            List<string> rows = new List<string>();
            for (int r = 0; r < board.letterTiles[0].Count; r++)
            {
                List<string> cells = new List<string>();
                for (int c = 0; c < board.letterTiles.Count; c++) cells.Add(TileShort(board.letterTiles[c][r]) + (board.letterTiles[c][r].selected ? " used" : ""));
                rows.Add(Txt.Join(", ", cells));
            }
            return Txt.Join(". ", rows) + ".";
        }

        public static string PlayerText(Battle b)
        {
            List<string> p = new List<string>();
            p.Add("You have " + Mathf.RoundToInt(b.player.curHp) + " of " + Mathf.RoundToInt(b.player.maxHp) + " health");
            for (int i = 0; i < 3; i++)
            {
                int turns = b.player.StatusEffectTurnsRemaining(i);
                if (turns > 0) p.Add(Singleton<DefDataManager>.Instance.GetStatusEffectDef(i).name + ", " + Txt.Plural(turns, "turn"));
            }
            if (Singleton<GameSettings>.Instance.allowConsumables)
                for (int i = 0; i < 2; i++)
                {
                    DefConsumable d = Singleton<DefDataManager>.Instance.GetConsumableDef(i);
                    p.Add(d.name + ": " + d.consumableData.actualNumOwned);
                }
            return Txt.Join(". ", p) + ".";
        }

        static string TargetText(Battle b)
        {
            if (b.curObstacle == null || b.playerWalking) return "Nothing in front of you yet.";
            ObstacleEnemy e = b.curObstacle as ObstacleEnemy;
            return e != null ? EnemyText(b, e, true) : Txt.Pretty(b.curObstacle.obstacleType.ToString());
        }

        string DefinitionText(TileBoard board)
        {
            if (board.wordDetails.isValidWord) return Singleton<WordListManager>.Instance.GetWordDefinition(board.wordDetails.currentWord);
            return string.IsNullOrEmpty(lastDefinition) ? "No word definition yet." : lastDefinition;
        }

        public static string ProgressText(Battle b)
        {
            GameSettings g = Singleton<GameSettings>.Instance;
            List<string> p = new List<string>();
            int killed = b.ReadStat(GameStatType.ENEMIES_KILLED);
            if (g.storyMode && g.stageDef != null)
            {
                p.Add(g.stageDef.stageName);
                p.Add(killed + " of " + g.stageDef.timelineData.NumEnemies + " enemies defeated");
                if (g.starType == StageStarType.TimeLimit) p.Add(Helpers.FormatTimeMinutesAndSeconds((int)b.timeRemainingS) + " left");
                if (g.starType == StageStarType.Challenge)
                {
                    if (g.stageDef.challengeGameStatTypeDefId != -1) p.Add(g.stageDef.progressText + " " + g.stageChallengeRemainingValue);
                    p.Add(g.stageDef.challengeDetails);
                }
                p.Add(Txt.Plural(b.player.gems, "gem"));
            }
            else { p.Add(killed + (killed == 1 ? " enemy" : " enemies") + " defeated"); p.Add(Txt.Plural(b.player.coins, "coin")); }
            if (g.hasScoring) p.Add("Score " + b.score);
            return Txt.Join(". ", p) + ".";
        }

        // ---- Treasure chest: guess the hidden word one letter at a time ----
        char repeat; int repeatFrame, playedFrame;
        void ChestUpdate(Battle b)
        {
            TreasureChestMinigame m = b.treasureChestMinigame;
            if (m == null) return;
            if (ChestStarted && m.gameObject.activeInHierarchy)
            {
                ChestStarted = false;
                Speech.Queue("Guess the word to open the chest. " + ChestText(m) + " Type a letter to guess it.");
            }
            // A letter that was already guessed does nothing in the game. Wait a frame to be sure it was not played.
            if (repeat != '\0' && Time.frameCount > repeatFrame) { if (playedFrame < repeatFrame - 1) Speech.Now(repeat + " already tried"); repeat = '\0'; }
            if (Input.inputString.Length > 0)
            {
                char c = char.ToUpper(Input.inputString[0]);
                foreach (TreasureChestAlphabetGuessTile t in F.Get<List<TreasureChestAlphabetGuessTile>>(m, "mAlphabetGuessTiles"))
                    if (!t.clickable && LetterTile.GetCharFromTileType(t.tileType) == c) { repeat = c; repeatFrame = Time.frameCount; }
            }
            if (Keys.Down(KeyCode.F5) || Keys.Down(KeyCode.F4)) Speech.Now(ChestText(m));
            else if (Keys.Down(KeyCode.F2)) Speech.Now(PlayerText(b));
            else if (Keys.Down(KeyCode.F7)) Speech.Now(ProgressText(b));
            else if (Keys.Down(KeyCode.F6)) Speech.Now(ChestLeft(m));
        }
        static string ChestText(TreasureChestMinigame m)
        {
            List<string> p = new List<string>(); string word = F.Get<string>(m, "mGuessWord") ?? ""; int i = 0;
            foreach (TreasureChestGuessWordTile t in F.Get<List<TreasureChestGuessWordTile>>(m, "mGuessWordTiles"))
            {
                if (i++ >= word.Length) break;
                p.Add(t.tileSprite.gameObject.activeSelf ? LetterTile.GetCharFromTileType(t.tileType).ToString() : "blank");
            }
            return Txt.Plural(word.Length, "letter") + ": " + Txt.Join(", ", p) + ". " + Txt.Plural(F.Int(m, "mGuessesRemaining"), "wrong guess").Replace("guesss", "guesses") + " left.";
        }
        static string ChestLeft(TreasureChestMinigame m)
        {
            List<string> p = new List<string>();
            foreach (TreasureChestAlphabetGuessTile t in F.Get<List<TreasureChestAlphabetGuessTile>>(m, "mAlphabetGuessTiles")) if (t.clickable) p.Add(LetterTile.GetCharFromTileType(t.tileType).ToString());
            return "Letters not tried: " + Txt.Join(", ", p);
        }
        public void ChestLetterPlayed(TileType type)
        {
            if (seen == null || seen.treasureChestMinigame == null) return;
            TreasureChestMinigame m = seen.treasureChestMinigame; playedFrame = Time.frameCount;
            string word = (F.Get<string>(m, "mGuessWord") ?? "").ToUpper(); char c = LetterTile.GetCharFromTileType(type);
            string tail = chestWord == null ? ChestText(m) : "The word was " + chestWord + "."; chestWord = null;
            Speech.Now(c + (word.IndexOf(c) >= 0 ? ", yes. " : ", no. ") + tail);
        }
    }
}
