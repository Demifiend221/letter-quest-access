#if TEST
using System; using System.Collections.Generic; using System.IO; using UnityEngine;
namespace LetterQuestAccess
{
    // Test build only: runs commands from the file named in LQA_TEST, with speech muted unless LQA_SPEAK is set.
    static class TestDriver
    {
        public static KeyCode Key = KeyCode.None; static float next;
        public static readonly bool Speak = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LQA_SPEAK"));
        static readonly string file = Environment.GetEnvironmentVariable("LQA_TEST");
        static readonly Queue<string> q = new Queue<string>();
        // Keeps the player's real save file out of testing.
        public static bool SavePath(ref string __result) { __result = file + ".save.lqr"; return false; }
        public static void SaveCtor(ref string fileNameAndPath) { fileNameAndPath = file + ".save.lqr"; }
        public static bool Skip() { return false; }
        static KeyCode held = KeyCode.None; static int heldUntil;
        public static void GetState(InControl.KeyBindingSource __instance, ref bool __result)
        {
            if (held == KeyCode.None || Time.frameCount > heldUntil || __result) return;
            InControl.KeyCombo c = __instance.Control; if (c.Count != 1) return; int id = 0; foreach (int x in c) id = x;
            object info = InControl.KeyInfo.KeyList[id];
            KeyCode[] k = (KeyCode[])HarmonyLib.AccessTools.Field(typeof(InControl.KeyInfo), "keyCodes").GetValue(info);
            if (k != null && Array.IndexOf(k, held) >= 0) __result = true;
        }
        public static void Update()
        {
            Key = KeyCode.None; Application.runInBackground = true;
            if (string.IsNullOrEmpty(file) || Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 0.12f;
            if (q.Count == 0 && File.Exists(file)) { foreach (string l in File.ReadAllLines(file)) if (l.Trim().Length > 0) q.Enqueue(l.Trim()); File.Delete(file); }
            if (q.Count == 0) return;
            string c = q.Dequeue(); Plugin.Log.LogInfo("CMD " + c);
            if (c.StartsWith("wait ")) next = Time.realtimeSinceStartup + float.Parse(c.Substring(5));
            else if (c.StartsWith("type ")) foreach (char ch in c.Substring(5).ToUpper()) Singleton<Battle>.Instance.tileboard.LetterKeyPressed(ch);
            else if (c.StartsWith("click ")) Navigator.T.Click(c.Substring(6).ToLower());
            else if (c.StartsWith("gems ")) Singleton<PlayerDataManager>.Instance.AwardGems(int.Parse(c.Substring(5)));
            else if (c == "stores")
            {
                PlayerDataManager d = Singleton<PlayerDataManager>.Instance; d.UnlockStore(); d.UnlockUpgradeStore(); d.UnlockBookStore(); d.UnlockSpecialStore(); d.UnlockConsumableStore(); d.UnlockCrystals();
                object g = HarmonyLib.AccessTools.Field(typeof(PlayerDataManager), "mActiveGameSave").GetValue(d);
                foreach (System.Reflection.FieldInfo f in g.GetType().GetFields())
                {
                    System.Collections.IEnumerable l = f.GetValue(g) as System.Collections.IEnumerable; if (l == null || l is string) continue;
                    foreach (object o in l) { object v = o; if (v == null) break; System.Reflection.PropertyInfo kv = v.GetType().GetProperty("Value"); if (kv != null) v = kv.GetValue(v, null); if (v == null) break; System.Reflection.FieldInfo u = v.GetType().GetField("isUnlocked"); if (u == null) break; u.SetValue(v, true); }
                }
            }
            else if (c == "error") ErrorHandler.ShowErrorMessageBox(Localization.Get("ReleaseBuildErrorMessage"));
            else if (c.StartsWith("progress ")) for (int i = 1; i <= int.Parse(c.Substring(9)); i++) { DataStage d = Singleton<DefDataManager>.Instance.GetStageDef(i).stageData; d.isUnlocked = true; d.starFinishedStageEarned = true; }
            else if (c.StartsWith("timeline ")) HarmonyLib.AccessTools.Field(typeof(DefStage), "mTimelineData").SetValue(Singleton<GameSettings>.Instance.stageDef, new ObstacleTimelineData(c.Substring(9)));
            else if (c == "weak") (Singleton<Battle>.Instance.curObstacle as ObstacleEnemy).curHp = 1f;
            else if (c.StartsWith("hp ")) HarmonyLib.AccessTools.Field(typeof(Player), "<curHp>k__BackingField").SetValue(Singleton<Battle>.Instance.player, float.Parse(c.Substring(3)));
            else if (c == "tiles") { TileBoard b = Singleton<Battle>.Instance.tileboard; int n = 0; foreach (List<LetterTile> col in b.letterTiles) foreach (LetterTile t in col) { if (n >= 2 && n < 10) t.SetBgType((TileBgType)n, 3); n++; } }
            else if (c == "crystals") { TileBoard b = Singleton<Battle>.Instance.tileboard; int n = 0; foreach (List<LetterTile> col in b.letterTiles) foreach (LetterTile t in col) { List<DefCrystalType> l = (List<DefCrystalType>)HarmonyLib.AccessTools.Field(typeof(LetterTile), "mCrystalTypeDefs").GetValue(t); HarmonyLib.AccessTools.Field(typeof(LetterTile), "mCurCrystalTypeDef").SetValue(t, l[n++ % l.Count]); t.SetBgType(TileBgType.CRYSTAL); } }
            else if (c == "letters") { TileBoard b = Singleton<Battle>.Instance.tileboard; string w = "ABCFGHJKMPQVWXZ"; int n = 0; foreach (List<LetterTile> col in b.letterTiles) foreach (LetterTile t in col) t.SetType(LetterTile.GetTileTypeFromChar(w[n++])); }
            else if (c == "stages") for (int i = 1; i <= 39; i++) { DefStage d = Singleton<DefDataManager>.Instance.GetStageDef(i); string t = ""; for (int k = 0; k < d.timelineData.numEntries; k++) t += d.timelineData.GetEntryAt(k).obstacleType + " "; Plugin.Log.LogInfo("STAGE " + i + " " + d.stageType + " " + t); }
            else if (c == "tutorials") { foreach (GrimmTutorialType t in Enum.GetValues(typeof(GrimmTutorialType))) if (t != GrimmTutorialType.GEM_SACK) try { Singleton<PlayerDataManager>.Instance.MarkGrimmTutorialAsViewed(t); } catch { } }
            else if (c == "attack") Singleton<Battle>.Instance.tileboard.SubmitWordClickedCB();
            else if (c == "back") Singleton<Battle>.Instance.tileboard.OnCurrentWordLetterClicked(Singleton<Battle>.Instance.tileboard.selectedTiles.Count - 1);
            else if (c == "best") Best();
            else if (c.StartsWith("guess ")) { foreach (TreasureChestAlphabetGuessTile t in (List<TreasureChestAlphabetGuessTile>)HarmonyLib.AccessTools.Field(typeof(TreasureChestMinigame), "mAlphabetGuessTiles").GetValue(Singleton<Battle>.Instance.treasureChestMinigame)) if (LetterTile.GetCharFromTileType(t.tileType) == c[6]) t.TileClicked(); HarmonyLib.AccessTools.Method(typeof(TreasureChestMinigame), "PlayLetter").Invoke(Singleton<Battle>.Instance.treasureChestMinigame, new object[] { LetterTile.GetTileTypeFromChar(c[6]) }); }
            else if (c == "pause") HarmonyLib.AccessTools.Method(typeof(BattleHud), "PauseClicked").Invoke(Singleton<Battle>.Instance.battleHud, null);
            else if (c == "shot") Application.CaptureScreenshot(file + "." + Time.frameCount + ".png");
            else if (c == "quit") Application.Quit();
            else if (c == "state" ) Plugin.Log.LogInfo("STATE " + (Singleton<Battle>.exists ? Singleton<Battle>.Instance.currentStateType + " walking=" + Singleton<Battle>.Instance.playerWalking : "no battle"));
            else { Key = (KeyCode)Enum.Parse(typeof(KeyCode), c, true); held = Key; heldUntil = Time.frameCount + 3; }
        }
        // Plays the longest word found by a small depth-first search over the usable tiles.
        static void Best()
        {
            TileBoard b = Singleton<Battle>.Instance.tileboard; List<char> l = new List<char>();
            foreach (List<LetterTile> col in b.letterTiles) foreach (LetterTile t in col) if (t.canBeUsed && t.clickable && !t.isDark) l.Add(LetterTile.GetCharFromTileType(t.type));
            string best = ""; System.Random r = new System.Random(1);
            for (int i = 0; i < 60000; i++)
            {
                int n = 3 + r.Next(3); if (n > l.Count) continue; char[] a = new char[n]; List<char> p = new List<char>(l);
                for (int k = 0; k < n; k++) { int x = r.Next(p.Count); a[k] = p[x]; p.RemoveAt(x); }
                string s = new string(a); if (s.Length > best.Length && Singleton<WordListManager>.Instance.IsValidWord(s)) best = s;
            }
            Plugin.Log.LogInfo("BEST " + best); foreach (char ch in best) b.LetterKeyPressed(ch);
        }
    }
}
#endif
