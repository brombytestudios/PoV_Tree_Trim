// PoV Tree Trim - Kernlogik. Ohne Unity, BepInEx und Harmony, damit sie offline pruefbar ist (test\TreeTrimTest.cs).
//
// Ursache, die sie behebt (Docs\Baum-Fenster-Lag.md): Path of Valheiman rechnet fuer jeden Knoten, ueber den die Maus im
// Baum-Fenster faehrt, sofort den ganzen Tooltip. Das sind 1 volle Werte-Rechnung fuer den Text und, mit der Schadens-
// vorschau ("Damage panel by the tooltip"), 2 weitere plus 2 je Waffe in der Schnellleiste, alle in einem Bild.
//
// Was sie tut:
//   1. Ruhezeit: Ein Tooltip, den das Ueberfahren eines Knotens ausloest, kommt erst, wenn die Maus HoverDelay Sekunden
//      auf dem Knoten steht. Wer nur ueber Knoten faehrt (auch beim Ziehen und Zoomen), loest nichts mehr aus.
//   2. Vorschau spaeter und verteilt: Die Schadensvorschau startet PanelDelay Sekunden nach dem Tooltip und rechnet je
//      Bild nur, was in SliceBudgetMs passt (mindestens eine Werte-Rechnung). Dazu laeuft PoVs eigenes FillDmgPanel
//      mehrmals; jede Werte-Rechnung, die schon da ist, kommt aus dem Speicher, hoechstens das Budget kommt neu dazu,
//      der Rest bekommt fuer diesen Durchgang einen Platzhalter. Solange ein Durchgang Platzhalter hatte, bleibt die
//      Vorschau unsichtbar. Angezeigt wird nur ein Durchgang, in dem jede Zahl echt gerechnet ist.
//   3. Speicher: Gleiche Rechnung im selben Tooltip nur einmal (Text und "nachher" der Vorschau sind dieselbe). Der
//      Stand "vorher" (ohne den Knoten) gilt fuer alle Knoten, bis sich Baum, Juwelen oder Ausruestung aendern.
//   4. Stoppuhr: Zaehlt und misst Tooltips und Werte-Rechnungen und schreibt alle 30 s eine Zeile.
// Jede Stufe laesst sich einzeln abschalten; Enabled = false ist PoVs unveraendertes Verhalten.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Senfdeckel.PoVTreeTrim
{
    // Schluessel einer Werte-Rechnung: die vier Argumente von TreeWindow.StatsShown, verglichen ueber die Identitaet.
    public struct StatKey : IEquatable<StatKey>
    {
        public readonly object Extra, Without, Worn;
        public readonly int Option;

        public StatKey(object extra, int option, object without, object worn)
        {
            Extra = extra; Option = option; Without = without; Worn = worn;
        }

        // "vorher"-Stand: haengt an keinem Knoten, nur am Baum und an der (als getragen gedachten) Waffe.
        public bool Baseline { get { return Extra == null && Without == null; } }

        public bool Equals(StatKey o)
        {
            return ReferenceEquals(Extra, o.Extra) && Option == o.Option && ReferenceEquals(Without, o.Without) && ReferenceEquals(Worn, o.Worn);
        }

        public override bool Equals(object o) { return o is StatKey && Equals((StatKey)o); }

        public override int GetHashCode()
        {
            unchecked
            {
                int h = Option;
                h = h * 31 + Id(Extra);
                h = h * 31 + Id(Without);
                h = h * 31 + Id(Worn);
                return h;
            }
        }

        static int Id(object o) { return o == null ? 0 : RuntimeHelpers.GetHashCode(o); }
    }

    public sealed class Counters
    {
        public int Tips;                 // Tooltips, die PoV wirklich aufgebaut hat
        public double TipMs, TipMax;
        public int TipDeferred;          // vom Ueberfahren ausgeloest und zurueckgestellt
        public int TipDropped;           // davon nie gezeigt (Maus war vorher weg)
        public int TipReplayed;          // davon nach der Ruhezeit gezeigt
        public int StatCalls;            // Aufrufe von StatsShown
        public int Builds;               // davon echt gerechnet
        public double BuildMs, BuildMax;
        public int MemoHits;             // aus dem Speicher des Tooltips
        public int BaseHits;             // aus dem Speicher "vorher"
        public int Placeholders;         // Platzhalter in unfertigen Durchgaengen
        public int PanelDeferred, PanelDone, PanelCancelled;
        public int Passes, PassesMax;    // Durchgaenge der Vorschau gesamt, meiste fuer eine Vorschau
        public int Invalidated;          // Speicher "vorher" verworfen
        public int ClassBuilds;          // Klassenwerte innerhalb einer Werte-Rechnung: echt gerechnet
        public int ClassHits;            // davon aus dem Merker (PoV haette sie je vergebenem Knoten neu gerechnet)
        public int SlowSpread;           // verteilte Durchgaenge, die wegen einer langsamen Werte-Rechnung im selben Bild fertig wurden

        public bool Active { get { return Tips + TipDeferred + Builds + PanelDeferred > 0; } }

        public void Add(Counters o)
        {
            Tips += o.Tips; TipMs += o.TipMs; if (o.TipMax > TipMax) TipMax = o.TipMax;
            TipDeferred += o.TipDeferred; TipDropped += o.TipDropped; TipReplayed += o.TipReplayed;
            StatCalls += o.StatCalls; Builds += o.Builds; BuildMs += o.BuildMs; if (o.BuildMax > BuildMax) BuildMax = o.BuildMax;
            MemoHits += o.MemoHits; BaseHits += o.BaseHits; Placeholders += o.Placeholders;
            PanelDeferred += o.PanelDeferred; PanelDone += o.PanelDone; PanelCancelled += o.PanelCancelled;
            Passes += o.Passes; if (o.PassesMax > PassesMax) PassesMax = o.PassesMax;
            Invalidated += o.Invalidated;
            ClassBuilds += o.ClassBuilds; ClassHits += o.ClassHits; SlowSpread += o.SlowSpread;
        }

        public void Reset()
        {
            Tips = 0; TipMs = 0; TipMax = 0; TipDeferred = 0; TipDropped = 0; TipReplayed = 0;
            StatCalls = 0; Builds = 0; BuildMs = 0; BuildMax = 0; MemoHits = 0; BaseHits = 0; Placeholders = 0;
            PanelDeferred = 0; PanelDone = 0; PanelCancelled = 0; Passes = 0; PassesMax = 0; Invalidated = 0;
            ClassBuilds = 0; ClassHits = 0; SlowSpread = 0;
        }
    }

    public sealed class TrimCore
    {
        public const int MaxPasses = 40;          // danach rechnet ein Durchgang ohne Budget zu Ende
        public const double BaselineTtl = 3.0;    // Sekunden; der Stand "vorher" wird spaetestens dann neu gerechnet
        public const double LineEvery = 30.0;
        public const double SlowEvery = 10.0;
        public const int ClassSlots = 8;          // Platz fuer Klassenwerte (das Plugin nutzt drei)
        public const int SlowStreakOff = 3;       // so viele langsame verteilte Durchgaenge nacheinander schalten die Verteilung ab

        // ---- Einstellungen (das Plugin bindet sie an seine Config, die Tests setzen eigene)
        public Func<bool> Enabled = delegate { return true; };
        public Func<float> HoverDelay = delegate { return 0.12f; };
        public Func<float> PanelDelay = delegate { return 0.25f; };
        public Func<bool> Slicing = delegate { return true; };
        public Func<float> SliceBudgetMs = delegate { return 6f; };
        public Func<bool> BaselineCache = delegate { return true; };
        public Func<bool> Diagnostics = delegate { return true; };
        public Func<float> SlowLogMs = delegate { return 150f; };
        public Func<bool> ClassMemo = delegate { return true; };
        public Func<float> SpreadLimitMs = delegate { return 100f; };

        // ---- Umgebung
        public Func<double> Now = delegate { return Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency; };
        public Func<long> Ticks = Stopwatch.GetTimestamp;
        public double TickMs = 1000.0 / Stopwatch.Frequency;
        public Action<string> Info = delegate { };
        public Action<string> Warn = delegate { };
        public Func<string> Extra;                // optional: Zusatz fuer die Stoppuhr-Zeile (Anteile je Rechenschritt)

        // ---- Path of Valheiman (das Plugin bindet per Reflection, die Tests setzen Attrappen)
        public Func<bool> TreeOpen = delegate { return true; };
        public Func<object, bool> ViewHovered = delegate { return true; };   // Knoten-Ansicht lebt und die Maus steht darauf
        public Func<object, object> TipNode = delegate { return null; };     // Fenster -> Knoten des sichtbaren Tooltips
        public Func<object, int> HoveredOption = delegate { return -1; };
        public Func<object, long> StateStamp = delegate { return 0L; };      // Fenster -> Kennzahl aus Baum, Vormerkung, Inventar
        public Func<bool> PovPanelOn = delegate { return true; };            // PoVs Schalter "Damage panel by the tooltip"
        public Action<object, object> CallShowTooltip = delegate { };
        public Action<object, object> CallFillPanel = delegate { };
        public Action<object> CallPlacePanel = delegate { };
        public Action<object> HidePanel = delegate { };

        // Speicher und Verteilung nur, wenn PoVs Ablauf der geprueften Fassung entspricht (setzt das Plugin).
        public bool MemoAllowed = true;

        public readonly Counters Cur = new Counters();   // seit der letzten Stoppuhr-Zeile
        public readonly Counters Sum = new Counters();   // davor

        // ---- Zustand
        int enterDepth;
        object enterView;
        bool replay;                 // wir rufen ShowTooltip gerade selbst (nach der Ruhezeit)
        bool hoverBroken, panelBroken;

        bool hasPend;
        object pendWindow, pendNode, pendView;
        double pendDue;

        sealed class Job
        {
            public object Window, Node;
            public int Option, Gen, Passes;
            public double Due;
        }
        Job job;
        bool inPass, passUnlimited, passIncomplete, passSlow;
        long passStart;
        int passReal;
        object passLast;
        int slowStreak;
        bool spreadOff;

        // Klassenwerte: gelten nur, solange eine Werte-Rechnung von PoV laeuft (scopeDepth > 0).
        int scopeDepth;
        readonly bool[] classHas = new bool[ClassSlots];
        readonly float[] classVal = new float[ClassSlots];
        readonly object[] classWho = new object[ClassSlots];

        int generation;
        readonly Dictionary<StatKey, object> genMemo = new Dictionary<StatKey, object>();
        readonly Dictionary<StatKey, object> baseMemo = new Dictionary<StatKey, object>();
        object baseWindow;
        long baseStamp;
        double baseTime;

        bool wasOpen;
        double lastLine = double.MinValue, lastSlow = double.MinValue;
        int tipBuilds0;
        double tipBuildMs0;
        readonly HashSet<string> warned = new HashSet<string>();

        public bool HasPendingTooltip { get { return hasPend; } }
        public bool HasPanelJob { get { return job != null; } }
        public bool InPass { get { return inPass; } }
        public bool Broken { get { return hoverBroken || panelBroken; } }
        public int BaselineEntries { get { return baseMemo.Count; } }
        public bool InScope { get { return scopeDepth > 0; } }
        public bool SpreadOff { get { return spreadOff; } }      // die Verteilung hat sich in dieser Sitzung selbst abgeschaltet

        bool MemoOn { get { return MemoAllowed && !panelBroken; } }
        bool SlicingOn { get { return MemoOn && !spreadOff && Slicing(); } }

        public Counters Totals()
        {
            Counters t = new Counters();
            t.Add(Sum); t.Add(Cur);
            return t;
        }

        // ================= Zeiger faehrt auf einen Knoten (um NodeView.OnPointerEnter herum)
        public void EnterBegin(object view)
        {
            enterDepth++;
            enterView = view;
        }

        public void EnterEnd()
        {
            if (enterDepth > 0) enterDepth--;
            if (enterDepth == 0) enterView = null;
        }

        // ================= TreeWindow.ShowTooltip
        // false: PoVs Aufruf entfaellt jetzt und kommt nach der Ruhezeit ueber Tick().
        public bool ShowTooltipPrefix(object window, object node, out long state)
        {
            state = 0;
            if (!Enabled()) return true;
            bool hover = enterDepth > 0 && !replay;
            if (hover && node != null && !hoverBroken)
            {
                float delay = HoverDelay();
                if (delay > 0f)
                {
                    if (hasPend && !ReferenceEquals(pendNode, node)) Cur.TipDropped++;
                    else if (hasPend) Cur.TipDeferred--;             // derselbe Knoten noch einmal: nicht doppelt zaehlen
                    hasPend = true; pendWindow = window; pendNode = node; pendView = enterView; pendDue = Now() + delay;
                    Cur.TipDeferred++;
                    return false;
                }
            }
            if (!hover && !replay)
            {
                // Klick, neue Zahlen, Juwel gesetzt usw.: Der Zustand kann jetzt anders sein, und ein wartender
                // Hover-Tooltip ist ueberholt.
                if (hasPend) { hasPend = false; Cur.TipDropped++; }
                InvalidateBaseline();
            }
            BeginGeneration();
            tipBuilds0 = Cur.Builds; tipBuildMs0 = Cur.BuildMs;
            state = Stamp();
            return true;
        }

        // Zeitmarke, die nie 0 ist (0 heisst in den Postfixen: PoV hat nicht gerechnet).
        long Stamp()
        {
            long t = Ticks();
            return t == 0 ? 1 : t;
        }

        public void ShowTooltipPostfix(long state)
        {
            if (state == 0) return;
            double ms = (Ticks() - state) * TickMs;
            Cur.Tips++; Cur.TipMs += ms;
            if (ms > Cur.TipMax) Cur.TipMax = ms;
            if (ms >= SlowLogMs() && Diagnostics())
            {
                double now = Now();
                if (now - lastSlow >= SlowEvery)
                {
                    lastSlow = now;
                    Info("Ein Knoten-Tooltip brauchte " + F0(ms) + " ms, davon " + (Cur.Builds - tipBuilds0) + " Werte-Rechnungen mit " +
                         F0(Cur.BuildMs - tipBuildMs0) + " ms.");
                }
            }
        }

        void BeginGeneration()
        {
            generation++;
            genMemo.Clear();
            if (job != null) { job = null; Cur.PanelCancelled++; }
        }

        // ================= TreeWindow.FillDmgPanel
        // false: PoVs Aufruf entfaellt jetzt; Tick() ruft FillDmgPanel spaeter selbst (dann laeuft dieser Prefix durch).
        public bool FillPanelPrefix(object window, object node)
        {
            if (!Enabled() || inPass) return true;
            if (node == null || !PovPanelOn())
            {
                if (job != null) { job = null; Cur.PanelCancelled++; }
                return true;                                          // PoV blendet die Vorschau selbst aus
            }
            if (panelBroken) return true;
            float delay = PanelDelay();
            if (delay <= 0f && !SlicingOn) return true;               // PoVs direkter Weg (der Speicher hilft trotzdem)
            if (job != null) Cur.PanelCancelled++;
            job = new Job();
            job.Window = window; job.Node = node; job.Option = HoveredOption(window); job.Gen = generation;
            job.Due = Now() + (delay > 0f ? delay : 0f);
            Cur.PanelDeferred++;
            try { HidePanel(window); } catch (Exception e) { WarnOnce("hide", "Vorschau liess sich nicht ausblenden: " + Text(e)); }
            return false;
        }

        // ================= TreeWindow.StatsShown
        // false: result ist gesetzt (aus dem Speicher oder als Platzhalter), PoV rechnet nicht.
        public bool StatsPrefix(object window, object extra, int option, object without, object worn, ref object result, out long state)
        {
            state = 0;
            if (!Enabled()) return true;
            Cur.StatCalls++;
            if (MemoOn)
            {
                StatKey key = new StatKey(extra, option, without, worn);
                object hit;
                if (key.Baseline && BaselineCache())
                {
                    ValidateBaseline(window);
                    if (baseMemo.TryGetValue(key, out hit)) { result = hit; Cur.BaseHits++; if (inPass) passLast = hit; return false; }
                }
                else if (genMemo.TryGetValue(key, out hit)) { result = hit; Cur.MemoHits++; if (inPass) passLast = hit; return false; }

                if (inPass && !passUnlimited && passReal > 0 && passLast != null && (Ticks() - passStart) * TickMs >= SliceBudgetMs())
                {
                    result = passLast;
                    passIncomplete = true;
                    Cur.Placeholders++;
                    return false;
                }
            }
            if (scopeDepth++ == 0) ClearClass();
            state = Stamp();
            return true;
        }

        public void StatsPostfix(object window, object extra, int option, object without, object worn, object result, long state)
        {
            if (state == 0) return;
            if (scopeDepth > 0 && --scopeDepth == 0) ClearClass();
            double ms = (Ticks() - state) * TickMs;
            Cur.Builds++; Cur.BuildMs += ms;
            if (ms > Cur.BuildMax) Cur.BuildMax = ms;
            if (inPass)
            {
                passReal++;
                if (result != null) passLast = result;
                // PoV merkt sich einen Teil der Rechnung nur fuer ein Bild (TreeWindow.PreviewBoost). Ist eine verteilte
                // Werte-Rechnung so langsam, dass dieser Teil sie bestimmt, rechnet der Durchgang im selben Bild zu Ende:
                // dort ist PoVs Merker noch warm, und die Vorschau kostet so viel wie ohne Plugin statt ein Vielfaches.
                if (!passUnlimited)
                {
                    float limit = SpreadLimitMs();
                    if (limit > 0f && ms > limit) { passUnlimited = true; passSlow = true; }
                }
            }
            if (result == null || !MemoOn) return;
            StatKey key = new StatKey(extra, option, without, worn);
            if (key.Baseline && BaselineCache())
            {
                if (baseMemo.Count == 0) { baseWindow = window; baseStamp = StateStamp(window); baseTime = Now(); }
                baseMemo[key] = result;
            }
            else genMemo[key] = result;
        }

        void ValidateBaseline(object window)
        {
            if (baseMemo.Count == 0) return;
            if (!ReferenceEquals(baseWindow, window) || Now() - baseTime > BaselineTtl || StateStamp(window) != baseStamp) InvalidateBaseline();
        }

        // Der Stand "vorher" gilt nicht mehr (PoV meldet eine Aenderung, direkter Tooltip-Aufruf, Fenster zu).
        public void InvalidateBaseline()
        {
            if (baseMemo.Count == 0) return;
            baseMemo.Clear();
            baseWindow = null;
            Cur.Invalidated++;
        }

        // PoV meldet geaenderte Werte (Progress.AfterChange): nichts Gespeichertes gilt mehr.
        public void StateChanged()
        {
            InvalidateBaseline();
            genMemo.Clear();
            ClearClass();
        }

        // ================= Klassenwerte (JotunHeir.SmallNodeBoost, NornOracle.SaturationShare, NornOracle.SaturationRadius)
        // PoV rechnet diese Werte in einer Werte-Rechnung je vergebenem Knoten neu, jedes Mal ueber den ganzen Klassenbaum.
        // Sie haengen nur am Spieler (aktive Klasse und ihre gewaehlten Knoten), und daran aendert eine Werte-Rechnung
        // nichts. Innerhalb EINER Werte-Rechnung reicht deshalb einmal; ueber ihr Ende hinaus wird nichts behalten.
        // false: result ist gesetzt, PoV rechnet nicht.
        public bool ClassPrefix(int slot, object who, ref float result, out bool ran)
        {
            ran = false;
            if (scopeDepth == 0 || slot < 0 || slot >= ClassSlots || !Enabled() || !ClassMemo()) return true;
            if (classHas[slot] && ReferenceEquals(classWho[slot], who)) { result = classVal[slot]; Cur.ClassHits++; return false; }
            ran = true;
            return true;
        }

        public void ClassPostfix(int slot, object who, float result, bool ran)
        {
            if (!ran || scopeDepth == 0 || slot < 0 || slot >= ClassSlots) return;
            classHas[slot] = true; classWho[slot] = who; classVal[slot] = result;
            Cur.ClassBuilds++;
        }

        // Eine Werte-Rechnung ist mit einer Ausnahme geendet, oder ein neues Bild beginnt: kein Klassenwert gilt mehr.
        public void ScopeAbort()
        {
            scopeDepth = 0;
            ClearClass();
        }

        void ClearClass()
        {
            for (int i = 0; i < ClassSlots; i++) { classHas[i] = false; classWho[i] = null; }
        }

        // ================= je Bild (Update des Plugins)
        public void Tick()
        {
            if (scopeDepth != 0) ScopeAbort();        // zwischen zwei Bildern laeuft nie eine Werte-Rechnung
            if (!Enabled())
            {
                if (hasPend || job != null || genMemo.Count > 0 || baseMemo.Count > 0) DropAll();
                return;
            }
            if (!TreeOpen())
            {
                if (wasOpen)
                {
                    wasOpen = false;
                    DropAll();
                    if (Diagnostics() && Cur.Active) WriteLine();
                }
                return;
            }
            if (!wasOpen) { wasOpen = true; lastLine = Now(); }

            if (hasPend)
            {
                bool there;
                try { there = ViewHovered(pendView); } catch (Exception) { there = false; }
                if (!there) { hasPend = false; pendView = null; Cur.TipDropped++; }
                else if (Now() >= pendDue)
                {
                    object w = pendWindow, n = pendNode;
                    hasPend = false; pendWindow = null; pendNode = null; pendView = null;
                    replay = true;
                    try { CallShowTooltip(w, n); Cur.TipReplayed++; }
                    catch (Exception e)
                    {
                        hoverBroken = true;
                        WarnOnce("show", "Der zurueckgestellte Tooltip liess sich nicht zeigen, die Ruhezeit bleibt fuer diese Sitzung aus: " + Text(e));
                    }
                    finally { replay = false; }
                }
            }

            if (job != null)
            {
                bool same;
                try { same = job.Gen == generation && ReferenceEquals(TipNode(job.Window), job.Node) && HoveredOption(job.Window) == job.Option; }
                catch (Exception) { same = false; }
                if (!same) { job = null; Cur.PanelCancelled++; }
                else if (Now() >= job.Due) RunPass();
            }

            if (Diagnostics() && Cur.Active && Now() - lastLine >= LineEvery) WriteLine();
        }

        void RunPass()
        {
            Job j = job;
            inPass = true; passStart = Ticks(); passReal = 0; passIncomplete = false; passLast = null; passSlow = false;
            passUnlimited = !SlicingOn || j.Passes >= MaxPasses;
            bool spread = !passUnlimited;
            bool failed = false;
            try { CallFillPanel(j.Window, j.Node); }
            catch (Exception e)
            {
                failed = true;
                panelBroken = true;
                WarnOnce("fill", "Die verteilte Schadensvorschau ist gescheitert; Verteilung und Speicher bleiben fuer diese Sitzung aus, PoV rechnet wieder selbst: " + Text(e));
            }
            finally { inPass = false; passLast = null; }
            j.Passes++; Cur.Passes++;
            if (failed)
            {
                job = null; genMemo.Clear(); InvalidateBaseline();
                try { HidePanel(j.Window); } catch (Exception) { }
                return;
            }
            if (spread && passSlow)
            {
                Cur.SlowSpread++;
                if (++slowStreak >= SlowStreakOff && !spreadOff)
                {
                    spreadOff = true;
                    Info("Die Schadensvorschau wird in dieser Sitzung nicht mehr ueber mehrere Bilder verteilt: " + SlowStreakOff +
                         " Mal nacheinander brauchte eine verteilte Werte-Rechnung mehr als " + F0(SpreadLimitMs()) +
                         " ms. Path of Valheiman rechnet einen Teil je Bild neu; in einem Bild ist die Vorschau dann schneller fertig.");
                }
            }
            else if (spread && passReal > 0) slowStreak = 0;
            if (!ReferenceEquals(job, j)) return;
            if (passIncomplete)
            {
                try { HidePanel(j.Window); } catch (Exception) { }
                return;
            }
            job = null;
            Cur.PanelDone++;
            if (j.Passes > Cur.PassesMax) Cur.PassesMax = j.Passes;
            try { CallPlacePanel(j.Window); } catch (Exception e) { WarnOnce("place", "Vorschau liess sich nicht ausrichten: " + Text(e)); }
        }

        void DropAll()
        {
            if (hasPend) { hasPend = false; Cur.TipDropped++; }
            pendWindow = null; pendNode = null; pendView = null;
            if (job != null) { job = null; Cur.PanelCancelled++; }
            genMemo.Clear();
            InvalidateBaseline();
        }

        // ================= Stoppuhr
        public string Line()
        {
            Counters c = Cur;
            StringBuilder sb = new StringBuilder();
            sb.Append("Baum-Stoppuhr: Tooltips ").Append(c.Tips);
            if (c.Tips > 0) sb.Append(" (").Append(F0(c.TipMs)).Append(" ms gesamt, laengster ").Append(F0(c.TipMax)).Append(" ms)");
            sb.Append("; beim Ueberfahren zurueckgestellt ").Append(c.TipDeferred).Append(", davon nie gezeigt ").Append(c.TipDropped);
            sb.Append("; Werte-Rechnungen ").Append(c.Builds);
            if (c.Builds > 0) sb.Append(" (im Schnitt ").Append(F1(c.BuildMs / c.Builds)).Append(" ms, laengste ").Append(F0(c.BuildMax)).Append(" ms)");
            sb.Append(", gespart ").Append(c.MemoHits + c.BaseHits).Append(" (").Append(c.BaseHits).Append(" davon Stand vorher)");
            sb.Append("; Vorschau ").Append(c.PanelDone).Append(" fertig in ").Append(c.Passes).Append(" Durchgaengen (meiste ").Append(c.PassesMax)
              .Append("), ").Append(c.PanelCancelled).Append(" ueberholt");
            if (Extra != null)
            {
                string x = null;
                try { x = Extra(); } catch (Exception) { }
                if (!string.IsNullOrEmpty(x)) sb.Append(" | ").Append(x);
            }
            if (c.ClassBuilds + c.ClassHits + c.SlowSpread > 0)
            {
                sb.Append(" | Klassenwerte ").Append(c.ClassBuilds).Append(" gerechnet, ").Append(c.ClassHits).Append(" gespart");
                if (c.SlowSpread > 0) sb.Append("; ").Append(c.SlowSpread).Append(" Durchgaenge im selben Bild zu Ende gerechnet");
                if (spreadOff) sb.Append("; Verteilung aus");
            }
            return sb.ToString();
        }

        void WriteLine()
        {
            lastLine = Now();
            Info(Line());
            Sum.Add(Cur);
            Cur.Reset();
        }

        void WarnOnce(string key, string text)
        {
            if (warned.Add(key)) Warn(text);
        }

        static string Text(Exception e)
        {
            while (e.InnerException != null) e = e.InnerException;
            return e.GetType().Name + ": " + e.Message;
        }

        static string F0(double v) { return v.ToString("0", CultureInfo.InvariantCulture); }
        static string F1(double v) { return v.ToString("0.0", CultureInfo.InvariantCulture); }
    }
}
