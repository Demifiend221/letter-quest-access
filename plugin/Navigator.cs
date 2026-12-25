using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace LetterQuestAccess
{
    enum Kind { None, Battle, Screen, Popup, Dialog, Callout, Merchant, Prize }

    class Elem
    {
        public Component Key; public int Sub; public string Text; public string Role = "";
        public bool Enabled = true; public bool IsText;
        public Action Activate; public Action<int> Adjust;
        public float X, Y, Cx, Cy; public int Section;
        public bool Actionable { get { return (Activate != null || Adjust != null) && Enabled; } }
        public string Say()
        {
            string s = Text;
            if (Role.Length > 0) s += ", " + Role;
            if (!Enabled) s += ", unavailable";
            return s;
        }
    }

    class Navigator
    {
        const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        readonly BattleReader battle;
        Component ctxKey; Kind kind; float ctxTime, sigTime, textTime, lastBuild; int sig, textSig; bool announced;
        List<Elem> elems = new List<Elem>(); int focus = -1; Component focusKey; int focusSub; string focusSaid = "";
        readonly HashSet<string> known = new HashSet<string>();
        Component pendCtx; int pendFrame = -1; Elem pendElem; bool pendEscape; float userTime = -10f; bool wantDefault;
        TreasureChestSelectPrize prize; float prizeCheck; Component spokenCallout; bool loading;

        public Navigator(BattleReader b) { battle = b;
#if TEST
            T = this;
#endif
        }
        static float Now { get { return Time.realtimeSinceStartup; } }

        // ---------- what is on top ----------
        ErrorMessageBox errorBox; float errorCheck, focusTime;
        Kind FindContext(out Component key)
        {
            key = null;
            if (Now - errorCheck > 0.5f) { errorCheck = Now; errorBox = UnityEngine.Object.FindObjectOfType(typeof(ErrorMessageBox)) as ErrorMessageBox; }
            if (errorBox != null && errorBox.gameObject.activeInHierarchy) { key = errorBox; return Kind.Dialog; }
            if (Singleton<ModalDialogManager>.exists && Singleton<ModalDialogManager>.Instance.dialogIsShowing)
            { key = F.Get<DialogBase>(Singleton<ModalDialogManager>.Instance, "mDialogComponent"); if (key != null) return Kind.Dialog; }
            if (Singleton<CalloutManager>.exists && Singleton<CalloutManager>.Instance.calloutIsShowing)
            {
                CalloutBase c = F.Get<CalloutBase>(Singleton<CalloutManager>.Instance, "mCallout");
                if (c != null)
                {
                    // Non-modal callouts over a menu (choosing a book slot) leave the menu in charge.
                    bool modal = c.calloutData == null || c.calloutData.isModal;
                    if (modal || !(Singleton<PopupManager>.exists && Singleton<PopupManager>.Instance.isPopupShowing)) { key = c; return Kind.Callout; }
                    if (c != spokenCallout) { spokenCallout = c; Speech.Queue(AllText(c.gameObject)); wantDefault = true; }
                }
            }
            if (Singleton<PopupManager>.exists && Singleton<PopupManager>.Instance.isPopupShowing)
            { key = F.Get<PopupBase>(Singleton<PopupManager>.Instance, "mActivePopup"); if (key != null) return Kind.Popup; }

            Battle b = Singleton<Battle>.exists ? Singleton<Battle>.Instance : null;
            Component screen = Singleton<ScreenManager>.exists ? F.Get<ScreenBase>(Singleton<ScreenManager>.Instance, "mCurrentScreen") : null;
            if (b != null)
            {
                if (screen != null) { key = screen; return Kind.Screen; }
                MerchantStore store = F.Get<MerchantStore>(b, "mMerchantStore");
                if (store != null && store.gameObject.activeInHierarchy) { key = store; return Kind.Merchant; }
                if (b.tileboard != null && b.currentStateType == StateType.TREASURE_CHEST_OPENING)
                {
                    if (Now - prizeCheck > 0.25f) { prizeCheck = Now; prize = UnityEngine.Object.FindObjectOfType(typeof(TreasureChestSelectPrize)) as TreasureChestSelectPrize; }
                    if (prize != null && prize.gameObject.activeInHierarchy) { key = prize; return Kind.Prize; }
                }
                key = b; return Kind.Battle;
            }
            if (screen != null) { key = screen; return Kind.Screen; }
            return Kind.None;
        }

        public void Update()
        {
            if (Keys.Down(KeyCode.F8)) { Speech.Now(Speech.Last); return; }
            bool trans = Singleton<SceneManager>.exists && Singleton<SceneManager>.Instance.inTransition;
            if (trans) { if (!loading) { loading = true; Speech.Queue("Loading"); } ctxKey = null; battle.Ended(); return; }
            loading = false;

            Component key; Kind k = FindContext(out key);
            Battle b = Singleton<Battle>.exists ? Singleton<Battle>.Instance : null;
            if (b != null && !(k == Kind.Screen)) battle.Track(b); else battle.Ended();

            if (key != ctxKey)
            {
                ctxKey = key; kind = k; ctxTime = sigTime = textTime = Now; announced = false;
                elems.Clear(); focus = -1; focusKey = null; focusSaid = null; known.Clear(); sig = textSig = 0; lastBuild = 0f;
                if (pendCtx != key) pendFrame = -1;
            }
            kind = k;
            if (key == null) return;
            if (Keys.Down(KeyCode.F9)) { Speech.Now(k == Kind.Battle ? BattleKeys : MenuKeys); return; }
            if (k == Kind.Battle) { battle.Update(b); return; }

            if (WaitingForKeyBinding()) { pendFrame = -1; return; }
            RunPending();
            if (ctxKey == null || !ctxKey) return;

            bool input = Keys.Any;
            if (input || Now - lastBuild > 0.15f) Rebuild();
            if (!announced)
            {
                if ((Now - ctxTime > 0.35f && Now - sigTime > 0.2f) || Now - ctxTime > 2.5f) Announce();
            }
            else Follow();
            if (input) HandleKeys(b);
        }

        const string MenuKeys = "Arrow keys: move through items. Left and right also change sliders. Tab and Shift Tab: jump between sections. Home and End: first and last item. Enter or Space: activate. Page Up and Page Down: change shop tab, or star on the map. Escape: back or close. F5: read the whole screen. F8: repeat.";
        const string BattleKeys = "Type letters to spell a word. Backspace: remove the last letter. Enter: attack. Arrow keys: explore the letter board, with each tile's value and effect. Right Control or Delete: use the tile you are on. Home: full details of that tile. F2: your health and potions. F3: the enemy. F4: your word and its damage. F5: read the board. F6: word definition. F7: progress. F8: repeat. F11: turn column and row on or off when exploring the board. 1: health potion. 2: purify potion. Left Control: swap all letters, which uses your turn. F1: game help. Escape: pause.";

        bool WaitingForKeyBinding()
        {
            PopupKeyBindings p = ctxKey as PopupKeyBindings;
            if (p == null) return false;
            List<CmpKeyBinding> l = F.Get<List<CmpKeyBinding>>(p, "mKeyBindingComponents");
            if (l != null) foreach (CmpKeyBinding c in l) if (F.Get<bool>(c, "mWaitingForBinding")) return true;
            return false;
        }

        // ---------- keys ----------
        void HandleKeys(Battle b)
        {
            bool shift = Keys.Held(KeyCode.LeftShift) || Keys.Held(KeyCode.RightShift);
            if (Keys.Down(KeyCode.DownArrow)) Step(1);
            else if (Keys.Down(KeyCode.UpArrow)) Step(-1);
            else if (Keys.Down(KeyCode.RightArrow)) Side(1);
            else if (Keys.Down(KeyCode.LeftArrow)) Side(-1);
            else if (Keys.Down(KeyCode.Home)) FocusOn(0, true);
            else if (Keys.Down(KeyCode.End)) FocusOn(elems.Count - 1, true);
            else if (Keys.Down(KeyCode.Tab)) Jump(shift ? -1 : 1);
            else if (Keys.Down(KeyCode.PageDown)) SwitchTab(1);
            else if (Keys.Down(KeyCode.PageUp)) SwitchTab(-1);
            else if (Keys.Down(KeyCode.F5)) Speech.Now((ContextName().Length > 0 ? ContextName() + ". " : "") + (ctxKey is PopupComic ? Comics.Text(ctxKey as PopupComic) + " Press Enter to continue." : Everything()));
            else if (b != null && (kind == Kind.Merchant || kind == Kind.Prize) && Keys.Down(KeyCode.F2)) Speech.Now(BattleReader.PlayerText(b));
            else if (b != null && (kind == Kind.Merchant || kind == Kind.Prize) && Keys.Down(KeyCode.F7)) Speech.Now(BattleReader.ProgressText(b));
            else if (Keys.Down(KeyCode.Return) || Keys.Down(KeyCode.KeypadEnter) || Keys.Down(KeyCode.Space)) Defer(false);
            else if (Keys.Down(KeyCode.Escape)) Defer(true);
        }

        // The game itself handles Enter, Space and Escape in some windows. Wait two frames, and act only if it did not.
        void Defer(bool escape)
        {
            pendCtx = ctxKey; pendFrame = Time.frameCount + 2; pendEscape = escape;
            pendElem = !escape && focus >= 0 && focus < elems.Count ? elems[focus] : null;
            Speech.Stop(); userTime = Now;
        }

        void RunPending()
        {
            if (pendFrame < 0 || Time.frameCount < pendFrame) return;
            pendFrame = -1;
            if (pendCtx != ctxKey) return;
            CalloutBase c = ctxKey as CalloutBase;
            if (c != null)
            {
                if (pendElem != null && pendElem.Actionable) { pendElem.Activate(); return; }
                if (c.calloutData != null && (c.calloutData.closeOnTouchCallout || c.calloutData.closeOnTouchOutsideCallout)) { Singleton<CalloutManager>.Instance.CloseCallout(); return; }
                if (!pendEscape) return;
                foreach (Elem e in elems) if (e.Actionable) { e.Activate(); return; }
                return;
            }
            PopupClickToContinueBase cc = ctxKey as PopupClickToContinueBase;
            if (cc != null && F.Get<bool>(cc, "mAllowClicks")) { AccessTools.Method(typeof(PopupClickToContinueBase), "ClickShieldClicked").Invoke(cc, null); return; }
            if (pendEscape || pendElem == null) return;
            if (pendElem.Key == null || !pendElem.Key) return;
            if (!pendElem.Enabled) { Speech.Now(pendElem.Text + ", unavailable"); return; }
            if (pendElem.Activate != null) { userTime = Now; pendElem.Activate(); lastBuild = 0f; }
            else if (pendElem.IsText && !(ctxKey is PopupClickToContinueBase)) Speech.Now(pendElem.Say());
        }

        void Step(int d)
        {
            if (elems.Count == 0) { Speech.Now("Nothing here"); return; }
            int n = focus + d;
            if (n < 0 || n >= elems.Count) { Speech.Now((d < 0 ? "Top. " : "Bottom. ") + (focus >= 0 && focus < elems.Count ? elems[focus].Say() : "")); return; }
            FocusOn(n, true);
        }
        void Side(int d)
        {
            if (focus >= 0 && focus < elems.Count && elems[focus].Adjust != null) { elems[focus].Adjust(d); userTime = Now; Rebuild(); SayFocus(true); return; }
            Step(d);
        }
#if TEST
        public static Navigator T; 
        public void Click(string text)
        {
            for (int i = 0; i < elems.Count; i++) if (elems[i].Text.ToLower().StartsWith(text)) { FocusOn(i, true); Defer(false); return; }
            Plugin.Log.LogInfo("NOT FOUND " + text);
        }
#endif
        void Jump(int d)
        {
            if (elems.Count == 0) return;
            int i = Mathf.Clamp(focus, 0, elems.Count - 1), s = elems[i].Section;
            if (d > 0) { while (i < elems.Count && elems[i].Section == s) i++; if (i >= elems.Count) i = 0; }
            else
            {
                while (i >= 0 && elems[i].Section == s) i--;
                if (i < 0) i = elems.Count - 1;
                s = elems[i].Section; while (i > 0 && elems[i - 1].Section == s) i--;
            }
            FocusOn(i, true);
        }
        void SwitchTab(int d)
        {
            PopupBase p = ctxKey as PopupBase;
            tk2dUIExtTabContainerShop shop = p != null ? F.Get<tk2dUIExtTabContainerShop>(p, "tabContainer") : null;
            if (shop != null)
            {
                int n = F.Int(shop, "mNumTabsToShow"), t = shop.selectedTab;
                for (int i = 0; i < n; i++)
                {
                    t = (t + d + n) % n;
                    if (shop.tabs[t].gameObject.activeSelf && shop.tabs[t].Col() != null && shop.tabs[t].Col().enabled) break;
                }
                Speech.Stop(); shop.SelectTab(t); userTime = Now; Rebuild(); MarkKnown(); wantDefault = true; return;
            }
            CmpStageDetails det = ctxKey is ScreenMap ? F.Get<CmpStageDetails>(ctxKey, "mStageDetails") : null;
            if (det != null)
            {
                Speech.Stop(); int n = det.stageDetailsTabContainer.tabs.Length;
                det.stageDetailsTabContainer.SelectTab((det.stageDetailsTabContainer.selectedTab + d + n) % n);
                userTime = Now; Rebuild(); MarkKnown(); Speech.Now(StageDetailText(det)); return;
            }
            Step(d * 5 < 0 ? Mathf.Max(-focus, -5) : Mathf.Min(elems.Count - 1 - focus, 5));
        }

        void FocusOn(int i, bool interrupt)
        {
            if (elems.Count == 0) return;
            focus = Mathf.Clamp(i, 0, elems.Count - 1); focusKey = elems[focus].Key; focusSub = elems[focus].Sub;
            SayFocus(interrupt);
        }
        void SayFocus(bool interrupt)
        {
            if (focus < 0 || focus >= elems.Count) return;
            string text = elems[focus].Say();
            bool again = !interrupt && text == focusSaid && Now - focusTime < 1.5f;
            focusSaid = text; focusTime = Now;
            if (again) return;
            if (interrupt) Speech.Now(focusSaid); else Speech.Queue(focusSaid);
        }

        // ---------- announcing ----------
        void Announce()
        {
            announced = true;
            string text = ReadsAll() ? Everything(true) : "";
            string name = ContextName();
            if (ctxKey is PopupComic) text = Comics.Text(ctxKey as PopupComic) + " Press Enter to continue.";
            Speech.Queue(name + (name.Length > 0 ? ". " : "") + text);
            MarkKnown();
            focus = Default(); if (focus >= 0) { focusKey = elems[focus].Key; focusSub = elems[focus].Sub; if (elems[focus].Actionable || !ReadsAll()) SayFocus(false); }
        }
        bool ReadsAll()
        {
            if (kind == Kind.Dialog || kind == Kind.Callout) return true;
            if (kind == Kind.Screen) return ctxKey is ScreenGameOver || ctxKey is ScreenGameOverEndless;
            return kind == Kind.Popup && !(ctxKey is PopupShop || ctxKey is PopupKeyBindings || ctxKey is PopupComicSelector || ctxKey is PopupHelp || ctxKey is PopupCharacterDetails || ctxKey is PopupShopEndless);
        }
        void MarkKnown() { foreach (Elem e in elems) if (e.IsText) known.Add(e.Text); }

        // Keep the focus, and speak text that appears while the window is open.
        void Follow()
        {
            if (wantDefault && Now - sigTime > 0.15f && Now - userTime > 0.15f)
            {
                wantDefault = false; MarkKnown(); int d = Default();
                PopupShop ps = ctxKey as PopupShop; if (ps != null) Speech.Queue(ShopTab(ps.tabContainer));
                FocusOn(d < 0 ? 0 : d, false); return;
            }
            bool recent = Now - userTime < 2.5f;
            if (Now - textTime > (recent ? 0.3f : 0.7f) && (recent || ReadsAll()))
            {
                List<string> fresh = new List<string>();
                foreach (Elem e in elems) if (e.IsText && !known.Contains(e.Text)) fresh.Add(e.Text);
                known.Clear(); MarkKnown();
                if (fresh.Count > 0) Speech.Queue(Txt.Join(". ", fresh));
            }
            if (Now - sigTime < 0.25f || elems.Count == 0) return;
            if (focus < 0 || focus >= elems.Count || focusKey == null || !focusKey || elems[focus].Key != focusKey)
            { int d = Default(); FocusOn(d < 0 ? 0 : d, false); return; }
            string now = elems[focus].Say();
            if (now != focusSaid) { if (recent) SayFocus(false); else focusSaid = now; }
        }

        int Default()
        {
            if (ctxKey is ScreenMap)
            {
                DefStage cur = F.Get<DefStage>(F.Get<CmpStageDetails>(ctxKey, "mStageDetails"), "mStageDef");
                for (int i = 0; i < elems.Count; i++) { MapStageButton b = elems[i].Key as MapStageButton; if (b != null && cur != null && b.stageDefId == cur.defId) return i; }
            }
            ShopBook book = ActiveShop() as ShopBook;
            if (book != null && F.Get<bool>(book, "mWaitingForSwapClick")) for (int i = 0; i < elems.Count; i++) if (elems[i].Key is CmpBookShopEquipSlot) return i;
            for (int i = 0; i < elems.Count; i++) if (elems[i].Key is ShopItemBase && F.Get<ShopItemBase>(ActiveShop(), "mCurSelectedItem") == elems[i].Key) return i;
            for (int i = 0; i < elems.Count; i++) if (elems[i].Key is ShopItemBase) return i;
            if (ctxKey is PopupHelp || ctxKey is PopupComicSelector) for (int i = 0; i < elems.Count; i++) if (elems[i].Actionable && !elems[i].Text.StartsWith("Close") && !elems[i].Text.StartsWith("Exit")) return i;
            if (ctxKey is ErrorMessageBox) for (int i = 0; i < elems.Count; i++) if (elems[i].Actionable && elems[i].Text.ToLower().StartsWith("exit")) return i;
            if (ctxKey is PopupPause || ctxKey is PopupPauseEndless) for (int i = 0; i < elems.Count; i++) if (elems[i].Text.StartsWith("Resume")) return i;
            if (ctxKey is ScreenStats || ctxKey is ScreenAchievements || ctxKey is ScreenCredits) return elems.Count > 0 ? 0 : -1;
            // On the results screen prefer the navigation buttons to the row of stars.
            foreach (string key in ctxKey is ScreenGameOver && !Singleton<GameSettings>.Instance.finishedStage ? new[] { "ButtonRetry", "ButtonMap" } : new[] { "ButtonNextStage", "ButtonMap" })
            {
                string label = Txt.Loc(key).ToLower();
                if (label.Length > 0 && (ctxKey is ScreenGameOver)) for (int i = 0; i < elems.Count; i++) if (elems[i].Actionable && elems[i].Text.ToLower().StartsWith(label)) return i;
            }
            for (int i = 0; i < elems.Count; i++) if (elems[i].Actionable && elems[i].Key.GetComponent<ButtonGameOverNavigation>() != null) return i;
            for (int i = 0; i < elems.Count; i++) if (elems[i].Actionable) return i;
            return elems.Count > 0 ? 0 : -1;
        }

        ShopBase ActiveShop()
        {
            PopupBase p = ctxKey as PopupBase; if (p == null) return null;
            tk2dUIExtTabContainerShop t = F.Get<tk2dUIExtTabContainerShop>(p, "tabContainer");
            return t == null ? null : t.contents[t.selectedTab].GetComponent<ShopBase>();
        }
        static string ShopTab(tk2dUIExtTabContainerShop t)
        {
            ShopTabButton b = t.tabs[t.selectedTab].GetComponent<ShopTabButton>();
            return (b != null ? Txt.Clean(b.nameLabel.text) : "Shop") + " tab";
        }

        string ContextName()
        {
            string n = ctxKey.GetType().Name;
            switch (n)
            {
                case "ScreenTitle": return "Letter Quest, title screen";
                case "ScreenMap": return "Map";
                case "ScreenGameOver": return Singleton<GameSettings>.Instance.finishedStage ? "Stage finished" : "Stage failed";
                case "ScreenGameOverEndless": return "Endless mode results";
                case "PopupComic": return "Comic " + Comics.Id(ctxKey as PopupComic);
                case "PopupComicSelector": return "Comics";
                case "PopupStoryQuestList": return "Quests";
                case "PopupShop": return "Shop, " + ShopTab((ctxKey as PopupShop).tabContainer);
                case "PopupShopEndless": return "Equipment";
                case "PopupPause": case "PopupPauseEndless": return "Paused";
                case "PopupKeyBindings": return "Key bindings";
                case "PopupAwardBookXp": return "Book experience";
                case "PopupHelp": return "Help. Choose a topic";
                case "MerchantStore": return "Merchant";
                case "TreasureChestSelectPrize": return "Chest open. Choose a prize";
                case "PopupReward": case "PopupShowTextInfo": return "";
            }
            if (kind == Kind.Dialog || kind == Kind.Callout) return "";
            if (n.StartsWith("Screen")) n = n.Substring(6); else if (n.StartsWith("Popup")) n = n.Substring(5);
            return Txt.Pretty(n);
        }
        string Everything() { return Everything(false); }
        string Everything(bool textOnly)
        {
            List<string> p = new List<string>();
            foreach (Elem e in elems) if (e.IsText || !textOnly) p.Add(e.Say());
            return Txt.Join(". ", p);
        }
        string AllText(GameObject go)
        {
            List<string> p = new List<string>();
            foreach (tk2dTextMesh t in go.GetComponentsInChildren<tk2dTextMesh>()) p.Add(Txt.Clean(t.text));
            return Txt.Join(". ", p);
        }

        // ---------- building the item list ----------
        class FieldSet { public FieldInfo[] Items, Labels; }
        static readonly Dictionary<Type, FieldSet> fieldSets = new Dictionary<Type, FieldSet>();
        static FieldSet Fields(Type t)
        {
            FieldSet s; if (fieldSets.TryGetValue(t, out s)) return s;
            List<FieldInfo> a = new List<FieldInfo>(), l = new List<FieldInfo>();
            for (Type c = t; c != null && c != typeof(MonoBehaviour); c = c.BaseType)
                foreach (FieldInfo f in c.GetFields(All | BindingFlags.DeclaredOnly))
                {
                    if (f.FieldType == typeof(tk2dUIItem)) { if (f.Name.ToLower().IndexOf("parent") < 0) a.Add(f); }
                    else if (f.FieldType == typeof(tk2dTextMesh)) l.Add(f);
                }
            s = new FieldSet { Items = a.ToArray(), Labels = l.ToArray() }; fieldSets[t] = s; return s;
        }
        static readonly Dictionary<string, string> Prefix = new Dictionary<string, string>
        {
            { "hpLabel", "Health" }, { "attackLabel", "Attack" }, { "currencyLabel", "Reward" }, { "bookXpLabel", "Book experience" },
            { "gemsLabel", "Gems" }, { "starsLabel", "Stars" }, { "platinumStarsLabel", "Crystal stars" }, { "gemCostLabel", "Cost in gems" },
            { "gemRewardLabel", "Reward in gems" }, { "rewardAmountLabel", "Reward in gems" }, { "gemsRewardedLabel", "Reward in gems" },
            { "guessesRemainingLabel", "Guesses left" }, { "tipLabel", "Tip" }
        };
        static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            { "baconBanditsButton", "Bacon Bandit Games website, opens your browser" }, { "twitterButton", "Twitter, opens your browser" },
            { "facebookButton", "Facebook, opens your browser" }, { "saveSelectButton", "Change save file" }, { "applyResolutionButton", "Apply resolution" },
            { "previousResolutionButton", "Previous resolution" }, { "nextResolutionButton", "Next resolution" }, { "prevButton", "Previous character" },
            { "nextButton", "Next character" }, { "tipLabelUiItem", "Next tip" }, { "okayButton", "Okay" }, { "buyButtonUiItem", "Buy" }, { "buyButtonUIItem", "Buy" },
            { "equipButtonUiItem", "Equip" }, { "playButton", "Play" }
        };

        readonly HashSet<Transform> eaten = new HashSet<Transform>();
        readonly Dictionary<Component, string> names = new Dictionary<Component, string>();
        readonly HashSet<Component> skip = new HashSet<Component>();
        List<Elem> build;

        Elem Add(Component key, int sub, string text, Action act)
        {
            text = Txt.Clean(text);
            Elem e = new Elem { Key = key, Sub = sub, Text = text, Activate = act, IsText = act == null, Section = SectionOf(key.transform) };
            Bounds b; Collider c = key.Col() ?? key.GetComponentInChildren<Collider>(); Renderer r = key.Rend();
            if (act == null && key is tk2dTextMesh) c = null;
            if (c != null) b = c.bounds; else if (r != null) b = r.bounds; else b = new Bounds(key.transform.position, Vector3.zero);
            e.X = b.min.x + sub * 0.001f; e.Y = b.max.y; e.Cx = b.center.x; e.Cy = b.center.y;
            if (text.Length > 0) build.Add(e);
            return e;
        }
        void Eat(Component c) { eaten.Add(c.transform); }
        bool IsEaten(Transform t) { Transform root = ctxKey.transform; while (t != null) { if (eaten.Contains(t)) return true; if (t == root) break; t = t.parent; } return false; }
        T Up<T>(Transform t) where T : Component { while (t != null) { T c = t.GetComponent<T>(); if (c != null) return c; t = t.parent; } return null; }

        int SectionOf(Transform t)
        {
            if (Up<CmpScreenHeader>(t) != null) return 9;
            if (ctxKey is ScreenMap) return Up<MapStageButton>(t) != null ? 0 : 1;
            if (ctxKey is PopupShop || ctxKey is PopupShopEndless)
            {
                if (Up<ShopTabButton>(t) != null) return 0;
                if (Up<ShopItemBase>(t) != null) return 1;
                if (Up<CmpBookShopEquipSlot>(t) != null) return 3;
                return Up<ShopBase>(t) != null ? 2 : 4;
            }
            return 1;
        }

        static bool Has(tk2dUIItem u, string ev) { FieldInfo f = F.Info(typeof(tk2dUIItem), ev); return f != null && f.GetValue(u) != null; }
        static bool Clickable(tk2dUIItem u)
        {
            return Has(u, "OnClick") || Has(u, "OnClickUIItem") || !string.IsNullOrEmpty(u.SendMessageOnClickMethodName) || u.GetComponent<tk2dUIToggleButton>() != null;
        }

        bool Visible(Component c, float x, float y)
        {
            if (kind != Kind.Screen || c is MapStageButton || ctxKey is ScreenMap) return true;
            Transform t = c.transform; bool scroll = Up<tk2dUIScrollableArea>(t) != null;
            float w = Helpers.ScreenExtentsWidth, h = Helpers.ScreenExtentsHeight;
            if (x < 0f || x > w) return false;
            return scroll || (y > 0f && y < h);
        }

        void Rebuild()
        {
            lastBuild = Now; build = new List<Elem>(); eaten.Clear(); names.Clear(); skip.Clear();
            GameObject root = ctxKey.gameObject;
            MonoBehaviour[] all = root.GetComponentsInChildren<MonoBehaviour>();
            foreach (MonoBehaviour m in all)
            {
                if (m == null) continue;
                tk2dUIScrollableArea area = m as tk2dUIScrollableArea;
                if (area != null && area.backgroundUIItem != null) skip.Add(area.backgroundUIItem);
                tk2dUIScrollbar bar = m as tk2dUIScrollbar;
                if (bar != null) { if (bar.barUIItem) skip.Add(bar.barUIItem); if (bar.thumbBtn) skip.Add(bar.thumbBtn); if (bar.upButton) skip.Add(bar.upButton); if (bar.downButton) skip.Add(bar.downButton); }
                CalloutBase cb = m as CalloutBase; if (cb != null && cb.uiItem != null) skip.Add(cb.uiItem);
                MapScroller ms = m as MapScroller; if (ms != null && ms.uiItem != null) skip.Add(ms.uiItem);
                if (m.GetType().Name.StartsWith("tk2d")) continue;
                FieldSet s = Fields(m.GetType());
                foreach (FieldInfo f in s.Items) { Component v = f.GetValue(m) as tk2dUIItem; if (v != null && (f.Name != "uiItem" || !names.ContainsKey(v))) names[v] = f.Name; }
                foreach (FieldInfo f in s.Labels) { Component v = f.GetValue(m) as tk2dTextMesh; if (v != null) names[v] = f.Name; }
            }
            if (ctxKey is PopupClickToContinueBase) { tk2dTextMesh go = F.Get<tk2dTextMesh>(ctxKey, "mClickToContinueLabel"); if (go != null) Eat(go); }
            foreach (MonoBehaviour m in all) if (m != null && !IsEaten(m.transform)) Special(m);
            foreach (MonoBehaviour m in all) if (m != null) PairedLabels(m);
            foreach (MonoBehaviour m in all) { tk2dUIItem u = m as tk2dUIItem; if (u != null) Button(u); }
            foreach (MonoBehaviour m in all) { tk2dTextMesh t = m as tk2dTextMesh; if (t != null) Label(t); }

            build.RemoveAll(delegate(Elem e) { return !Visible(e.Key, e.Cx, e.Cy); });
            Sort(build);
            Component fk = focusKey; elems = build; int found = -1;
            if (fk != null) for (int i = 0; i < elems.Count; i++) if (elems[i].Key == fk && elems[i].Sub == focusSub) { found = i; break; }
            focus = found;
            int h = elems.Count, th = 7;
            foreach (Elem e in elems) { h = h * 31 + e.Key.GetInstanceID() + e.Sub; if (e.IsText) th = th * 31 + e.Text.GetHashCode(); }
            if (h != sig) { sig = h; sigTime = Now; }
            if (th != textSig) { textSig = th; textTime = Now; }
        }

        static void Sort(List<Elem> l)
        {
            // Reading order: rows from the top, each row from the left.
            l.Sort(delegate(Elem a, Elem b) { int c = a.Section.CompareTo(b.Section); return c != 0 ? c : b.Y.CompareTo(a.Y); });
            int i = 0;
            while (i < l.Count)
            {
                int j = i + 1;
                while (j < l.Count && l[j].Section == l[i].Section && l[i].Y - l[j].Y < 9f) j++;
                l.Sort(i, j - i, RowOrder.I); i = j;
            }
        }
        class RowOrder : IComparer<Elem> { public static readonly RowOrder I = new RowOrder(); public int Compare(Elem a, Elem b) { return a.X.CompareTo(b.X); } }

        static string Bar(ProgressBarHorizontal p)
        {
            if (p == null || !p.gameObject.activeInHierarchy) return "";
            float max = F.Get<float>(p, "mMaxAmount"), cur = F.Get<float>(p, "mCurAmount");
            return max > 0 ? Mathf.RoundToInt(cur) + " of " + Mathf.RoundToInt(max) : "";
        }
        static string L(tk2dTextMesh t) { return t != null && t.gameObject.activeInHierarchy ? Txt.Clean(t.text) : ""; }
        static bool Shown(Component c) { return c != null && c.gameObject.activeInHierarchy; }

        void Button(tk2dUIItem u)
        {
            if (skip.Contains(u) || IsEaten(u.transform) || !u.enabled) return;
            UpDownDisabledButton d = u.GetComponent<UpDownDisabledButton>();
            if (d == null && u.transform.parent != null) { UpDownDisabledButton pd = u.transform.parent.GetComponent<UpDownDisabledButton>(); if (pd != null && pd.boxCollider != null && pd.boxCollider.gameObject == u.gameObject) d = pd; }
            bool off = d != null && d.disabled;
            if (!off && (u.Col() == null || !u.Col().enabled)) return;
            if (!Clickable(u)) return;
            string field; names.TryGetValue(u, out field); if (field == null) field = "";
            string low = (u.name + " " + field).ToLower();
            if (low.IndexOf("shield") >= 0 || low.IndexOf("overlay") >= 0 || field == "showHideButtonUiItem") return;
            List<string> p = new List<string>();
            foreach (tk2dTextMesh t in u.GetComponentsInChildren<tk2dTextMesh>()) p.Add(Txt.Clean((t.text ?? "").Replace("\\n", " ").Replace('\n', ' ')));
            string text = Txt.Join(", ", p), given;
            if (Names.TryGetValue(field, out given)) text = text.Length == 0 ? given : (field == "buyButtonUiItem" && text.ToLower().IndexOf("buy") < 0 ? "Buy, " + text : text);
            if (text.Length == 0)
            {
                string id = field.Length > 0 && field != "uiItem" && field != "button" ? field : u.name.Replace("(Clone)", "");
                foreach (string cut in new[] { "UiItem", "UIItem", "Desktop", "Button", "button", "mClick" }) id = id.Replace(cut, "");
                text = Txt.Pretty(id.Trim());
#if TEST
                Plugin.Log.LogInfo("UNNAMED " + u.name + " field=" + field + " parent=" + u.transform.parent);
#endif
                if (text.Length == 0) text = "Button";
            }
            text = text.TrimEnd(':', ' ');
            if (text == text.ToUpper() && text.Length > 1) text = text.Substring(0, 1) + text.Substring(1).ToLower();
            if (field == "musicTypeButton") text = "Soundtrack: " + text;
            Eat(u);
            tk2dUIItem item = u; Elem e = Add(u, 0, text, delegate { item.SimulateClick(); });
            e.Enabled = !off; e.Role = "button";
            tk2dUIToggleButton tg = u.GetComponent<tk2dUIToggleButton>();
            if (tg != null) e.Role = "checkbox, " + (tg.IsOn ? "on" : "off");
        }

        void Label(tk2dTextMesh t)
        {
            if (skip.Contains(t) || IsEaten(t.transform) || t.Rend() == null || !t.Rend().enabled) return;
            string s = Txt.Clean(t.text); if (s.Length == 0) return;
            string f, pre; if (names.TryGetValue(t, out f) && Prefix.TryGetValue(f, out pre) && !s.ToLower().StartsWith(pre.ToLower())) s = pre + ": " + s;
            Add(t, 0, s, null);
        }

        void PairedLabels(MonoBehaviour m)
        {
            tk2dTextMesh a = F.Get<tk2dTextMesh>(m, "statNamesLabel") ?? F.Get<tk2dTextMesh>(m, "statHeadingsLabel") ?? F.Get<tk2dTextMesh>(m, "headingsLabel");
            tk2dTextMesh v = F.Get<tk2dTextMesh>(m, "statValuesLabel") ?? F.Get<tk2dTextMesh>(m, "valuesLabel");
            if (a == null || v == null || !Shown(a) || IsEaten(a.transform)) return;
            string[] n = a.text.Replace("\\n", "\n").Split('\n'), w = v.text.Replace("\\n", "\n").Split('\n');
            for (int i = 0; i < n.Length; i++)
            {
                Elem e = Add(a, i, Txt.Clean(n[i]) + (i < w.Length ? ": " + Txt.Clean(w[i]) : ""), null);
            }
            Eat(a); Eat(v);
        }

        // Things whose meaning is partly in pictures.
        void Special(MonoBehaviour m)
        {
            MapStageButton stage = m as MapStageButton;
            if (stage != null)
            {
                Eat(stage); DefStage d = F.Get<DefStage>(stage, "mStageDef"); if (d == null || stage.uiItem == null) return;
                Elem e = Add(stage, 0, StageText(d), delegate { stage.uiItem.SimulateClick(); AfterStage(); });
                e.X = d.optionalStageNumber > 0 ? 1000 + d.optionalStageNumber : d.stageNumberForDisplayOnMap; e.Y = 0f; return;
            }
            StageDetailsTabButton tab = m as StageDetailsTabButton;
            if (tab != null)
            {
                Eat(tab); DefStage d = tab.stageDef;
                Elem e = Add(tab, 0, StarName(tab.starType) + (d != null ? d.stageData.StarEarned(tab.starType) ? ", earned" : ", not earned" : ""), delegate { tab.button.SimulateClick(); });
                e.Role = "tab" + (tab.toggleButton.IsOn ? ", selected" : ""); return;
            }
            ShopTabButton st = m as ShopTabButton;
            if (st != null)
            {
                Eat(st); if (st.Col() != null && !st.Col().enabled) return;
                Elem e = Add(st, 0, L(st.nameLabel) + (Shown(st.newLabel) ? ", new items" : "") + (Shown(st.canAffordSprite) ? ", can afford something" : ""), delegate { st.button.SimulateClick(); MarkKnownSoon(); });
                e.Role = "tab" + (st.toggleButton.IsOn ? ", selected" : ""); return;
            }
            ShopItemBase it = m as ShopItemBase;
            if (it != null) { Eat(it); Add(it, 0, ShopItemText(it), delegate { it.uiItem.SimulateClick(); AfterItem(); }); return; }
            MerchantItem mi = m as MerchantItem;
            if (mi != null)
            {
                Eat(mi); DefMerchantItem d = mi.merchantItemDef; if (d == null) return;
                Add(mi, 0, d.name + ". " + (d.soldOut ? "Sold out" : d.cost + (Singleton<GameSettings>.Instance.endlessMode ? " coins" : " gems") + (Singleton<Battle>.Instance.player.CanAfford(d.cost) ? "" : ", cannot afford") + ". " + Txt.Clean(d.description)), delegate { mi.uiItem.SimulateClick(); AfterItem(); }); return;
            }
            CmpBookShopEquipSlot slot = m as CmpBookShopEquipSlot;
            if (slot != null)
            {
                Eat(slot); DataBook bk = slot.bookData;
                Add(slot, 0, "Book slot " + (slot.index + 1) + ": " + (bk != null ? bk.bookDef.name + ", level " + bk.level : slot.index < Singleton<PlayerDataManager>.Instance.numBookSlotsUnlocked ? "empty" : "locked"), delegate { slot.uiItem.SimulateClick(); }); return;
            }
            TreasureChestPrize pr = m as TreasureChestPrize;
            if (pr != null) { Eat(pr); Add(pr, 0, L(pr.prizeName), delegate { pr.chooseButton.SimulateClick(); }).Role = "prize"; return; }
            CmpSaveFile sf = m as CmpSaveFile;
            if (sf != null) { SaveFile(sf); return; }
            CmpQuest q = m as CmpQuest;
            if (q != null)
            {
                Eat(q); if (q.questData == null) { Add(q, 0, "No quest in this place", null); return; }
                DefQuest qd = q.questData.questDef; int gems = qd.rewardGems * (Singleton<PlayerDataManager>.Instance.gemDoublerActive ? 2 : 1);
                Add(q, 0, "Quest: " + Txt.Clean(q.questData.description) + ". " + (q.questData.isFinished ? "Complete" : Bar(q.progressBar)) + ". Reward " + gems + " gems", null);
                if (Shown(q.purchaseButton)) Add(q, 1, "Skip this quest for " + L(q.purchaseButtonLabel) + " gems", delegate { q.purchaseButton.SimulateClick(); }).Role = "button";
                return;
            }
            AchievementListItem ach = m as AchievementListItem;
            if (ach != null) { Eat(ach); Add(ach, 0, L(ach.nameLabel) + ". " + L(ach.descLabel) + ". " + Bar(ach.progressBar), null); return; }
            CmpAwardXpBook ab = m as CmpAwardXpBook;
            if (ab != null) { Eat(ab); Add(ab, 0, "Book " + (ab.index + 1) + ": " + L(ab.bookNameLabel) + ". " + L(ab.levelUpLabel) + " " + L(ab.nextXpLabel) + ". " + L(ab.bonusDescLabel), null); return; }
            CmpKeyBinding kb = m as CmpKeyBinding;
            if (kb != null)
            {
                Eat(kb); string act = L(kb.actionNameLabel);
                Add(kb, 0, act + ": " + Txt.Clean(kb.bindButton1Label.text), delegate { Speech.Now("Press the new key"); kb.bindButton1.uiItem.SimulateClick(); }).Role = "button";
                Add(kb, 1, act + ", second key: " + Txt.Clean(kb.bindButton2Label.text).Replace("-----", "none"), delegate { Speech.Now("Press the new key"); kb.bindButton2.uiItem.SimulateClick(); }).Role = "button";
                return;
            }
            HelpButton hb = m as HelpButton;
            if (hb != null) { Eat(hb); Add(hb, 0, HelpName(hb), delegate { hb.uiItem.SimulateClick(); }).Role = "help topic"; return; }
            ComicButton cm = m as ComicButton;
            if (cm != null) { Eat(cm); Add(cm, 0, "Comic " + F.Int(cm, "mComicId") + (F.Get<bool>(cm, "mComicUnlocked") ? "" : ", locked"), delegate { cm.uiItem.SimulateClick(); }).Role = "button"; return; }
            CmpResultsStarButton rs = m as CmpResultsStarButton;
            if (rs != null)
            {
                Eat(rs); StageStarType ty = F.Get<StageStarType>(rs, "mStarType"); DefStage d = Singleton<GameSettings>.Instance.stageDef;
                Elem e = Add(rs, 0, StarName(ty) + (d != null ? d.stageData.StarEarned(ty) ? ", earned" : ", not earned, play for it" : ""), delegate { rs.uiItem.SimulateClick(); });
                e.Enabled = !rs.button.disabled; e.Section = 2; return;
            }
            ButtonHeaderNavigation nb = m as ButtonHeaderNavigation;
            if (nb != null) { Eat(nb); Add(nb, 0, L(nb.label) + (Shown(nb.newLabel) ? ", new" : ""), delegate { nb.uiItem.SimulateClick(); }).Role = "button"; return; }
            ScreenOptions so = m as ScreenOptions;
            if (so != null) { Slider(so.soundSlider, "Sound volume"); Slider(so.musicSlider, "Music volume"); return; }
            CmpStageDetails sd = m as CmpStageDetails;
            if (sd != null) { DefStage d = F.Get<DefStage>(sd, "mStageDef"); if (d != null) { Elem e = Add(sd, 5, "On the way: " + Timeline(d), null); if (sd.stageNameLabel != null && sd.stageNameLabel.Rend() != null) { e.Y = sd.stageNameLabel.Rend().bounds.max.y; e.X = sd.stageNameLabel.Rend().bounds.max.x + 1f; } } return; }
        }

        void Slider(tk2dUIScrollbar s, string name)
        {
            if (s == null) return; Eat(s);
            Elem e = Add(s, 0, name + " " + Mathf.RoundToInt(s.Value * 100f) + " percent", null);
            e.IsText = false; e.Role = "slider"; if (s.barUIItem != null && s.barUIItem.Col() != null) { e.X = s.barUIItem.Col().bounds.min.x; e.Y = s.barUIItem.Col().bounds.max.y; }
            e.Adjust = delegate(int d) { s.Value = Mathf.Clamp01(Mathf.Round((s.Value + d * 0.1f) * 10f) / 10f); };
        }

        void SaveFile(CmpSaveFile sf)
        {
            Eat(sf); PlayerDataManager pd = Singleton<PlayerDataManager>.Instance; string n = "Save file " + (sf.index + 1);
            if (pd.SaveFileHasBeenUsed(sf.index))
            {
                Add(sf, 0, n + ". " + (Shown(sf.difficultyLabel) ? L(sf.difficultyLabel) + ". " : "") + "Played " + L(sf.playTimeLabel) + ", " + L(sf.gemsLabel) + " gems, " + L(sf.starsLabel).Replace("/", " of ") + " stars, " + L(sf.platinumStarsLabel).Replace("/", " of ") + " crystal stars", delegate { sf.saveSlotButton.SimulateClick(); }).Role = "button";
                Add(sf, 1, "Delete " + n.ToLower(), delegate { sf.resetSaveSlotButton.SimulateClick(); }).Role = "button";
                return;
            }
            Add(sf, 2, n + ", empty. Play normal", delegate { sf.buttonPlayNormal.SimulateClick(); }).Role = "button";
            if (pd.expertModeAllowed) Add(sf, 3, n + ", empty. Play expert", delegate { sf.buttonPlayExpert.SimulateClick(); }).Role = "button";
        }

        static string StarName(StageStarType t)
        {
            return t == StageStarType.FinishStage ? "Finish star" : t == StageStarType.TimeLimit ? "Time star" : t == StageStarType.Challenge ? "Challenge star" : "Crystal star";
        }
        static string StageText(DefStage d)
        {
            DataStage s = d.stageData; List<string> p = new List<string>();
            p.Add(Txt.Clean(d.stageName) + (d.stageType == StageType.BOSS ? ", boss" : d.stageType == StageType.MINIBOSS ? ", miniboss" : ""));
            if (s.starsEarned == 0) p.Add("no stars yet");
            else
            {
                if (s.starFinishedStageEarned) p.Add("finish star"); if (s.starTimeLimitEarned) p.Add("time star");
                if (s.starChallengeEarned) p.Add("challenge star"); if (s.starPlatinumEarned) p.Add("crystal star");
            }
            return Txt.Join(", ", p);
        }
        static string Timeline(DefStage d)
        {
            List<string> p = new List<string>(); string last = null; int n = 0;
            for (int i = 0; i <= d.timelineData.numEntries; i++)
            {
                string cur = null;
                if (i < d.timelineData.numEntries) switch (d.timelineData.GetEntryAt(i).obstacleType)
                {
                    case ObstacleType.TREASURE_CHEST: cur = "treasure chest"; break; case ObstacleType.MERCHANT: cur = "merchant"; break;
                    case ObstacleType.GEM_SACK: cur = "gem sack"; break; case ObstacleType.BOSS: cur = "boss"; break; case ObstacleType.MINIBOSS: cur = "miniboss"; break;
                    default: cur = "enemy"; break;
                }
                if (cur == last) { n++; continue; }
                if (last != null) p.Add(n == 1 ? last : n + " " + (last == "enemy" ? "enemies" : last == "miniboss" ? "minibosses" : last == "boss" ? "bosses" : last + "s"));
                last = cur; n = 1;
            }
            return Txt.Join(", ", p);
        }
        string StageDetailText(CmpStageDetails det)
        {
            List<string> p = new List<string>(); DefStage d = F.Get<DefStage>(det, "mStageDef"); if (d == null) return "";
            StageStarType t = (StageStarType)det.stageDetailsTabContainer.selectedTab;
            p.Add(Txt.Clean(d.stageName) + ", " + StarName(t) + (d.stageData.StarEarned(t) ? ", earned" : ", not earned"));
            p.Add(Txt.Clean(d.GetStarDetails(t)));
            int gems = d.GetGemsRewarded(t); if (gems > 0) p.Add("Reward " + gems * (Singleton<PlayerDataManager>.Instance.gemDoublerActive ? 2 : 1) + " gems");
            if (Shown(det.starLockedLabel)) p.Add(Txt.Clean(det.starLockedLabel.text));
            p.Add("On the way: " + Timeline(d));
            return Txt.Join(". ", p);
        }
        void AfterStage()
        {
            Rebuild(); MarkKnown();
            CmpStageDetails det = F.Get<CmpStageDetails>(ctxKey, "mStageDetails");
            Speech.Queue(StageDetailText(det));
            for (int i = 0; i < elems.Count; i++) if (elems[i].Key == det.playButton) { FocusOn(i, false); return; }
        }
        void MarkKnownSoon() { wantDefault = true; }

        void AfterItem()
        {
            Rebuild(); MarkKnown();
            tk2dUIItem buy = null, equip = null;
            ShopBase shop = ActiveShop(); MerchantStore ms = ctxKey as MerchantStore;
            if (ms != null) buy = ms.buyButtonUiItem;
            else if (shop != null) { buy = shop.buyButtonUiItem; equip = F.Get<tk2dUIItem>(shop, "equipButtonUiItem"); Speech.Queue(Txt.Clean(L(shop.detailsNameLabel) + ". " + L(shop.detailsDescLabel) + ". " + L(shop.detailsSoldOutLabel) + ". " + L(F.Get<tk2dTextMesh>(shop, "unlockLabel"))).Replace(". . ", ". ")); }
            foreach (tk2dUIItem want in new[] { buy, equip })
                for (int i = 0; want != null && i < elems.Count; i++) if (elems[i].Key == want && elems[i].Actionable) { FocusOn(i, false); return; }
            Speech.Queue("Nothing to buy here right now.");
        }

        static string ShopItemText(ShopItemBase it)
        {
            
            List<string> p = new List<string>(); p.Add(Txt.Clean(it.itemName));
            if (it.isNew) p.Add("new"); if (it.isLocked) { p.Add("locked"); p.Add(Txt.Clean(it.itemDesc)); return Txt.Join(". ", p); }
            if (Shown(F.Get<tk2dSprite>(it, "equippedIcon"))) p.Add("equipped");
            if (it.isSoldOut) p.Add(L(it.soldOutLabel)); else p.Add(it.cost + " gems" + (it.canAfford ? "" : ", cannot afford"));
            string bar = Bar(F.Get<ProgressBarHorizontal>(it, "progressBar"));
            if (bar.Length > 0 && !(it is ShopItemBook && it.isSoldOut)) p.Add((it is ShopItemBook ? "experience " : "level ") + bar);
            p.Add(Txt.Clean(it.itemDesc));
            return Txt.Join(". ", p);
        }

        static string HelpName(HelpButton h)
        {
            HelpCategory c = F.Get<HelpCategory>(h, "mHelpCategory"); int id = F.Int(h, "mHelpId"); DefDataManager d = Singleton<DefDataManager>.Instance;
            if (id >= 0)
                switch (c)
                {
                    case HelpCategory.POTIONS: return d.GetConsumableDef(id).name;
                    case HelpCategory.STATUS_EFFECTS: return d.GetStatusEffectDef(id).name;
                    case HelpCategory.TILE_CRYSTAL: return d.GetCrystalTypeDef(id).name;
                    case HelpCategory.TILE_SPECIAL_TYPE: return Txt.Loc("SpecialTileTypeName_" + id) + " tile";
                }
            string s = c.ToString(); if (s.StartsWith("HUD_")) s = s.Substring(4); if (s.StartsWith("OBSTACLE_")) s = s.Substring(9);
            return Txt.Pretty(s);
        }
    }

    static class Comics
    {
        public static int Id(PopupComic p) { PopupDataComic d = p.popupData as PopupDataComic; return d == null ? 0 : d.comicId; }
        public static string Text(PopupComic p)
        {
            int id = Id(p); if (id == 7 && Singleton<PlayerDataManager>.Instance.expertMode) id = 8;
            return id >= 1 && id <= 8 ? T[id - 1] : "A picture with no description.";
        }
        static readonly string[] T =
        {
            "Three panels. Grimm, a small cartoon reaper in a hooded blue robe, holds up his phone with his stomach growling, and asks it for the nearest pizza place. The phone answers with directions to King Coney's Lab, by way of the Graveyard, the Forbidden Forest and the Crystal Caves. Grimm clutches his head in alarm.",
            "Night over the graveyard. In a corner panel, a battered white rabbit monster with a black eye phones its boss to admit it could not stop Grimm. Below, Grimm runs past the tombstones with his scythe on his shoulder, following a drifting smell and thinking only of pizza, his stomach still growling.",
            "Grimm has left the graveyard behind on its hill and stands on a path at the edge of a dark forest. He shrugs, hoping nothing ahead can be worse than a graveyard. Behind him, a big blue creature with staring eyes peeks out from the bushes.",
            "Sunset at the end of the forest. Grimm runs toward the mouth of a rocky cave where green crystals glow, still following the smell, with his stomach growling. He thinks that ordering delivery would have been a lot easier.",
            "Grimm stands outside a grey fortress with aerials, barbed wire, and a giant carrot on its roof. Doubtful, he asks his phone whether this is really the pizza place. The phone says yes. Grimm thinks it looks more like a secret laboratory.",
            "Back home at last, Grimm sits beside a tower of eleven pizza boxes with a steaming slice in his hand. He winks, sure that the whole journey was worth it.",
            "Grimm and Rose, a reaper in a red hooded robe, celebrate in their castle on a huge heap of gold stars and red crystal stars. Rose sits on top, tossing stars into the air, while Grimm leans back holding one of each.",
            "A postcard of a tropical beach at sunset. Grimm is asleep in a deck chair, and Rose sits in the next one reading, with more books beside her. The card says The End, and thanks you for playing."
        };
    }
}
