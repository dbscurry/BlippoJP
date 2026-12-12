using BepInEx;
using HarmonyLib;
using NobleRobot;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using TMPro;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

[assembly: AssemblyTitle("Blippo+ 日本語化 MOD")]
[assembly: AssemblyCompany("BlippoJP contributors")]
[assembly: AssemblyProduct("BlippoJP")]
[assembly: AssemblyDescription("Unofficial Japanese localization for the Windows Steam edition")]
[assembly: AssemblyCopyright("Copyright 2026 BlippoJP contributors")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace BlippoJP {
    [BepInPlugin(Id, "Blippo+ Japanese", "1.0.0")]
    [BepInProcess("Blippo+.exe")]
    public sealed class Mod : BaseUnityPlugin {
        const string Id = "local.blippo.japanese";
        const Language JP = Language.JAPANESE, EN = Language.AMERICAN_ENGLISH;
        static bool active, ready;
        static Language original;
        static string requestSource;
        static int menuFrame = -1, loggedFrame = -1;
        static string lastEvent;
        static readonly Dictionary<string,string> entries = new Dictionary<string,string>();
        static readonly Dictionary<string,string> subtitles = new Dictionary<string,string>();
        static readonly Dictionary<string,string> credits = new Dictionary<string,string>();
        struct LabelText {
            public string original;
            public string translated;
        }
        static readonly Dictionary<TMP_Text,LabelText> fixedLabels = new Dictionary<TMP_Text,LabelText>();
        static readonly Dictionary<string,string> labelTranslations = new Dictionary<string,string> {
            { "BAF3A377C92CDFA88B56300C1024EA9C2644EAEDB4FBBF8647A7F714077D336E", "ミネット先生と" },
            { "6362A4C05FF066B6E1BE028C352A9A07DE94CD490DD51245EB2701259B1B7A86", "21ch" }
        };
        static string directory;
        enum Typeface { Bold, Regular, Medium, Caption }
        static readonly TMP_FontAsset[] fonts = new TMP_FontAsset[4];
        static readonly bool[] unavailable = new bool[4];
        static readonly string[] filenames = {
            "MPLUS1p-Bold.ttf","MPLUS1p-Regular.ttf","MPLUS1p-Medium.ttf","JF-Dot-K12.ttf"
        };
        sealed class FontState {
            public TMP_FontAsset originalFont;
            public Material material;
            public TMP_FontAsset applied;
            public float originalSize;
            public bool caption;
        }
        static readonly Dictionary<TMP_Text,FontState> changes = new Dictionary<TMP_Text,FontState>();
        static BepInEx.Logging.ManualLogSource log;
        static TMP_FontAsset LoadFace(Typeface face) {
            int i=(int)face;
            if (unavailable[i] || fonts[i] != null) return fonts[i];
            try {
                string path=Path.Combine(directory,filenames[i]);
                if (!File.Exists(path)) throw new FileNotFoundException(path);
                bool pixel=face==Typeface.Caption;
                var src=new Font(path);
                var asset=TMP_FontAsset.CreateFontAsset(src,pixel ? 48 : 52,pixel ? 4 : 5,
                    GlyphRenderMode.SDFAA,2048,2048,AtlasPopulationMode.Dynamic,true);
                if (asset==null || asset.material==null) throw new InvalidOperationException("No TMP font or material");
                asset.name="BlippoJP "+Path.GetFileNameWithoutExtension(path);
                var metrics=asset.faceInfo;
                // Keep the same one-em box and baseline used by the Japanese type samples.
                float em=metrics.pointSize;
                metrics.ascentLine=em*0.88f;
                metrics.descentLine=-em*0.12f;
                metrics.lineHeight=em*1.05f;
                asset.faceInfo=metrics;
                fonts[i]=asset;
            } catch(Exception e) {
                unavailable[i]=true;
                log.LogWarning("Using game font instead of "+filenames[i]+": "+e.Message);
            }
            return fonts[i];
        }
        static void UseFont(TMP_Text t,Typeface face) {
            if (t==null || t.font==null) return;
            TMP_FontAsset f=LoadFace(face);
            if (f==null || t.font==f) return;
            FontState state;
            if (!changes.TryGetValue(t,out state) || t.font!=state.applied) {
                state=new FontState {originalFont=t.font,material=t.fontSharedMaterial,originalSize=t.fontSize};
                changes[t]=state;
            }
            state.applied=f;
            state.caption=face==Typeface.Caption;
            t.font=f;
        }
        static void RestoreFont(TMP_Text t,FontState state) {
            if (t==null || state.originalFont==null || t.font!=state.applied) return;
            t.font=state.originalFont;
            if (state.material!=null) t.fontSharedMaterial=state.material;
            if (state.caption) t.fontSize=state.originalSize;
        }
        static bool HasJapanese(string s) {
            if (s==null) return false;
            foreach(char c in s) {
                if ((c>='\u3000' && c<='\u30ff') || (c>='\u3400' && c<='\u9fff') ||
                    (c>='\uff01' && c<='\uffef')) return true;
            }
            return false;
        }
        static void BeforeText(TMP_Text __instance,string __0) {
            if (!active || !ready || __instance==null) return;
            FontState state;
            if (changes.TryGetValue(__instance,out state)) {
                if (state.caption) return;
                if (HasJapanese(__0) && __instance.font==state.applied) return;
                RestoreFont(__instance,state);
                changes.Remove(__instance);
            }
            if (!HasJapanese(__0) || __instance.font==null) return;
            // Map only the faces used for the guide and menus. Never replace icons or Latin-only labels.
            switch (__instance.font.name) {
                case "Blippogramma Bold":
                    UseFont(__instance,Typeface.Bold); break;
                case "Blippogramma Regular":
                    UseFont(__instance,(__instance.fontStyle & FontStyles.LowerCase)!=0 ?
                        Typeface.Bold : Typeface.Regular); break;
                case "Ark 16 Bold": case "Ark 16": case "Ark 16 Narrow": case "LoRes 12 Regular":
                    UseFont(__instance,Typeface.Medium); break;
            }
        }
        static void ForgetText(TextMeshProUGUI __instance) {
            changes.Remove(__instance);
        }
        static string Hash(byte[] bytes) {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
        }
        static bool Supported(string file, string expected) {
            return Hash(File.ReadAllBytes(Path.Combine(Paths.ManagedPath, file))) == expected;
        }
        static void Fill(LocalizedString line, Dictionary<string,string> table) {
            if (line == null || line.ContainsKey(JP)) return;
            string en, ja;
            if (!line.TryGetValue(EN, out en) || en == null) return;
            line[JP] = table.TryGetValue(Hash(Encoding.UTF8.GetBytes(en)), out ja) ? ja : en;
        }
        static void BeforeGet(LocalizedString __0) {
            Fill(__0, entries);
        }
        static void BeforeCaption(Caption __0, TMP_Text ___textField, TMP_Text ___textFieldBackground) {
            if (__0 == null || !active) return;
            Fill(__0.localizedText, subtitles);
            string ja;
            bool twoLines = __0.localizedText.TryGetValue(JP,out ja) && ja != null && ja.Contains("\n");
            // The broadcast subtitle box is 530 x 48, including the second font's descenders.
            float size = twoLines ? 22f : 24f;
            UseFont(___textField,Typeface.Caption);
            UseFont(___textFieldBackground,Typeface.Caption);
            if (___textField != null) ___textField.fontSize = size;
            if (___textFieldBackground != null) ___textFieldBackground.fontSize = size;
        }
        static void BeforeCredit(Credit __instance) {
            CreditObject obj = __instance.creditObject;
            if (obj != null) Fill(obj.title, credits);
        }
        static void LogLanguage(string source, Language from, Language requested, Language applied) {
            var gm = GameManager.instance;
            string screen = gm == null ? "startup" : GameManager.currentSystemScreen.ToString();
            string ch = gm == null || gm.currentlyTunedChannel == null
                ? "-" : gm.currentlyTunedChannel.channelNumber.ToString();
            string entry = "source=" + source + " screen=" + screen + " channel=" + ch +
                " prior=" + from + " requested=" + requested + " applied=" + applied +
                " original=" + original;
            // ControlMenu writes the same language twice in one frame.
            if (loggedFrame == Time.frameCount && entry == lastEvent) return;
            loggedFrame = Time.frameCount;
            lastEvent = entry;
            log.LogInfo("Language " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + entry);
        }
        static void ApplyLanguage(Language language, string source) {
            string prior = requestSource;
            requestSource = source;
            try { LanguageUtility.currentLanguage = language; }
            finally { requestSource = prior; }
        }
        static void BeforeLanguage(ref Language __0) {
            var from = LanguageUtility.currentLanguage;
            var requested = __0;
            bool selection = menuFrame == Time.frameCount;
            if (requestSource == null && requested != JP) original = requested;
            if (active) __0 = JP;
            LogLanguage(requestSource ?? (selection ? "settings" : "game"), from, requested, __0);
            if (!active && changes.Count>0) {
                foreach (var pair in changes) RestoreFont(pair.Key,pair.Value);
                changes.Clear();
            }
            UpdateLabels();
        }
        // Let the game save its native language. Only the hotkey can turn off Japanese.
        static void BeforeSelection() { menuFrame = Time.frameCount; }
        static void Fit(TMP_Text text,float min) {
            if (text == null) return;
            float limit = text.enableAutoSizing ? text.fontSizeMax : text.fontSize;
            text.fontSizeMin = Math.Min(limit,min);
            text.fontSizeMax = limit;
            text.enableAutoSizing = true;
        }
        static void Guide(TextMeshProUGUI ___infoDetails,TextMeshProUGUI ___infoTitle,TextMeshProUGUI ___infoSubtitle) {
            Fit(___infoDetails,10);
            Fit(___infoTitle,12);
            Fit(___infoSubtitle,11);
        }
        static void Fax(LocalizedText ___messageText) {
            if (___messageText != null) Fit(___messageText.textField,16);
        }
        static void Message(MenuNote ___bodyNote) {
            if (___bodyNote!=null && ___bodyNote.localizedText!=null) Fit(___bodyNote.localizedText.textField,14);
        }
        static void UpdateLabels() {
            foreach (var pair in fixedLabels) {
                if (pair.Key == null) continue;
                pair.Key.text = active ? pair.Value.translated : pair.Value.original;
            }
        }
        static void BindLabels() {
            fixedLabels.Clear();
            foreach (var label in Resources.FindObjectsOfTypeAll<TextMeshProUGUI>()) {
                if (!label.gameObject.scene.IsValid()) continue;
                BeforeText(label,label.text);
                string source=label.text, translated;
                if (!String.IsNullOrEmpty(source) &&
                    labelTranslations.TryGetValue(Hash(Encoding.UTF8.GetBytes(source)),out translated))
                    fixedLabels[label]=new LabelText { original=source, translated=translated };
            }
            UpdateLabels();
        }
        static void Prefix(Harmony h, Type type, string method, string callback) {
            h.Patch(AccessTools.Method(type,method),prefix:new HarmonyMethod(typeof(Mod),callback));
        }
        void Awake() {
            if (!Supported("Assembly-CSharp.dll","7E909A76FDA384CADB9023BCEB9D1E384B12D55B5E940C98E42DF63EC91BE897") ||
                !Supported("NobleRobot.Local.dll","A4585ADF24B56D7C8986ABFB22111799DE86577A900D0A004ABF790A603F5E67")) {
                Logger.LogWarning("Unsupported Blippo+ build. Japanese inactive."); return;
            }
            string dir = Path.GetDirectoryName(Info.Location);
            directory=dir;
            log=Logger;
            var h = new Harmony(Id);
            try {
                foreach (string s in File.ReadAllLines(Path.Combine(dir,"ja.tsv"), Encoding.UTF8)) {
                    if (s.Length == 0 || s[0] == '#') continue;
                    string[] a = s.Split('\t');
                    if (a.Length != 3 || a[1].Length != 64) throw new FormatException("Invalid ja.tsv row");
                    var table = a[0].StartsWith("captions") ? subtitles : a[0].StartsWith("credit") ? credits : entries;
                    // Edited dictionaries from 1.0/1.1 keep their custom translations.
                    if (a[0] == "string71" && a[2] == "元の言語（F8で切替）")
                        a[2] = "元の言語（Ctrl＋F8で切替）";
                    table.Add(a[1],a[2].Replace("\\n","\n"));
                }
                Prefix(h, typeof(LanguageExtensionMethods), "Get","BeforeGet");
                Prefix(h, typeof(VideoCaptions), "TypeNewCaption","BeforeCaption");
                Prefix(h, typeof(Credit), "SetText","BeforeCredit");
                Prefix(h, typeof(ChannelGuideInfoBlock), "OnEnable","Guide");
                Prefix(h, typeof(FemtofaxProgramFrame), "Awake","Fax");
                Prefix(h, typeof(MessageDisplay), "OnEnable","Message");
                Prefix(h, typeof(GameManager), "Start","BindLabels");
                Prefix(h, typeof(ControlMenu), "SetLanguage","BeforeSelection");
                Prefix(h, typeof(LanguageUtility), "set_currentLanguage","BeforeLanguage");
                Prefix(h, typeof(TMP_Text), "set_text","BeforeText");
                Prefix(h, typeof(TextMeshProUGUI), "OnDestroy","ForgetText");
                original = LanguageUtility.currentLanguage;
                active = true;
                ApplyLanguage(JP,"startup");
                ready = true;
                Logger.LogInfo("Japanese active: " + entries.Count + " text, " + subtitles.Count + " captions, " + credits.Count + " credits.");
            } catch (Exception e) {
                active = false;
                h.UnpatchSelf();
                Logger.LogError(e);
            }
        }
        static void Toggle() {
            active = !active;
            if (!active && ViewerData_v1.current != null && ViewerData_v1.current.language != JP)
                original = ViewerData_v1.current.language;
            ApplyLanguage(active ? JP : original,"Ctrl+F8");
        }
        static void OnF8(bool leftCtrl, bool rightCtrl) {
            if (leftCtrl || rightCtrl) Toggle();
        }
        static void EnsureJapanese() {
            if (active && LanguageUtility.currentLanguage != JP)
                ApplyLanguage(JP,"restore");
        }
        void Update() {
            if (!ready) return;
            if (Application.isFocused && Input.GetKeyDown(KeyCode.F8))
                OnF8(Input.GetKey(KeyCode.LeftControl), Input.GetKey(KeyCode.RightControl));
            EnsureJapanese();
        }
    }
}
