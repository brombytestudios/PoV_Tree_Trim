// PoV Tree Trim: nimmt dem Baum-Fenster von Path of Valheiman die Haenger beim Bewegen der Maus.
//
// Ursache (IL von PoV 7.2.1 und Log des Nutzers; Docs\Baum-Fenster-Lag.md): NodeView.OnPointerEnter ruft sofort
// TreeWindow.ShowTooltip. Der Tooltip rechnet 1 volle Werte-Rechnung (TreeWindow.StatsShown -> Progress.FinishStats) fuer
// den Text und, mit "Damage panel by the tooltip", in FillDmgPanel 2 weitere plus 2 je Waffe in der Schnellleiste, alles
// in einem Bild, fuer jeden ueberfahrenen Knoten.
//
// Diese Datei ist nur die Bindung an PoV (Reflection, Harmony). Die Logik steht in TrimCore.cs und ist offline geprueft.
// Stufen:
//   A (haengt nur an Signaturen): Tooltip erst nach einer Ruhezeit, Schadensvorschau verzoegert, Stoppuhr.
//   B (nur, wenn PoVs Ablauf der geprueften Fassung entspricht): Vorschau ueber mehrere Bilder verteilt, Speicher fuer
//     gleiche Werte-Rechnungen. Weicht ein Fingerabdruck ab, bleibt Stufe B aus und Stufe A an.
// Fehlt eine Stelle von Stufe A, bleibt das Plugin ganz aus. PoV wird nicht veraendert und nur per Reflection angesprochen.
//
// 1.0.2: dieselbe DLL fuer PoV 7.2.1 und 7.3.0. Der Fingerabdruck zaehlt die laufenden Nummern des Compilers nicht mehr
// (unter 7.3.0 wich nur "DisplayClass783" -> "785" ab) und dafuer die Ruempfe der Lambdas und Iteratoren mit; die
// Klassenwerte binden auch an ClassTrees.AddStats(StatSet, Player, Progress); der Zustandsstempel liest zusaetzlich das
// Rabennest, den Weg der Raben und die Flaechen der Schluesselknoten (alles nur 7.3.0).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace Senfdeckel.PoVTreeTrim
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency(PovGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public class PoVTreeTrimPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "senfdeckel.povtreetrim";
        public const string PluginName = "PoV Tree Trim";
        public const string PluginVersion = "1.0.2";
        public const string PovGuid = "treextr.pathofvalheiman";
        public const string TestedPov = "7.2.1 und 7.3.0";

        public static ConfigEntry<bool> Enabled, PanelSlicing, BaselineCache, Diagnostics, DeepTiming, ClassMemo;
        public static ConfigEntry<float> HoverDelay, PanelDelay, SliceBudgetMs, SlowLogMs, SpreadLimitMs;

        static ManualLogSource log;
        Harmony harmony, deepHarmony;
        Refs refs;
        bool active;

        void Awake()
        {
            log = Logger;
            Enabled = Config.Bind("General", "Enabled", true,
                "Master switch. Off gives Path of Valheiman's unchanged tree window back (takes effect at once).");
            HoverDelay = Config.Bind("Tooltip", "Hover delay", 0.12f, new ConfigDescription(
                "Seconds the mouse has to rest on a tree node before its tooltip opens. While you only move across nodes (also while " +
                "dragging or zooming the tree) no tooltip is built at all. 0 opens tooltips at once like Path of Valheiman does.",
                new AcceptableValueRange<float>(0f, 1f)));
            PanelDelay = Config.Bind("Damage preview", "Preview delay", 0.25f, new ConfigDescription(
                "Seconds after the tooltip before the weapon damage preview beside it (\"Node effects on weapons\") starts to compute. " +
                "0 starts on the next frame.", new AcceptableValueRange<float>(0f, 2f)));
            PanelSlicing = Config.Bind("Damage preview", "Spread over frames", true,
                "Compute the damage preview over several frames instead of in one long frame. The preview appears when every number is ready.");
            SliceBudgetMs = Config.Bind("Damage preview", "Frame budget ms", 6f, new ConfigDescription(
                "Milliseconds per frame the spread preview may use. At least one stat computation runs per frame, even when it alone takes longer.",
                new AcceptableValueRange<float>(1f, 50f)));
            BaselineCache = Config.Bind("Damage preview", "Reuse current values", true,
                "Keep the \"before\" half of the preview (your current values, per weapon) while you look at several nodes, until the tree, " +
                "jewels or equipment change. Halves the work per node.");
            SpreadLimitMs = Config.Bind("Damage preview", "Spread limit ms", 100f, new ConfigDescription(
                "Path of Valheiman keeps part of a stat computation for one frame only. If a spread stat computation takes longer than " +
                "this, the preview finishes within the same frame instead; after three such previews in a row spreading stays off for " +
                "the session. 0 never falls back.", new AcceptableValueRange<float>(0f, 1000f)));
            ClassMemo = Config.Bind("Stat computation", "Reuse class values", true,
                "Path of Valheiman recomputes three values of your class tree for every allocated node of every stat computation. " +
                "With this on they are computed once per stat computation; nothing is kept beyond it. This is the main cost of the " +
                "tree tooltips for characters with a class. Takes effect at once.");
            Diagnostics = Config.Bind("Diagnostics", "Stopwatch", true,
                "Write one log line every 30 seconds of tree use: tooltips, stat computations, their times, and what was saved.");
            SlowLogMs = Config.Bind("Diagnostics", "Slow tooltip ms", 150f, new ConfigDescription(
                "A single tooltip that takes at least this long gets its own log line (at most one every 10 seconds).",
                new AcceptableValueRange<float>(20f, 5000f)));
            DeepTiming = Config.Bind("Diagnostics", "Deep timing", false,
                "Also time every step of Path of Valheiman's stat computation and add the shares to the stopwatch line. For finding out " +
                "which step is slow; costs a little time itself. Takes effect at once.");

            if (Application.isBatchMode)
            {
                log.LogInfo("Server ohne Bild: " + PluginName + " bleibt aus (das Plugin gehoert nur zu den Spielern).");
                return;
            }
            PluginInfo pov;
            if (!Chainloader.PluginInfos.TryGetValue(PovGuid, out pov) || pov == null || pov.Instance == null)
            {
                log.LogInfo("Path of Valheiman ist nicht geladen: " + PluginName + " bleibt aus.");
                return;
            }
            string povVersion = pov.Metadata.Version.ToString();

            List<string> missing = new List<string>();
            List<string> notes = new List<string>();
            try { refs = Refs.Resolve(pov.Instance.GetType().Assembly, missing, notes); }
            catch (Exception e) { refs = null; missing.Add("Ausnahme: " + e.GetType().Name + ": " + e.Message); }
            if (refs == null)
            {
                log.LogWarning("Path of Valheiman " + povVersion + ": erwartete Stellen fehlen oder sind anders, " + PluginName +
                               " bleibt aus: " + string.Join("; ", missing.ToArray()));
                return;
            }

            TrimCore core = new TrimCore();
            core.Enabled = delegate { return Enabled.Value; };
            core.HoverDelay = delegate { return HoverDelay.Value; };
            core.PanelDelay = delegate { return PanelDelay.Value; };
            core.Slicing = delegate { return PanelSlicing.Value; };
            core.SliceBudgetMs = delegate { return SliceBudgetMs.Value; };
            core.BaselineCache = delegate { return BaselineCache.Value; };
            core.Diagnostics = delegate { return Diagnostics.Value; };
            core.SlowLogMs = delegate { return SlowLogMs.Value; };
            core.ClassMemo = delegate { return ClassMemo.Value; };
            core.SpreadLimitMs = delegate { return SpreadLimitMs.Value; };
            core.Info = delegate(string s) { log.LogInfo(s); };
            core.Warn = delegate(string s) { log.LogWarning(s); };
            core.MemoAllowed = refs.MemoOk;
            core.Extra = Deep.Report;

            harmony = new Harmony(PluginGuid);
            try
            {
                Glue.Bind(core, refs);
                Glue.Install(harmony, refs);
            }
            catch (Exception e)
            {
                try { harmony.UnpatchSelf(); } catch (Exception) { }
                harmony = null;
                log.LogWarning("Die Patches liessen sich nicht einhaengen, " + PluginName + " bleibt aus: " + e.GetType().Name + ": " + e.Message);
                return;
            }
            active = true;

            DeepTiming.SettingChanged += delegate { SetDeep(DeepTiming.Value); };
            if (DeepTiming.Value) SetDeep(true);

            log.LogInfo(PluginName + " " + PluginVersion + " aktiv (Path of Valheiman " + povVersion + ", geprueft mit " + TestedPov + "): Tooltip nach " +
                        HoverDelay.Value.ToString("0.##", CultureInfo.InvariantCulture) + " s Ruhe, Schadensvorschau " +
                        PanelDelay.Value.ToString("0.##", CultureInfo.InvariantCulture) + " s danach" +
                        (refs.MemoOk ? ", ueber mehrere Bilder verteilt und mit Speicher."
                                     : ". Verteilung und Speicher bleiben aus: " + string.Join("; ", notes.ToArray())) +
                        " Klassenwerte je Werte-Rechnung einmal: " + refs.ClassCount + " von " + Refs.ClassTargets.Length + " Stellen" +
                        (refs.ClassNotes.Count > 0 ? " (" + string.Join("; ", refs.ClassNotes.ToArray()) + ")." : "."));
        }

        void SetDeep(bool on)
        {
            if (!active) return;
            try
            {
                if (on && deepHarmony == null)
                {
                    deepHarmony = new Harmony(PluginGuid + ".deep");
                    int n = Deep.Install(deepHarmony, refs);
                    log.LogInfo("Tiefen-Stoppuhr an: " + n + " Schritte von PoVs Werte-Rechnung werden gemessen.");
                }
                else if (!on && deepHarmony != null)
                {
                    deepHarmony.UnpatchSelf();
                    deepHarmony = null;
                    Deep.Clear();
                    log.LogInfo("Tiefen-Stoppuhr aus.");
                }
            }
            catch (Exception e)
            {
                log.LogWarning("Tiefen-Stoppuhr liess sich nicht umschalten: " + e.GetType().Name + ": " + e.Message);
            }
        }

        void Update()
        {
            if (active) Glue.Core.Tick();
        }

        void OnDestroy()
        {
            active = false;
            try { if (deepHarmony != null) deepHarmony.UnpatchSelf(); } catch (Exception) { }
            try { if (harmony != null) harmony.UnpatchSelf(); } catch (Exception) { }
            deepHarmony = null; harmony = null;
        }
    }

    // Alle Stellen in Path of Valheiman, an denen das Plugin haengt. Resolve liefert null, wenn eine Stelle der Stufe A fehlt.
    public sealed class Refs
    {
        // Stufe A
        public Type Window, View, Node;
        public MethodInfo ShowTooltip;      // public void TreeWindow.ShowTooltip(Node)
        public MethodInfo FillDmgPanel;     // void TreeWindow.FillDmgPanel(Node)
        public MethodInfo PlaceDmgPanel;    // void TreeWindow.PlaceDmgPanel()
        public MethodInfo IsOpen;           // static bool TreeWindow.get_IsOpen()
        public MethodInfo OnPointerEnter;   // void NodeView.OnPointerEnter(PointerEventData)
        public FieldInfo TipNode;           // Node TreeWindow.tipNode
        public FieldInfo HoveredOption;     // int TreeWindow.hoveredOption
        public FieldInfo DmgPanel;          // RectTransform TreeWindow.dmgPanel
        public FieldInfo ViewHover;         // bool NodeView.hover
        public FieldInfo ShowDamagePanel;   // static ConfigEntry<bool> PassiveTree.Plugin.ShowDamagePanel (darf fehlen)
        // Stufe B
        public bool MemoOk;
        public Type StatSet, Progress, Preview;
        public MethodInfo StatsShown;       // StatSet TreeWindow.StatsShown(Node, int, Node, ItemDrop.ItemData)
        public MethodInfo AsIfWorn;         // StatSet TreeWindow.AsIfWorn(ItemDrop.ItemData, Node, int, Node)
        public MethodInfo PreviewBuild;     // static void Preview.Build(StatSet, StatSet, Func<ItemData, bool, StatSet>)
        public MethodInfo AfterChange;      // void Progress.AfterChange()
        public MethodInfo FinishStats;      // Progress.FinishStats(...) (nur fuer die Tiefen-Stoppuhr, darf fehlen)
        public MethodInfo PendingCount;     // int OrderedNodeSelection.get_Count()
        public FieldInfo Bound, PendingAdd, RefundSel, Allocated;
        public Func<int> KeystoneHash;      // static int KeystoneAreas.Hash (ab PoV 7.3.0, darf fehlen): geht in den Zustandsstempel
        public string FillMark, StatsMark, WornMark, BuildMark;
        // Klassenwerte (duerfen fehlen): statische float-Funktionen des Spielers, die PoV in einer Werte-Rechnung je
        // vergebenem Knoten neu rechnet. Platz i gehoert zu ClassTargets[i]; null: bleibt, wie PoV es rechnet.
        public MethodInfo[] ClassFns = new MethodInfo[ClassTargets.Length];
        public string[] ClassMarks = new string[ClassTargets.Length];
        public string ClassAddMark, ClassRowsMark;
        public readonly List<string> ClassNotes = new List<string>();
        public int ClassCount { get { int n = 0; foreach (MethodInfo m in ClassFns) if (m != null) n++; return n; } }

        // Typ, Methode, und ob sie ueber NornOracle.Rows rechnet.
        public static readonly string[][] ClassTargets = new string[][]
        {
            new string[] { "PassiveTree.JotunHeir", "SmallNodeBoost", "" },
            new string[] { "PassiveTree.NornOracle", "SaturationShare", "Rows" },
            new string[] { "PassiveTree.NornOracle", "SaturationRadius", "Rows" }
        };
        // Geprueft (IL von PoV 7.2.1): Alle drei bauen einen neuen Werte-Satz, fuellen ihn mit ClassTrees.AddStats(satz,
        // spieler) und lesen eine Zahl daraus. ClassTrees.AddStats liest nur die aktive Klasse und ihre gewaehlten Knoten
        // aus den Daten des Spielers. Ein anderer Rumpf heisst: neu pruefen, bis dahin bleibt der Merker fuer die Stelle aus.
        // Unter 7.3.0 hat ClassTrees.AddStats einen dritten Parameter (Progress), den alle drei Stellen mit null fuellen;
        // die Auswahl der Knoten steht dort im Iterator ClassTrees.CountedNodes (zaehlt im Fingerabdruck mit) und liest
        // zusaetzlich einen gespiegelten Klassenknoten aus dem Fortschritt des Spielers (Progress.Peek). Auch daran aendert
        // eine Werte-Rechnung nichts. Je Stelle: Fingerabdruck unter 7.2.1, unter 7.3.0.
        public static readonly string[][] KnownClass = new string[][]
        {
            new string[] { "9eabfe4fb3af93b8", "e64ab4a88d99452d" },
            new string[] { "424844cc34ec225b" },
            new string[] { "cc534f0130ca6222" }
        };
        public static readonly string[] KnownClassAdd = new string[] { "51b90a96beaeb718", "d64315d4d3feebe5+0d668218b9589d55" };
        public static readonly string[] KnownClassRows = new string[] { "0a0b1acb410cbc51", "30a5325363fdce5e" };

        // Fingerabdruecke, mit denen Stufe B geprueft ist (PoV 7.2.1 und 7.3.0: alle vier Ruempfe sind dort gleich). Ein
        // anderer Rumpf heisst: PoV hat den Ablauf geaendert; Verteilung und Speicher bleiben aus, bis sie neu geprueft sind.
        public static readonly string[] KnownFill = new string[] { "413d098f882d246f" };
        public static readonly string[] KnownStats = new string[] { "64946c5fc7fbd230" };
        public static readonly string[] KnownWorn = new string[] { "27168278d317db76" };
        public static readonly string[] KnownBuild = new string[] { "87e220d472aa5749" };
        // Was Preview.* an einem Werte-Satz aufrufen darf, damit derselbe Satz mehrfach gereicht werden kann (nur lesen).
        public static readonly string[] ReadOnlyCalls = new string[] { "Get", "Has", "Flat", "MulOf", "Total" };

        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        public static Refs Resolve(Assembly pov, List<string> missing, List<string> notes)
        {
            Refs r = new Refs();
            if (pov == null) { missing.Add("PoV-Assembly"); return null; }
            r.Window = pov.GetType("PassiveTree.UI.TreeWindow", false);
            r.View = pov.GetType("PassiveTree.UI.NodeView", false);
            r.Node = pov.GetType("PassiveTree.Node", false);
            if (r.Window == null) missing.Add("Typ PassiveTree.UI.TreeWindow");
            if (r.View == null) missing.Add("Typ PassiveTree.UI.NodeView");
            if (r.Node == null) missing.Add("Typ PassiveTree.Node");
            if (missing.Count > 0) return null;

            r.ShowTooltip = r.Window.GetMethod("ShowTooltip", Any, null, new Type[] { r.Node }, null);
            if (r.ShowTooltip == null || r.ShowTooltip.IsStatic || r.ShowTooltip.ReturnType != typeof(void)) missing.Add("void TreeWindow.ShowTooltip(Node)");
            r.FillDmgPanel = r.Window.GetMethod("FillDmgPanel", Any, null, new Type[] { r.Node }, null);
            if (r.FillDmgPanel == null || r.FillDmgPanel.IsStatic || r.FillDmgPanel.ReturnType != typeof(void)) missing.Add("void TreeWindow.FillDmgPanel(Node)");
            r.PlaceDmgPanel = r.Window.GetMethod("PlaceDmgPanel", Any, null, Type.EmptyTypes, null);
            if (r.PlaceDmgPanel == null || r.PlaceDmgPanel.IsStatic) missing.Add("void TreeWindow.PlaceDmgPanel()");
            r.IsOpen = r.Window.GetMethod("get_IsOpen", Any, null, Type.EmptyTypes, null);
            if (r.IsOpen == null || !r.IsOpen.IsStatic || r.IsOpen.ReturnType != typeof(bool)) missing.Add("static bool TreeWindow.IsOpen");
            foreach (MethodInfo m in r.View.GetMethods(Any))
                if (m.Name == "OnPointerEnter" && !m.IsStatic && m.GetParameters().Length == 1 && m.ReturnType == typeof(void)) r.OnPointerEnter = m;
            if (r.OnPointerEnter == null) missing.Add("void NodeView.OnPointerEnter(PointerEventData)");
            r.TipNode = r.Window.GetField("tipNode", Any);
            if (r.TipNode == null || r.TipNode.IsStatic || r.TipNode.FieldType != r.Node) missing.Add("Feld TreeWindow.tipNode");
            r.HoveredOption = r.Window.GetField("hoveredOption", Any);
            if (r.HoveredOption == null || r.HoveredOption.IsStatic || r.HoveredOption.FieldType != typeof(int)) missing.Add("Feld TreeWindow.hoveredOption");
            r.DmgPanel = r.Window.GetField("dmgPanel", Any);
            if (r.DmgPanel == null || r.DmgPanel.IsStatic || !typeof(Component).IsAssignableFrom(r.DmgPanel.FieldType)) missing.Add("Feld TreeWindow.dmgPanel");
            r.ViewHover = r.View.GetField("hover", Any);
            if (r.ViewHover == null || r.ViewHover.IsStatic || r.ViewHover.FieldType != typeof(bool)) missing.Add("Feld NodeView.hover");
            if (missing.Count > 0) return null;

            // Aufbau: Das Ueberfahren ruft ShowTooltip, ShowTooltip ruft FillDmgPanel. Nur dann greifen Ruhezeit und Verzoegerung.
            if (!Calls(r.OnPointerEnter, r.ShowTooltip)) missing.Add("NodeView.OnPointerEnter ruft TreeWindow.ShowTooltip nicht mehr auf");
            if (!Calls(r.ShowTooltip, r.FillDmgPanel)) missing.Add("TreeWindow.ShowTooltip ruft FillDmgPanel nicht mehr auf");
            if (missing.Count > 0) return null;

            Type plugin = pov.GetType("PassiveTree.Plugin", false);
            FieldInfo sw = plugin != null ? plugin.GetField("ShowDamagePanel", Any) : null;
            if (sw != null && sw.IsStatic && sw.FieldType == typeof(ConfigEntry<bool>)) r.ShowDamagePanel = sw;

            r.MemoOk = ResolveMemo(pov, r, notes);
            ResolveClass(pov, r);
            return r;
        }

        // Klassenwerte: nur, wenn die Werte-Rechnung (StatsShown) wie geprueft ist und jede Stelle den geprueften Rumpf hat.
        static void ResolveClass(Assembly pov, Refs r)
        {
            try
            {
                if (r.StatsShown == null) { r.ClassNotes.Add("ohne TreeWindow.StatsShown"); return; }
                if (Array.IndexOf(KnownStats, Mark(r.StatsShown)) < 0) { r.ClassNotes.Add("StatsShown hat einen anderen Rumpf als geprueft"); return; }
                Type trees = pov.GetType("PassiveTree.ClassTrees", false);
                MethodInfo add = null;
                if (trees != null)
                    foreach (MethodInfo m in trees.GetMethods(Any))
                    {
                        // 7.2.1: AddStats(StatSet, Player); 7.3.0: AddStats(StatSet, Player, Progress)
                        ParameterInfo[] ps = m.GetParameters();
                        if (m.Name == "AddStats" && m.IsStatic && (ps.Length == 2 || ps.Length == 3) && ps[1].ParameterType == typeof(Player)) add = m;
                    }
                // 7.3.0: Welche Knoten zaehlen, steht im Iterator ClassTrees.CountedNodes(Player, Progress); er gehoert zum
                // Fingerabdruck. 7.2.1 hat ihn nicht (AddStats waehlt dort selbst aus).
                MethodInfo counted = null;
                if (add != null && add.GetParameters().Length == 3)
                {
                    foreach (MethodInfo m in trees.GetMethods(Any))
                        if (m.Name == "CountedNodes" && m.IsStatic && m.GetParameters().Length == 2) counted = m;
                    if (counted == null) add = null;
                }
                r.ClassAddMark = add != null ? Mark(add, counted) : null;
                if (add == null || Array.IndexOf(KnownClassAdd, r.ClassAddMark) < 0)
                {
                    r.ClassNotes.Add("ClassTrees.AddStats fehlt oder hat einen anderen Rumpf als geprueft (" + r.ClassAddMark + ")");
                    return;
                }
                Type norn = pov.GetType("PassiveTree.NornOracle", false);
                MethodInfo rows = norn != null ? norn.GetMethod("Rows", Any, null, new Type[] { typeof(Player) }, null) : null;
                r.ClassRowsMark = rows != null ? Mark(rows) : null;
                bool rowsOk = rows != null && Array.IndexOf(KnownClassRows, r.ClassRowsMark) >= 0;
                for (int i = 0; i < ClassTargets.Length; i++)
                {
                    string name = ClassTargets[i][0].Substring(ClassTargets[i][0].LastIndexOf('.') + 1) + "." + ClassTargets[i][1];
                    Type t = pov.GetType(ClassTargets[i][0], false);
                    MethodInfo m = t != null ? t.GetMethod(ClassTargets[i][1], Any, null, new Type[] { typeof(Player) }, null) : null;
                    if (m == null || !m.IsStatic || m.ReturnType != typeof(float)) { r.ClassNotes.Add("static float " + name + "(Player) fehlt"); continue; }
                    r.ClassMarks[i] = Mark(m);
                    if (Array.IndexOf(KnownClass[i], r.ClassMarks[i]) < 0)
                    {
                        r.ClassNotes.Add(name + " hat einen anderen Rumpf als geprueft (" + r.ClassMarks[i] + ")");
                        continue;
                    }
                    if (ClassTargets[i][2] == "Rows" && !rowsOk)
                    {
                        r.ClassNotes.Add(name + ": NornOracle.Rows fehlt oder hat einen anderen Rumpf als geprueft (" + r.ClassRowsMark + ")");
                        continue;
                    }
                    r.ClassFns[i] = m;
                }
            }
            catch (Exception e)
            {
                for (int i = 0; i < r.ClassFns.Length; i++) r.ClassFns[i] = null;
                r.ClassNotes.Add("Ausnahme bei der Pruefung: " + e.GetType().Name + ": " + e.Message);
            }
        }

        static bool ResolveMemo(Assembly pov, Refs r, List<string> notes)
        {
            try
            {
                r.StatSet = pov.GetType("PassiveTree.StatSet", false);
                r.Progress = pov.GetType("PassiveTree.Progress", false);
                r.Preview = pov.GetType("PassiveTree.Preview", false);
                if (r.StatSet == null || r.Progress == null || r.Preview == null) { notes.Add("Typ StatSet, Progress oder Preview fehlt"); return false; }

                r.StatsShown = r.Window.GetMethod("StatsShown", Any, null, new Type[] { r.Node, typeof(int), r.Node, typeof(ItemDrop.ItemData) }, null);
                if (r.StatsShown == null || r.StatsShown.IsStatic || r.StatsShown.ReturnType != r.StatSet)
                {
                    r.StatsShown = null;
                    notes.Add("StatSet TreeWindow.StatsShown(Node, int, Node, ItemData) fehlt");
                    return false;
                }
                foreach (MethodInfo m in r.Progress.GetMethods(Any)) if (m.Name == "FinishStats") r.FinishStats = m;

                r.AsIfWorn = r.Window.GetMethod("AsIfWorn", Any, null, new Type[] { typeof(ItemDrop.ItemData), r.Node, typeof(int), r.Node }, null);
                if (r.AsIfWorn == null || r.AsIfWorn.ReturnType != r.StatSet) notes.Add("StatSet TreeWindow.AsIfWorn(ItemData, Node, int, Node) fehlt");
                foreach (MethodInfo m in r.Preview.GetMethods(Any))
                    if (m.Name == "Build" && m.IsStatic && m.GetParameters().Length == 3) r.PreviewBuild = m;
                if (r.PreviewBuild == null) notes.Add("static Preview.Build(StatSet, StatSet, Func) fehlt");
                r.AfterChange = r.Progress.GetMethod("AfterChange", Any, null, Type.EmptyTypes, null);
                if (r.AfterChange == null || r.AfterChange.IsStatic) notes.Add("void Progress.AfterChange() fehlt");
                r.Bound = r.Window.GetField("bound", Any);
                if (r.Bound == null || r.Bound.IsStatic || r.Bound.FieldType != r.Progress) notes.Add("Feld TreeWindow.bound fehlt");
                r.Allocated = r.Progress.GetField("Allocated", Any);
                if (r.Allocated == null || r.Allocated.IsStatic || !typeof(ICollection<string>).IsAssignableFrom(r.Allocated.FieldType)) notes.Add("Feld Progress.Allocated fehlt");
                r.RefundSel = r.Window.GetField("refundSel", Any);
                if (r.RefundSel == null || r.RefundSel.IsStatic || !typeof(ICollection<string>).IsAssignableFrom(r.RefundSel.FieldType)) notes.Add("Feld TreeWindow.refundSel fehlt");
                r.PendingAdd = r.Window.GetField("pendingAdd", Any);
                if (r.PendingAdd == null || r.PendingAdd.IsStatic) notes.Add("Feld TreeWindow.pendingAdd fehlt");
                else
                {
                    r.PendingCount = r.PendingAdd.FieldType.GetMethod("get_Count", Any, null, Type.EmptyTypes, null);
                    if (r.PendingCount == null || r.PendingCount.ReturnType != typeof(int)) notes.Add("OrderedNodeSelection.Count fehlt");
                }
                if (notes.Count > 0) return false;

                // Darf fehlen (PoV 7.2.1 kennt keine Flaechen von Schluesselknoten).
                try
                {
                    Type ks = pov.GetType("PassiveTree.KeystoneAreas", false);
                    MethodInfo kh = ks != null ? ks.GetMethod("get_Hash", Any, null, Type.EmptyTypes, null) : null;
                    if (kh != null && kh.IsStatic && kh.ReturnType == typeof(int)) r.KeystoneHash = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), kh);
                }
                catch (Exception) { r.KeystoneHash = null; }

                if (!Calls(r.FillDmgPanel, r.StatsShown) || !Calls(r.FillDmgPanel, r.PreviewBuild)) notes.Add("FillDmgPanel ruft StatsShown oder Preview.Build nicht mehr auf");
                if (!Calls(r.AsIfWorn, r.StatsShown)) notes.Add("AsIfWorn ruft StatsShown nicht mehr auf");
                string bad = PreviewWrites(r.Preview, r.StatSet);
                if (bad != null) notes.Add("Preview veraendert einen Werte-Satz (" + bad + ")");

                r.FillMark = Mark(r.FillDmgPanel); r.StatsMark = Mark(r.StatsShown); r.WornMark = Mark(r.AsIfWorn); r.BuildMark = Mark(r.PreviewBuild);
                if (Array.IndexOf(KnownFill, r.FillMark) < 0) notes.Add("FillDmgPanel hat einen anderen Rumpf als geprueft (Fingerabdruck " + r.FillMark + ")");
                if (Array.IndexOf(KnownStats, r.StatsMark) < 0) notes.Add("StatsShown hat einen anderen Rumpf als geprueft (Fingerabdruck " + r.StatsMark + ")");
                if (Array.IndexOf(KnownWorn, r.WornMark) < 0) notes.Add("AsIfWorn hat einen anderen Rumpf als geprueft (Fingerabdruck " + r.WornMark + ")");
                if (Array.IndexOf(KnownBuild, r.BuildMark) < 0) notes.Add("Preview.Build hat einen anderen Rumpf als geprueft (Fingerabdruck " + r.BuildMark + ")");
                return notes.Count == 0;
            }
            catch (Exception e)
            {
                notes.Add("Ausnahme bei der Pruefung: " + e.GetType().Name + ": " + e.Message);
                return false;
            }
        }

        static bool Calls(MethodBase from, MethodBase to)
        {
            foreach (KeyValuePair<OpCode, object> ins in PatchProcessor.ReadMethodBody(from))
            {
                MethodBase m = ins.Value as MethodBase;
                if (m != null && m == to) return true;
            }
            return false;
        }

        // Sucht in allen Methoden von Preview (auch verschachtelte Typen) nach einem Zugriff auf einen Werte-Satz, der mehr
        // tut als lesen. null: keiner gefunden.
        static string PreviewWrites(Type preview, Type statSet)
        {
            List<Type> types = new List<Type>();
            types.Add(preview);
            types.AddRange(preview.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
            foreach (Type t in types)
            {
                foreach (MethodInfo m in t.GetMethods(Any))
                {
                    if (m.IsAbstract || m.GetMethodBody() == null) continue;
                    foreach (KeyValuePair<OpCode, object> ins in PatchProcessor.ReadMethodBody(m))
                    {
                        MethodBase mb = ins.Value as MethodBase;
                        if (mb != null && mb.DeclaringType == statSet && !mb.Name.StartsWith("get_") && Array.IndexOf(ReadOnlyCalls, mb.Name) < 0)
                            return t.Name + "." + m.Name + " ruft StatSet." + mb.Name;
                        FieldInfo f = ins.Value as FieldInfo;
                        if (f != null && f.DeclaringType == statSet && (ins.Key == OpCodes.Stfld || ins.Key == OpCodes.Stsfld))
                            return t.Name + "." + m.Name + " schreibt StatSet." + f.Name;
                    }
                }
            }
            return null;
        }

        // Fingerabdruck eines Methodenrumpfs: Opcodes und die Namen der angesprochenen Methoden, Felder, Typen und Texte
        // (FNV-1a, 64 Bit). Ohne Token und Sprungziele, damit er nur vom Ablauf abhaengt und nicht vom Rest der DLL.
        // Seit 1.0.2 zusaetzlich:
        // - Namen, die der Compiler vergibt, zaehlen ohne ihre laufende Nummer (Norm). Sonst aendert jede neue Methode
        //   irgendwo in derselben Klasse den Fingerabdruck (PoV 7.3.0: FillDmgPanel, nur "DisplayClass783" -> "785").
        // - Die Ruempfe der Lambdas, lokalen Funktionen und Iteratoren, die die Methode anspricht, zaehlen mit
        //   (hoechstens MarkDepth Ebenen tief, nur aus derselben DLL). Vorher zaehlte von ihnen nur der Name.
        // Fuer Methoden ohne solche Namen ist der Wert derselbe wie in 1.0.0 und 1.0.1.
        const int MarkDepth = 3;
        static readonly Regex genPair = new Regex(@"(DisplayClass|9__|b__|\|)(\d+)_(\d+)", RegexOptions.CultureInvariant);
        static readonly Regex genOne = new Regex(@"(d__|AnonymousType)(\d+)", RegexOptions.CultureInvariant);

        // "<>c__DisplayClass783_0" -> "<>c__DisplayClass#_0", "<Fill>b__783_1" -> "<Fill>b__#_1", "<Nodes>d__70" -> "<Nodes>d__#".
        public static string Norm(string name)
        {
            if (name == null || name.IndexOf('<') < 0) return name;
            name = genPair.Replace(name, "$1#_$3");
            return genOne.Replace(name, "$1#");
        }

        public static string Mark(MethodBase method)
        {
            ulong h = 14695981039346656037UL;
            MarkInto(method, ref h, new List<MethodBase>(), 0);
            return h.ToString("x16");
        }

        // Wie viele Ruempfe in den Fingerabdruck eingehen (die Methode selbst plus ihre Lambdas und Iteratoren).
        public static int MarkBodies(MethodBase method)
        {
            ulong h = 0;
            List<MethodBase> seen = new List<MethodBase>();
            MarkInto(method, ref h, seen, 0);
            return seen.Count;
        }

        // Zwei Ruempfe als ein Fingerabdruck (ClassTrees.AddStats samt der Methode, die die Knoten auswaehlt).
        public static string Mark(MethodBase first, MethodBase second)
        {
            if (second == null) return Mark(first);
            return Mark(first) + "+" + Mark(second);
        }

        static void Fnv(ref ulong h, string s)
        {
            for (int i = 0; i < s.Length; i++) { h ^= s[i]; h *= 1099511628211UL; }
        }

        static void MarkInto(MethodBase method, ref ulong h, List<MethodBase> seen, int depth)
        {
            seen.Add(method);
            List<MethodBase> more = null;
            foreach (KeyValuePair<OpCode, object> ins in PatchProcessor.ReadMethodBody(method))
            {
                string s = ins.Key.Name;
                MethodBase mb = ins.Value as MethodBase;
                FieldInfo f = ins.Value as FieldInfo;
                string text = ins.Value as string;
                Type t = ins.Value as Type;
                if (mb != null)
                {
                    s += " " + (mb.DeclaringType != null ? Norm(mb.DeclaringType.Name) : "") + "::" + Norm(mb.Name) + "/" + mb.GetParameters().Length;
                    MethodBase gen = depth < MarkDepth ? GeneratedBody(mb, method) : null;
                    if (gen != null && !seen.Contains(gen))
                    {
                        if (more == null) more = new List<MethodBase>();
                        if (!more.Contains(gen)) more.Add(gen);
                    }
                }
                else if (f != null) s += " " + (f.DeclaringType != null ? Norm(f.DeclaringType.Name) : "") + "::" + Norm(f.Name);
                else if (text != null) s += " \"" + text + "\"";
                else if (t != null) s += " " + Norm(t.Name);
                s += ";";
                Fnv(ref h, s);
            }
            if (more == null) return;
            foreach (MethodBase g in more)
            {
                if (seen.Contains(g)) continue;
                Fnv(ref h, "{" + (g.DeclaringType != null ? Norm(g.DeclaringType.Name) : "") + "::" + Norm(g.Name) + ";");
                MarkInto(g, ref h, seen, depth + 1);
                Fnv(ref h, "}");
            }
        }

        // Der Rumpf, der zu einem vom Compiler erzeugten Ziel gehoert: das Lambda oder die lokale Funktion selbst, bei
        // einem Iterator (new <Name>d__N(...)) dessen MoveNext. null: gewoehnliche Methode, anderer Assembly, ohne Rumpf.
        static MethodBase GeneratedBody(MethodBase target, MethodBase from)
        {
            Type dt = target.DeclaringType;
            if (dt == null || target.Module != from.Module) return null;
            bool genType = dt.Name.IndexOf('<') >= 0;
            if (!genType && target.Name.IndexOf('<') < 0) return null;
            MethodBase body = target;
            if (target.IsConstructor)
            {
                if (!genType) return null;
                body = dt.GetMethod("MoveNext", Any, null, Type.EmptyTypes, null);
                if (body == null) return null;
            }
            if (body.IsAbstract || body.GetMethodBody() == null) return null;
            return body;
        }
    }

    // Verbindet die Kernlogik mit Path of Valheiman.
    public static class Glue
    {
        public static TrimCore Core;
        static Refs R;
        static readonly object[] oneArg = new object[1];
        static string stampClass, stampKey;

        public static void Bind(TrimCore core, Refs r)
        {
            R = r;
            Func<bool> open = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), r.IsOpen);
            core.Now = delegate { return (double)Time.realtimeSinceStartup; };
            core.TreeOpen = open;
            core.ViewHovered = delegate(object view)
            {
                UnityEngine.Object u = view as UnityEngine.Object;
                return u != null && (bool)r.ViewHover.GetValue(view);
            };
            core.TipNode = delegate(object w) { return Alive(w) ? r.TipNode.GetValue(w) : null; };
            core.HoveredOption = delegate(object w) { return Alive(w) ? (int)r.HoveredOption.GetValue(w) : int.MinValue; };
            core.PovPanelOn = delegate
            {
                if (r.ShowDamagePanel == null) return true;
                ConfigEntry<bool> e = r.ShowDamagePanel.GetValue(null) as ConfigEntry<bool>;
                return e == null || e.Value;
            };
            core.CallShowTooltip = delegate(object w, object n) { if (Alive(w)) { oneArg[0] = n; r.ShowTooltip.Invoke(w, oneArg); } };
            core.CallFillPanel = delegate(object w, object n) { if (Alive(w)) { oneArg[0] = n; r.FillDmgPanel.Invoke(w, oneArg); } };
            core.CallPlacePanel = delegate(object w) { if (Alive(w)) r.PlaceDmgPanel.Invoke(w, null); };
            core.HidePanel = delegate(object w)
            {
                if (!Alive(w)) return;
                Component p = r.DmgPanel.GetValue(w) as Component;
                if (p != null && p.gameObject.activeSelf) p.gameObject.SetActive(false);
            };
            if (r.MemoOk) core.StateStamp = StateStampOf;
            Core = core;
        }

        static bool Alive(object o)
        {
            UnityEngine.Object u = o as UnityEngine.Object;
            return u != null;
        }

        // Kennzahl fuer alles, wovon der Stand "vorher" abhaengt und was PoV nicht ueber Progress.AfterChange meldet:
        // welcher Fortschritt gebunden ist, wie viel vergeben, vorgemerkt und zur Rueckgabe gewaehlt ist, und was der
        // Spieler traegt und in welchem Fach es liegt.
        static long StateStampOf(object window)
        {
            unchecked
            {
                if (!Alive(window)) return -1;
                object bound = R.Bound.GetValue(window);
                long h = bound == null ? 0 : RuntimeHelpers.GetHashCode(bound);
                if (bound != null)
                {
                    ICollection<string> alloc = R.Allocated.GetValue(bound) as ICollection<string>;
                    if (alloc != null) h = h * 31 + alloc.Count;
                }
                object pend = R.PendingAdd.GetValue(window);
                if (pend != null) h = h * 31 + (int)R.PendingCount.Invoke(pend, null);
                ICollection<string> refund = R.RefundSel.GetValue(window) as ICollection<string>;
                if (refund != null) h = h * 31 + refund.Count;
                Player p = Player.m_localPlayer;
                // PoV 7.3.0: Flaechen der Schluesselknoten (fehlt in 7.2.1). Aendert sich mit dem, was vergeben ist.
                if (R.KeystoneHash != null)
                {
                    try { h = h * 31 + R.KeystoneHash(); }
                    catch (Exception) { R.KeystoneHash = null; }
                }
                // Aktive Klasse und ihre gewaehlten Knoten (ClassTrees.AddStats liest genau diese beiden Eintraege).
                if (p != null && p.m_customData != null)
                {
                    // PoV 7.3.0, Klasse Raven's Shadow: Lage des Nests und der Weg der Raben (RavenTree.Save schreibt beide
                    // bei jeder Aenderung in die Daten des Spielers). Unter 7.2.1 gibt es die Eintraege nicht.
                    string raven;
                    if (p.m_customData.TryGetValue("pt.raven.nest", out raven) && raven != null) h = h * 31 + raven.GetHashCode();
                    if (p.m_customData.TryGetValue("pt.raven.path", out raven) && raven != null) h = h * 37 + raven.GetHashCode();
                    string act;
                    if (p.m_customData.TryGetValue("pt.sub.active", out act) && act != null)
                    {
                        h = h * 31 + act.GetHashCode();
                        if (!ReferenceEquals(act, stampClass)) { stampClass = act; stampKey = "pt.class." + act + ".nodes"; }
                        string chosen;
                        if (p.m_customData.TryGetValue(stampKey, out chosen) && chosen != null) h = h * 31 + chosen.GetHashCode();
                    }
                }
                Inventory inv = p != null ? p.GetInventory() : null;
                if (inv != null)
                {
                    List<ItemDrop.ItemData> items = inv.GetAllItems();
                    for (int i = 0; i < items.Count; i++)
                    {
                        ItemDrop.ItemData it = items[i];
                        if (it == null) continue;
                        h = h * 31 + RuntimeHelpers.GetHashCode(it);
                        h = h * 31 + (it.m_equipped ? 7 : 3) + it.m_gridPos.x * 13 + it.m_gridPos.y * 17 + it.m_quality * 19;
                    }
                }
                return h;
            }
        }

        static HarmonyMethod Own(string name)
        {
            return new HarmonyMethod(typeof(Glue).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));
        }

        public static void Install(Harmony h, Refs r)
        {
            h.Patch(r.OnPointerEnter, prefix: Own("EnterPrefix"), finalizer: Own("EnterFinalizer"));
            h.Patch(r.ShowTooltip, prefix: Own("ShowPrefix"), postfix: Own("ShowPostfix"));
            h.Patch(r.FillDmgPanel, prefix: Own("FillPrefix"));
            if (r.StatsShown != null) h.Patch(r.StatsShown, prefix: Own("StatsPrefix"), postfix: Own("StatsPostfix"), finalizer: Own("StatsFinalizer"));
            if (r.MemoOk) h.Patch(r.AfterChange, postfix: Own("ChangedPostfix"));
            // Klassenwerte: jede Stelle fuer sich; scheitert eine, bleibt sie, wie PoV sie rechnet.
            for (int i = 0; i < r.ClassFns.Length; i++)
            {
                if (r.ClassFns[i] == null) continue;
                try { h.Patch(r.ClassFns[i], prefix: Own("Class" + i + "Prefix"), postfix: Own("Class" + i + "Postfix")); }
                catch (Exception e)
                {
                    r.ClassNotes.Add(r.ClassFns[i].Name + " liess sich nicht einhaengen: " + e.GetType().Name + ": " + e.Message);
                    r.ClassFns[i] = null;
                }
            }
        }

        // Ohne Rueckgabe und ohne ref: laeuft auch, wenn ein anderer Prefix (Beyond haengt hier auch) das Original auslaesst.
        static void EnterPrefix(object __instance) { Core.EnterBegin(__instance); }
        static void EnterFinalizer() { Core.EnterEnd(); }

        static bool ShowPrefix(object __instance, object __0, out long __state) { return Core.ShowTooltipPrefix(__instance, __0, out __state); }
        static void ShowPostfix(long __state) { Core.ShowTooltipPostfix(__state); }

        static bool FillPrefix(object __instance, object __0) { return Core.FillPanelPrefix(__instance, __0); }

        static bool StatsPrefix(object __instance, object __0, int __1, object __2, object __3, ref object __result, out long __state)
        {
            return Core.StatsPrefix(__instance, __0, __1, __2, __3, ref __result, out __state);
        }

        static void StatsPostfix(object __instance, object __0, int __1, object __2, object __3, object __result, long __state)
        {
            Core.StatsPostfix(__instance, __0, __1, __2, __3, __result, __state);
        }

        // Endet PoVs Werte-Rechnung mit einer Ausnahme, laeuft der Postfix nicht: die Klassenwerte gelten trotzdem nicht weiter.
        static void StatsFinalizer(Exception __exception) { if (__exception != null) Core.ScopeAbort(); }

        static void ChangedPostfix() { Core.StateChanged(); }

        // Klassenwerte: je Stelle ein eigenes Paar, damit der Platz feststeht (kein Nachschlagen je Aufruf).
        static bool Class0Prefix(object __0, ref float __result, out bool __state) { return Core.ClassPrefix(0, __0, ref __result, out __state); }
        static void Class0Postfix(object __0, float __result, bool __state) { Core.ClassPostfix(0, __0, __result, __state); }
        static bool Class1Prefix(object __0, ref float __result, out bool __state) { return Core.ClassPrefix(1, __0, ref __result, out __state); }
        static void Class1Postfix(object __0, float __result, bool __state) { Core.ClassPostfix(1, __0, __result, __state); }
        static bool Class2Prefix(object __0, ref float __result, out bool __state) { return Core.ClassPrefix(2, __0, ref __result, out __state); }
        static void Class2Postfix(object __0, float __result, bool __state) { Core.ClassPostfix(2, __0, __result, __state); }
    }

    // Tiefen-Stoppuhr: misst die Schritte, die Progress.FinishStats aufruft (und FinishStats selbst), solange sie an ist.
    public static class Deep
    {
        sealed class Slot
        {
            public string Name;
            public long Start;
            public int Depth, Calls;
            public double Ms, Max;
        }

        static readonly Dictionary<MethodBase, Slot> slots = new Dictionary<MethodBase, Slot>();
        static readonly double tickMs = 1000.0 / Stopwatch.Frequency;

        public static int Install(Harmony h, Refs r)
        {
            slots.Clear();
            if (r.FinishStats == null) return 0;
            List<MethodBase> targets = new List<MethodBase>();
            targets.Add(r.FinishStats);
            Assembly pov = r.Window.Assembly;
            foreach (KeyValuePair<OpCode, object> ins in PatchProcessor.ReadMethodBody(r.FinishStats))
            {
                MethodInfo m = ins.Value as MethodInfo;
                if (m == null || m.DeclaringType == null || m.DeclaringType.Assembly != pov) continue;
                if (m.IsAbstract || m.IsGenericMethod || m.DeclaringType.IsGenericType || m.ContainsGenericParameters) continue;
                if (m.IsSpecialName || m.GetMethodBody() == null) continue;                        // Eigenschaften, Operatoren
                if (m.DeclaringType == r.StatSet && m.Name != "AddAll") continue;                  // kleine Lesemethoden
                if (!targets.Contains(m)) targets.Add(m);
            }
            HarmonyMethod pre = new HarmonyMethod(typeof(Deep).GetMethod("Pre", BindingFlags.Static | BindingFlags.NonPublic));
            HarmonyMethod fin = new HarmonyMethod(typeof(Deep).GetMethod("Fin", BindingFlags.Static | BindingFlags.NonPublic));
            int n = 0;
            foreach (MethodBase m in targets)
            {
                try
                {
                    Slot s = new Slot();
                    s.Name = (m.DeclaringType != null ? m.DeclaringType.Name + "." : "") + m.Name;
                    slots[m] = s;
                    h.Patch(m, prefix: pre, finalizer: fin);
                    n++;
                }
                catch (Exception) { slots.Remove(m); }
            }
            return n;
        }

        public static void Clear() { slots.Clear(); }

        static void Pre(MethodBase __originalMethod)
        {
            Slot s;
            if (__originalMethod == null || !slots.TryGetValue(__originalMethod, out s)) return;
            if (s.Depth++ == 0) s.Start = Stopwatch.GetTimestamp();
        }

        static void Fin(MethodBase __originalMethod)
        {
            Slot s;
            if (__originalMethod == null || !slots.TryGetValue(__originalMethod, out s) || s.Depth == 0) return;
            if (--s.Depth != 0) return;
            double ms = (Stopwatch.GetTimestamp() - s.Start) * tickMs;
            s.Calls++; s.Ms += ms;
            if (ms > s.Max) s.Max = ms;
        }

        // Anteile seit dem letzten Bericht, die groessten zuerst; setzt die Zaehler zurueck.
        public static string Report()
        {
            if (slots.Count == 0) return null;
            List<Slot> list = new List<Slot>();
            foreach (Slot s in slots.Values) if (s.Calls > 0) list.Add(s);
            if (list.Count == 0) return null;
            list.Sort(delegate(Slot a, Slot b) { return b.Ms.CompareTo(a.Ms); });
            StringBuilder sb = new StringBuilder("Schritte (ms gesamt/Aufrufe/laengster): ");
            int shown = 0;
            foreach (Slot s in list)
            {
                if (shown == 12) break;
                if (shown++ > 0) sb.Append(", ");
                sb.Append(s.Name).Append(' ').Append(s.Ms.ToString("0", CultureInfo.InvariantCulture)).Append('/').Append(s.Calls).Append('/')
                  .Append(s.Max.ToString("0.0", CultureInfo.InvariantCulture));
            }
            foreach (Slot s in slots.Values) { s.Calls = 0; s.Ms = 0; s.Max = 0; }
            return sb.ToString();
        }
    }
}
