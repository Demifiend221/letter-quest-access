using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace LetterQuestAccess
{
    [BepInPlugin("letterquest.access", "Letter Quest Accessibility", "1.0.2")]
    public class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> ReadBoard, SpeakLetters, SpeakGems, TileDetails, TilePosition, LogSpeech;
        Navigator nav; BattleReader battle; string lastError; bool greeted;

        void Awake()
        {
            Log = Logger;
#if TEST
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LQA_TEST"))) { Process.GetCurrentProcess().Kill(); return; }
#endif
            ReadBoard = Config.Bind("Speech", "ReadBoardEachTurn", true, "Read all fifteen letter tiles at the start of each turn.");
            SpeakLetters = Config.Bind("Speech", "SpeakTypedLetters", true, "Speak each letter as it is added to the word.");
            SpeakGems = Config.Bind("Speech", "SpeakGems", true, "Announce gems or coins collected.");
            TileDetails = Config.Bind("Speech", "TileDetailsOnArrows", true, "Speak the letter value and special effect of each tile when exploring the board with the arrow keys. When off, press Home to hear them.");
            TilePosition = Config.Bind("Speech", "TilePositionOnArrows", true, "Speak the column and row of each tile when exploring the board with the arrow keys. F11 in battle turns this on or off. Home always speaks them.");
            LogSpeech = Config.Bind("Debug", "LogSpeech", false, "Write everything spoken to BepInEx/LogOutput.log.");
            Speech.Start(Path.Combine(Path.GetDirectoryName(Info.Location), "PrismSpeaker.exe"));
            battle = new BattleReader();
            nav = new Navigator(battle);
            Patches.Apply(new Harmony("letterquest.access"));
            battle.Subscribe();
        }

        void Update()
        {
            try
            {
                if (!greeted) { greeted = true; Speech.Queue("Letter Quest accessibility ready. Press F9 for keys."); }
#if TEST
                TestDriver.Update();
#endif
                nav.Update();
            }
            catch (Exception ex)
            {
                string s = ex.ToString();
                if (s != lastError) { lastError = s; Log.LogError(s); }
            }
        }

        void OnApplicationQuit() { Speech.Shutdown(); }
    }

    static class Speech
    {
        static Process proc; static Stream pipe; static string exe; static int restarts;
        public static string Last = "";

        public static void Start(string path) { exe = path; Launch(); }

        static void Launch()
        {
            try
            {
                proc = new Process();
                proc.StartInfo = new ProcessStartInfo(exe)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                    WorkingDirectory = Path.GetDirectoryName(exe)
                };
                proc.Start();
                pipe = proc.StandardInput.BaseStream;
            }
            catch (Exception ex) { pipe = null; Plugin.Log.LogError("Could not start speech helper: " + ex); }
        }

        static void Send(char kind, string text)
        {
#if TEST
            if (!TestDriver.Speak) return;
#endif
            byte[] b = Encoding.UTF8.GetBytes(kind + text.Replace('\r', ' ').Replace('\n', ' ') + "\n");
            for (int i = 0; i < 2; i++)
            {
                try { if (pipe != null) { pipe.Write(b, 0, b.Length); pipe.Flush(); return; } }
                catch (Exception ex) { Plugin.Log.LogWarning("Speech pipe: " + ex.Message); pipe = null; }
                if (++restarts > 5) return;
                Launch();
            }
        }
        static void Say(char kind, string text)
        {
            text = Txt.Clean(text).Replace("!. ", "! ").Replace("?. ", "? ").Replace(".. ", ". ").Replace(":. ", ": ").Replace("::", ":").Replace(". .", ".");
            if (text.Length == 0) return;
            if (kind == 'Q' && text == Last && Time.realtimeSinceStartup - lastTime < 1.5f) return;
            Last = text; lastTime = Time.realtimeSinceStartup;
            if (Plugin.LogSpeech.Value) Plugin.Log.LogInfo("SAY " + kind + " " + text);
            Send(kind, text);
        }
        static float lastTime;
        public static void Now(string text) { Say('I', text); }
        public static void Queue(string text) { Say('Q', text); }
        public static void Stop() { Send('X', ""); }
        public static void Shutdown() { try { if (pipe != null) pipe.Close(); } catch { } pipe = null; restarts = 99; }
    }

    static class Txt
    {
        // Removes tk2d inline colour codes (^cRGBA, ^CRRGGBBAA, ^g, ^G) and tidies white space.
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\\n", "\n");
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '^' && i + 1 < s.Length)
                {
                    char k = s[i + 1];
                    int skip = k == 'c' ? 5 : k == 'C' ? 9 : k == 'g' ? 9 : k == 'G' ? 17 : 0;
                    if (skip > 0) { i += skip; continue; }
                }
                sb.Append(c);
            }
            string[] lines = sb.ToString().Split('\n');
            sb = new StringBuilder();
            foreach (string raw in lines)
            {
                string l = raw.Trim();
                if (l.Length == 0) continue;
                if (sb.Length > 0) { char e = sb[sb.Length - 1]; sb.Append(char.IsPunctuation(e) && e != ')' && e != '"' ? " " : ". "); }
                sb.Append(l);
            }
            return sb.ToString();
        }
        public static string Pretty(string id)
        {
            StringBuilder sb = new StringBuilder();
            id = id.Replace('_', ' ');
            bool upper = id == id.ToUpper();
            if (upper) id = id.ToLower();
            for (int i = 0; i < id.Length; i++)
            {
                if (i > 0 && char.IsUpper(id[i]) && !char.IsUpper(id[i - 1]) && id[i - 1] != ' ') sb.Append(' ');
                sb.Append(i == 0 ? char.ToUpper(id[i]) : char.ToLower(id[i]));
            }
            return sb.ToString();
        }
        public static string Join(string sep, List<string> parts)
        {
            StringBuilder sb = new StringBuilder();
            foreach (string p in parts) { if (string.IsNullOrEmpty(p)) continue; if (sb.Length > 0) sb.Append(sep); sb.Append(p); }
            return sb.ToString();
        }
        public static string Loc(string key) { return Localization.Exists(key) ? Clean(Localization.Get(key)) : ""; }
        public static string Plural(int n, string word) { return n + " " + word + (n == 1 ? "" : "s"); }
    }

    // Cached access to private members.
    static class F
    {
        static readonly Dictionary<string, FieldInfo> cache = new Dictionary<string, FieldInfo>();
        public static FieldInfo Info(Type t, string name)
        {
            string k = t.FullName + "." + name; FieldInfo f;
            if (cache.TryGetValue(k, out f)) return f;
            for (Type c = t; c != null && f == null; c = c.BaseType)
                f = c.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            cache[k] = f; return f;
        }
        public static T Get<T>(object o, string name)
        {
            if (o == null) return default(T);
            FieldInfo f = Info(o.GetType(), name);
            if (f == null) return default(T);
            object v = f.GetValue(o);
            return v is T ? (T)v : default(T);
        }
        public static int Int(object o, string name) { return Get<int>(o, name); }
    }

    static class Patches
    {
        public static void Apply(Harmony h)
        {
#if TEST
            try
            {
                h.Patch(AccessTools.PropertyGetter(typeof(PlayerDataManager), "fileNameAndPath"), new HarmonyMethod(typeof(TestDriver), "SavePath"));
                h.Patch(AccessTools.Constructor(typeof(GameSaveManager), new[] { typeof(string) }), new HarmonyMethod(typeof(TestDriver), "SaveCtor"));
                foreach (string n in new[] { "Init", "Update", "ReportAchievementComplete", "ReportAchievementProgress", "SyncAllAchievements", "ReportScoreForCategory", "ResetAchievements" })
                    h.Patch(AccessTools.Method(typeof(GameCenterManagerSteam), n), new HarmonyMethod(typeof(TestDriver), "Skip"));
                h.Patch(AccessTools.Method(typeof(InControl.KeyBindingSource), "GetState"), null, new HarmonyMethod(typeof(TestDriver), "GetState"));
            }
            catch (Exception ex) { Plugin.Log.LogError("Test isolation failed, exiting: " + ex); Process.GetCurrentProcess().Kill(); }
#endif
            Post(h, typeof(TileBoard), "LetterKeyPressed", "LetterPre", "LetterPost");
            Post(h, typeof(TreasureChestMinigame), "Reset", null, "ChestReset");
            Post(h, typeof(TreasureChestMinigame), "PlayLetter", null, "ChestLetter");
        }
        static void Post(Harmony h, Type t, string method, string pre, string post)
        {
            try
            {
                MethodInfo m = AccessTools.Method(t, method);
                h.Patch(m, pre == null ? null : new HarmonyMethod(typeof(Patches), pre), new HarmonyMethod(typeof(Patches), post));
            }
            catch (Exception ex) { Plugin.Log.LogError("Patch " + t.Name + "." + method + " failed: " + ex); }
        }
        public static void LetterPre(TileBoard __instance, out int __state) { __state = __instance.selectedTiles.Count; }
        public static void LetterPost(TileBoard __instance, char charPressed, int __state)
        {
            if (__instance.selectedTiles.Count == __state) BattleReader.I.LetterRefused(__instance, charPressed);
        }
        public static void ChestReset() { BattleReader.I.ChestStarted = true; }
        public static void ChestLetter(TileType tileTypeClicked) { BattleReader.I.ChestLetterPlayed(tileTypeClicked); }
    }
}
namespace LetterQuestAccess
{
    static class Ext
    {
        public static Collider Col(this Component c) { return c.GetComponent<Collider>(); }
        public static Renderer Rend(this Component c) { return c.GetComponent<Renderer>(); }
    }
}
namespace LetterQuestAccess
{
    static class Keys
    {
#if TEST
        public static bool Down(KeyCode k) { return TestDriver.Key == k || Input.GetKeyDown(k); }
        public static bool Any { get { return TestDriver.Key != KeyCode.None || Input.anyKeyDown; } }
#else
        public static bool Down(KeyCode k) { return Input.GetKeyDown(k); }
        public static bool Any { get { return Input.anyKeyDown; } }
#endif
        public static bool Held(KeyCode k) { return Input.GetKey(k); }
    }
}
