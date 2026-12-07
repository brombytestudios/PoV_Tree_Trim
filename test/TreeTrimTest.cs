// Offline-Test der Kernlogik von PoV Tree Trim (src\TrimCore.cs) gegen eine Attrappe von PoVs Baum-Fenster.
// Die Attrappe bildet den Ablauf aus dem IL von PoV 7.2.1 nach: NodeView.OnPointerEnter -> ShowTooltip -> (Text: eine
// Werte-Rechnung) -> FillDmgPanel -> 2 Werte-Rechnungen + 2 je Waffe ueber Preview.Build (Abbruch nach 5 Zeilen mit
// Aenderung). Jede echte Werte-Rechnung kostet in der Attrappe BuildCostMs.
// Aufruf: TreeTrimTest.exe [Muster]   (Muster: Testname mit * am Ende)
using System;
using System.Collections.Generic;
using Senfdeckel.PoVTreeTrim;

sealed class Node
{
    public string Id; public int Value;
    public Node(string id, int value) { Id = id; Value = value; }
}

sealed class View { public Node Node; public bool Hover; public bool Alive = true; }

sealed class Item
{
    public string Name; public int Bonus; public bool Affected = true;
    public Item(string name, int bonus) { Name = name; Bonus = bonus; }
}

sealed class Stats { public long Value; }

sealed class FakePov
{
    public readonly TrimCore Core = new TrimCore();
    public bool Trim = true;
    public float HoverDelay = 0.12f, PanelDelay = 0.25f, Budget = 6f;
    public bool Slicing = true, Baseline = true, Diag = true;

    public long Ms;                       // Uhr der Attrappe in ms
    public int BuildCostMs = 70;
    public int FrameOverheadMs;           // wie PoVs Merker je Bild (TreeWindow.PreviewBoost): die erste Rechnung eines Bilds zahlt ihn
    public int ClassPerNode;              // so oft fragt eine Werte-Rechnung den Klassenwert ab (PoV: je vergebenem Knoten)
    public int ClassCostMs = 1, ClassReal, ClassAsked;
    public float ClassValue = 0.25f;
    public readonly object Player = new object();
    int frameNo, overheadFrame = -1;
    public bool Open = true, PanelOn = true, ThrowInFill, ThrowInShow;
    public readonly HashSet<string> Allocated = new HashSet<string>();
    public readonly Dictionary<string, Node> Nodes = new Dictionary<string, Node>();
    public readonly List<Item> Hotbar = new List<Item>();
    public int Salt;                      // aendert die Werte, ohne die Vergabe zu aendern (Juwel, Stufe)
    public bool SaltInStamp = true;

    public Node Tip; public int HoveredOpt = -1; public string TipText;
    public bool PanelVisible; public List<string> Lines = new List<string>();
    public int Builds, BuildsThisFrame, MaxBuildsPerFrame, TipShown, FillCalls, Placed;
    public readonly List<string> Log = new List<string>();
    public readonly List<string> Warnings = new List<string>();

    public FakePov()
    {
        Core.Enabled = delegate { return Trim; };
        Core.HoverDelay = delegate { return HoverDelay; };
        Core.PanelDelay = delegate { return PanelDelay; };
        Core.Slicing = delegate { return Slicing; };
        Core.SliceBudgetMs = delegate { return Budget; };
        Core.BaselineCache = delegate { return Baseline; };
        Core.Diagnostics = delegate { return Diag; };
        Core.Now = delegate { return Ms / 1000.0; };
        Core.Ticks = delegate { return Ms; };
        Core.TickMs = 1.0;
        Core.Info = delegate(string s) { Log.Add(s); };
        Core.Warn = delegate(string s) { Warnings.Add(s); };
        Core.TreeOpen = delegate { return Open; };
        Core.ViewHovered = delegate(object v) { View x = (View)v; return x != null && x.Alive && x.Hover; };
        Core.TipNode = delegate(object w) { return Tip; };
        Core.HoveredOption = delegate(object w) { return HoveredOpt; };
        Core.StateStamp = delegate(object w) { return Allocated.Count * 31L + (SaltInStamp ? Salt * 7919L : 0L) + Hotbar.Count; };
        Core.PovPanelOn = delegate { return PanelOn; };
        Core.CallShowTooltip = delegate(object w, object n) { ShowTooltip((Node)n); };
        Core.CallFillPanel = delegate(object w, object n) { FillDmgPanel((Node)n); };
        Core.CallPlacePanel = delegate(object w) { Placed++; };
        Core.HidePanel = delegate(object w) { PanelVisible = false; };
    }

    public View Add(string id, int value)
    {
        Node n = new Node(id, value); Nodes[id] = n;
        View v = new View(); v.Node = n;
        return v;
    }

    long Compute(Node extra, int option, Node without, Item worn)
    {
        long v = Salt * 1000003L;
        foreach (string id in Allocated) if (without == null || id != without.Id) v += Nodes[id].Value * 1000L;
        if (extra != null) v += extra.Value * (option >= 0 ? option + 2 : 1);
        if (worn != null) v += worn.Bonus * 100000000L;
        return v;
    }

    public Stats StatsShown(Node extra, int option, Node without, Item worn)
    {
        object result = null; long state;
        bool run = Core.StatsPrefix(this, extra, option, without, worn, ref result, out state);
        if (run)
        {
            Builds++; BuildsThisFrame++; Ms += BuildCostMs;
            if (FrameOverheadMs > 0 && overheadFrame != frameNo) { overheadFrame = frameNo; Ms += FrameOverheadMs; }
            float boost = 0f;
            for (int i = 0; i < ClassPerNode; i++) boost = ClassBoost(Player);
            Stats s = new Stats(); s.Value = Compute(extra, option, without, worn) + (long)(boost * 1000);
            result = s;
        }
        Core.StatsPostfix(this, extra, option, without, worn, result, state);
        return (Stats)result;
    }

    // Wie JotunHeir.SmallNodeBoost(Player): eine Funktion nur des Spielers, in PoV teuer und ohne Merker.
    public float ClassBoost(object player)
    {
        ClassAsked++;
        float result = 0f; bool ran;
        if (Core.ClassPrefix(0, player, ref result, out ran)) { ClassReal++; Ms += ClassCostMs; result = ClassValue; }
        Core.ClassPostfix(0, player, result, ran);
        return result;
    }

    public void ShowTooltip(Node n)
    {
        long st;
        bool run = Core.ShowTooltipPrefix(this, n, out st);
        if (run)
        {
            if (ThrowInShow) throw new InvalidOperationException("Test: ShowTooltip");
            Tip = n; HoveredOpt = -1;
            Stats tipStats = StatsShown(n, -1, null, null);      // TooltipBody -> Described -> tipStats
            TipText = n.Id + "=" + tipStats.Value;
            TipShown++;
            FillDmgPanel(n);
            Placed++;
        }
        Core.ShowTooltipPostfix(st);
    }

    public void FillDmgPanel(Node n)
    {
        if (!Core.FillPanelPrefix(this, n)) return;
        FillCalls++;
        if (ThrowInFill && Core.InPass) throw new InvalidOperationException("Test: FillDmgPanel");
        if (n == null || !PanelOn) { PanelVisible = false; return; }
        bool mine = Allocated.Contains(n.Id);
        int opt = HoveredOpt;
        Stats a, b;
        Func<Item, bool, Stats> f;
        if (mine)
        {
            a = StatsShown(null, -1, n, null); b = StatsShown(n, opt, null, null);
            f = delegate(Item it, bool after) { return after ? StatsShown(n, opt, null, it) : StatsShown(null, -1, n, it); };
        }
        else
        {
            a = StatsShown(null, -1, null, null); b = StatsShown(n, opt, null, null);
            f = delegate(Item it, bool after) { return after ? StatsShown(n, opt, null, it) : StatsShown(null, -1, null, it); };
        }
        List<string> lines = new List<string>();
        int changed = 0;
        if (a.Value != b.Value) lines.Add("Faust " + a.Value + ">" + b.Value);
        foreach (Item it in Hotbar)
        {
            if (changed >= 5) break;
            Stats x = f(it, false) ?? a;
            Stats y = f(it, true) ?? b;
            if (it.Affected && x.Value != y.Value) { lines.Add(it.Name + " " + x.Value + ">" + y.Value); changed++; }
        }
        if (lines.Count == 0) { PanelVisible = false; return; }
        PanelVisible = true; Lines = lines;
    }

    public void Enter(View v)
    {
        Core.EnterBegin(v);
        try { v.Hover = true; ShowTooltip(v.Node); }
        finally { Core.EnterEnd(); }
    }

    public void Exit(View v)
    {
        v.Hover = false;
        if (Tip != null) { Tip = null; PanelVisible = false; HoveredOpt = -1; }
    }

    public void Click(View v)                    // NodeClicked: vergeben, PoV meldet die Aenderung und zeigt den Tooltip neu
    {
        if (!Allocated.Add(v.Node.Id)) Allocated.Remove(v.Node.Id);
        Core.StateChanged();
        ShowTooltip(v.Node);
    }

    public void HoverOption(int idx)
    {
        HoveredOpt = idx;
        FillDmgPanel(Tip);
        Placed++;
    }

    public void Frame(int ms)
    {
        Ms += ms; BuildsThisFrame = 0; frameNo++;
        Core.Tick();
        if (BuildsThisFrame > MaxBuildsPerFrame) MaxBuildsPerFrame = BuildsThisFrame;
    }

    public int Settle()
    {
        int frames = 0;
        do { Frame(16); frames++; } while ((Core.HasPendingTooltip || Core.HasPanelJob) && frames < 2000);
        return frames;
    }

    public string PanelText { get { return PanelVisible ? string.Join(" | ", Lines.ToArray()) : "(aus)"; } }
}

static class TreeTrimTest
{
    static int ok, fail;
    static string only = "*";

    static void Check(bool good, string what)
    {
        if (good) { ok++; Console.WriteLine("  ok    " + what); }
        else { fail++; Console.WriteLine("FAIL  " + what); }
    }

    static bool Wanted(string name)
    {
        if (only == "*") return true;
        foreach (string p in only.Split(','))
        {
            string q = p.Trim();
            if (q.EndsWith("*") ? name.StartsWith(q.Substring(0, q.Length - 1), StringComparison.OrdinalIgnoreCase) : string.Equals(name, q, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    static void Run(string name, Action body)
    {
        if (!Wanted(name)) return;
        Console.WriteLine("== " + name);
        try { body(); }
        catch (Exception e) { fail++; Console.WriteLine("FAIL  " + name + ": Ausnahme " + e); }
    }

    static FakePov Make(bool trim, int weapons, out View[] views)
    {
        FakePov p = new FakePov();
        p.Trim = trim;
        views = new View[24];
        for (int i = 0; i < views.Length; i++) views[i] = p.Add("n" + i, 3 + i * 2);
        for (int i = 0; i < weapons; i++) p.Hotbar.Add(new Item("Waffe" + (i + 1), i + 1));
        p.Allocated.Add("n20"); p.Allocated.Add("n21");
        return p;
    }

    // Was PoV ohne das Plugin fuer diesen Knoten zeigt (gleicher Zustand).
    static string Reference(FakePov like, int node, int option, int weapons)
    {
        View[] v;
        FakePov r = Make(false, weapons, out v);
        r.Allocated.Clear(); foreach (string id in like.Allocated) r.Allocated.Add(id);
        r.Salt = like.Salt;
        r.ClassPerNode = like.ClassPerNode; r.ClassValue = like.ClassValue;
        for (int i = 0; i < like.Hotbar.Count && i < r.Hotbar.Count; i++) r.Hotbar[i].Affected = like.Hotbar[i].Affected;
        r.Enter(v[node]);
        if (option >= 0) r.HoverOption(option);
        return r.PanelText + " # " + r.TipText;
    }

    static int Main(string[] args)
    {
        if (args.Length > 0) only = args[0];

        Run("01-ohne-plugin", delegate
        {
            View[] v; FakePov p = Make(false, 4, out v);
            for (int i = 0; i < 20; i++) { p.Enter(v[i]); p.Frame(16); p.Exit(v[i]); p.Frame(16); }
            Console.WriteLine("        ohne Plugin: 20 Knoten ueberfahren = " + p.Builds + " Werte-Rechnungen, " + p.TipShown + " Tooltips");
            Check(p.Builds == 20 * 11, "PoV allein: 11 Werte-Rechnungen je ueberfahrenem Knoten bei 4 Waffen (1 Text + 2 + 2x4), hier " + p.Builds);
            Check(p.Core.Totals().TipDeferred == 0 && p.Core.Totals().StatCalls == 0, "Enabled = false: nichts gezaehlt, nichts zurueckgestellt");
        });

        Run("02-ueberfahren", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            for (int i = 0; i < 20; i++) { p.Enter(v[i]); p.Frame(16); p.Frame(16); p.Exit(v[i]); p.Frame(16); }
            Counters t = p.Core.Totals();
            Check(p.Builds == 0 && p.TipShown == 0, "20 Knoten ueberfahren (je 32 ms): keine Werte-Rechnung, kein Tooltip (Rechnungen " + p.Builds + ")");
            Check(t.TipDeferred == 20 && t.TipDropped == 20, "20 zurueckgestellt, 20 nie gezeigt (" + t.TipDeferred + "/" + t.TipDropped + ")");
            Check(!p.Core.HasPendingTooltip && !p.Core.HasPanelJob, "nichts haengt nach");
        });

        Run("03-ruhen", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.Enter(v[3]);
            p.Frame(50); Check(p.TipShown == 0, "nach 50 ms noch kein Tooltip");
            p.Frame(50); Check(p.TipShown == 0, "nach 100 ms noch kein Tooltip");
            p.Frame(30);
            Check(p.TipShown == 1 && p.Builds == 1, "nach 130 ms Tooltip mit genau 1 Werte-Rechnung (" + p.Builds + ")");
            Check(!p.PanelVisible && p.Core.HasPanelJob, "Vorschau wartet unsichtbar");
            p.Frame(100); Check(p.Builds == 1, "100 ms nach dem Tooltip rechnet die Vorschau noch nicht");
            p.MaxBuildsPerFrame = 0;
            int frames = p.Settle();
            Check(p.MaxBuildsPerFrame == 1, "je Bild hoechstens 1 Werte-Rechnung bei 70 ms je Rechnung und 6 ms Budget (meiste " + p.MaxBuildsPerFrame + ")");
            Check(p.Builds == 10, "erster Knoten: 10 statt 11 Werte-Rechnungen (Text und nachher sind dieselbe), hier " + p.Builds);
            string want = Reference(p, 3, -1, 4);
            Check(p.PanelText + " # " + p.TipText == want, "Anzeige gleich PoV ohne Plugin: " + p.PanelText);
            Check(p.PanelVisible && p.Placed >= 2, "Vorschau sichtbar und ausgerichtet");
            Console.WriteLine("        Bilder bis fertig: " + frames + ", Durchgaenge " + p.Core.Totals().Passes);
        });

        Run("04-zweiter-knoten", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.Enter(v[3]); p.Settle(); p.Exit(v[3]); p.Frame(16);
            int before = p.Builds;
            p.Enter(v[5]); p.Settle();
            Check(p.Builds - before == 5, "naechster freier Knoten: 5 statt 11 Werte-Rechnungen (Stand vorher gespeichert), hier " + (p.Builds - before));
            Check(p.PanelText + " # " + p.TipText == Reference(p, 5, -1, 4), "Anzeige gleich PoV ohne Plugin");
            Check(p.Core.Totals().BaseHits >= 5, "Stand vorher aus dem Speicher: " + p.Core.Totals().BaseHits);
        });

        Run("05-klick", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.Enter(v[3]); p.Settle();
            p.Click(v[3]);                                   // vergeben: Zustand anders, Tooltip direkt neu
            Check(!p.Core.HasPendingTooltip, "Klick: Tooltip kommt sofort, nichts wartet");
            p.Settle();
            Check(p.PanelText + " # " + p.TipText == Reference(p, 3, -1, 4), "nach dem Vergeben: Anzeige fuer den vergebenen Knoten gleich PoV");
            p.Exit(v[3]); p.Frame(16);
            int before = p.Builds;
            p.Enter(v[6]); p.Settle();
            Check(p.Builds - before == 10, "erster Knoten nach dem Klick rechnet den Stand vorher neu (10), hier " + (p.Builds - before));
            Check(p.PanelText + " # " + p.TipText == Reference(p, 6, -1, 4), "kein alter Stand: Anzeige gleich PoV");
        });

        Run("06-zustand-ohne-meldung", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.Enter(v[3]); p.Settle(); p.Exit(v[3]); p.Frame(16);
            p.Allocated.Add("n22");                          // Aenderung, die PoV nicht meldet: die Kennzahl faengt sie
            p.Enter(v[5]); p.Settle();
            Check(p.PanelText + " # " + p.TipText == Reference(p, 5, -1, 4), "geaenderte Vergabe ohne Meldung: Anzeige gleich PoV");
            Check(p.Core.Totals().Invalidated >= 1, "Stand vorher verworfen");
        });

        Run("07-ablaufzeit", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.SaltInStamp = false;
            p.Enter(v[3]); p.Settle(); p.Exit(v[3]); p.Frame(16);
            p.Salt = 5;                                      // Aenderung, die weder gemeldet wird noch in der Kennzahl steht
            p.Frame(3200);                                   // laenger als die Ablaufzeit
            p.Enter(v[5]); p.Settle();
            Check(p.PanelText + " # " + p.TipText == Reference(p, 5, -1, 4), "nach der Ablaufzeit (3 s) ist der Stand vorher neu gerechnet");
        });

        Run("08-option", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.Enter(v[3]); p.Settle();
            int cancelled = p.Core.Totals().PanelCancelled;
            p.HoverOption(1);
            Check(!p.PanelVisible && p.Core.HasPanelJob, "Option gewaehlt: Vorschau neu, wartet unsichtbar");
            p.Frame(16); p.HoverOption(2);
            Check(p.Core.Totals().PanelCancelled == cancelled + 1, "zweite Option ueberholt die erste");
            p.Settle();
            Check(p.PanelText + " # " + p.TipText == Reference(p, 3, 2, 4), "Anzeige fuer Option 2 gleich PoV: " + p.PanelText);
        });

        Run("09-maus-weg", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.Enter(v[3]);
            for (int i = 0; i < 30; i++) p.Frame(16);        // Tooltip da, Vorschau mitten in den Durchgaengen
            Check(p.Core.HasPanelJob, "Vorschau laeuft noch");
            int builds = p.Builds;
            p.Exit(v[3]);
            for (int i = 0; i < 20; i++) p.Frame(16);
            Check(!p.Core.HasPanelJob && !p.PanelVisible, "Maus weg: Vorschau abgebrochen und unsichtbar");
            Check(p.Builds == builds, "danach keine Werte-Rechnung mehr");
        });

        Run("10-fuenf-zeilen", delegate
        {
            View[] v; FakePov p = Make(true, 8, out v);
            p.Enter(v[3]); p.Settle();
            Check(p.PanelText + " # " + p.TipText == Reference(p, 3, -1, 8), "8 Waffen: Anzeige gleich PoV (Abbruch nach 5 Zeilen)");
            Check(p.Builds == 12, "nur die 5 gezeigten Waffen gerechnet: 12 statt 13, hier " + p.Builds);
            View[] v2; FakePov q = Make(true, 8, out v2);
            q.Hotbar[1].Affected = false; q.Hotbar[2].Affected = false;
            q.Enter(v2[4]); q.Settle();
            Check(q.PanelText + " # " + q.TipText == Reference(q, 4, -1, 8), "Waffen ohne Aenderung dazwischen: Anzeige gleich PoV");
        });

        Run("11-ausnahme", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.ThrowInFill = true;
            p.Enter(v[3]);
            bool threw = false;
            try { p.Settle(); } catch (Exception) { threw = true; }
            Check(!threw, "Ausnahme im verteilten Durchgang kommt nicht aus Tick()");
            Check(p.Warnings.Count == 1 && p.Core.Broken, "eine Warnung, Verteilung fuer die Sitzung aus");
            p.ThrowInFill = false;
            p.Exit(v[3]); p.Frame(16);
            int before = p.Builds;
            p.Enter(v[5]); p.Settle();
            Check(p.Builds - before == 11 && p.PanelVisible, "danach rechnet PoV wieder selbst (11 je Tooltip), hier " + (p.Builds - before));
            Check(p.PanelText + " # " + p.TipText == Reference(p, 5, -1, 4), "Anzeige gleich PoV");
            View[] v2; FakePov q = Make(true, 4, out v2);
            q.ThrowInShow = true;
            q.Enter(v2[3]);
            threw = false;
            try { q.Settle(); } catch (Exception) { threw = true; }
            Check(!threw && q.Warnings.Count == 1, "Ausnahme im zurueckgestellten Tooltip: eine Warnung, nichts fliegt");
            q.ThrowInShow = false; q.Exit(v2[3]); q.Frame(16);
            q.Enter(v2[4]);
            Check(q.TipShown == 1, "danach kommt der Tooltip wieder sofort wie bei PoV");
        });

        Run("12-ohne-verteilung", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.Slicing = false; p.PanelDelay = 0f; p.HoverDelay = 0f;
            p.Enter(v[3]);
            Check(p.TipShown == 1 && p.PanelVisible && p.Builds == 10, "alles sofort wie PoV, nur der Speicher spart: 10 statt 11 (" + p.Builds + ")");
            Check(p.PanelText + " # " + p.TipText == Reference(p, 3, -1, 4), "Anzeige gleich PoV");
            View[] v2; FakePov q = Make(true, 4, out v2);
            q.Slicing = false; q.PanelDelay = 0.25f;
            q.Enter(v2[3]); q.MaxBuildsPerFrame = 0; q.Settle();
            Check(q.Core.Totals().Passes == 1 && q.MaxBuildsPerFrame == 9, "ohne Verteilung, mit Verzoegerung: ein Durchgang mit 9 Rechnungen (" + q.MaxBuildsPerFrame + ")");
            Check(q.PanelText + " # " + q.TipText == Reference(q, 3, -1, 4), "Anzeige gleich PoV");
        });

        Run("13-ohne-speicher", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.Core.MemoAllowed = false;                      // PoV-Fassung ungeprueft: nur Ruhezeit und Verzoegerung
            p.Enter(v[3]); p.Settle();
            Check(p.Builds == 11 && p.Core.Totals().Passes == 1, "ungepruefte PoV-Fassung: PoV rechnet selbst in einem Durchgang (11), hier " + p.Builds);
            Check(p.PanelText + " # " + p.TipText == Reference(p, 3, -1, 4), "Anzeige gleich PoV");
            p.Exit(v[3]); p.Frame(16);
            for (int i = 0; i < 10; i++) { p.Enter(v[i]); p.Frame(16); p.Exit(v[i]); p.Frame(16); }
            Check(p.Builds == 11, "Ruhezeit wirkt weiter: Ueberfahren kostet nichts");
        });

        Run("14-direkt-ueberholt", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.Enter(v[3]); p.Frame(16);
            Check(p.Core.HasPendingTooltip, "Tooltip wartet");
            p.ShowTooltip(v[7].Node);                        // PinTooltip, NumbersChanged usw.
            Check(!p.Core.HasPendingTooltip && p.TipShown == 1 && p.Tip == v[7].Node, "direkter Aufruf kommt sofort und ueberholt den wartenden");
            p.Settle();
            Check(p.Tip == v[7].Node, "der ueberholte Tooltip kommt nicht nach");
        });

        Run("15-fenster-zu", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.Enter(v[3]); p.Settle(); p.Exit(v[3]); p.Enter(v[4]); p.Frame(16);
            p.Open = false; p.Frame(16);
            Check(!p.Core.HasPendingTooltip && !p.Core.HasPanelJob && p.Core.BaselineEntries == 0, "Fenster zu: nichts wartet, Speicher leer");
            Check(p.Log.Count == 1 && p.Log[0].StartsWith("Baum-Stoppuhr"), "Stoppuhr-Zeile beim Schliessen: " + (p.Log.Count > 0 ? p.Log[0] : "-"));
            int builds = p.Builds;
            for (int i = 0; i < 20; i++) p.Frame(16);
            Check(p.Builds == builds && p.Log.Count == 1, "geschlossen: keine Arbeit, keine weitere Zeile");
        });

        Run("16-vergebener-knoten", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.Enter(v[20]); p.Settle();                      // n20 ist vergeben: "ohne den Knoten" haengt am Knoten
            Check(p.PanelText + " # " + p.TipText == Reference(p, 20, -1, 4), "vergebener Knoten: Anzeige gleich PoV");
            p.Exit(v[20]); p.Frame(16);
            p.Enter(v[21]); p.Settle();
            Check(p.PanelText + " # " + p.TipText == Reference(p, 21, -1, 4), "zweiter vergebener Knoten: nichts verwechselt");
        });

        Run("17-budget", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.BuildCostMs = 1; p.Budget = 4f;
            p.Enter(v[3]); p.MaxBuildsPerFrame = 0; p.Settle();
            Check(p.MaxBuildsPerFrame >= 3 && p.MaxBuildsPerFrame <= 5, "schnelle Rechnungen (1 ms): mehrere je Bild bis zum Budget von 4 ms (" + p.MaxBuildsPerFrame + ")");
            Check(p.PanelText + " # " + p.TipText == Reference(p, 3, -1, 4), "Anzeige gleich PoV");
        });

        Run("18-stoppuhr", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.BuildCostMs = 200;
            p.Enter(v[3]); p.Settle();
            bool slow = false; foreach (string s in p.Log) if (s.StartsWith("Ein Knoten-Tooltip brauchte")) slow = true;
            Check(slow, "langsamer Tooltip (200 ms) steht im Log");
            p.Frame(31000);
            bool line = false; foreach (string s in p.Log) if (s.StartsWith("Baum-Stoppuhr: Tooltips 1 ")) line = true;
            Check(line, "Stoppuhr-Zeile nach 30 s: " + p.Log[p.Log.Count - 1]);
            int n = p.Log.Count;
            p.Frame(31000);
            Check(p.Log.Count == n, "ohne Arbeit keine weitere Zeile");
            View[] v2; FakePov q = Make(true, 4, out v2);
            q.Diag = false; q.BuildCostMs = 200;
            q.Enter(v2[3]); q.Settle(); q.Frame(31000); q.Open = false; q.Frame(16);
            Check(q.Log.Count == 0, "Diagnostics = false: keine Zeile");
        });

        Run("19-abschalten", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.Enter(v[3]); p.Frame(16);
            p.Trim = false; p.Frame(16);
            Check(!p.Core.HasPendingTooltip && !p.Core.HasPanelJob, "abgeschaltet: nichts wartet mehr");
            p.Exit(v[3]);
            p.Enter(v[4]);
            Check(p.TipShown == 1 && p.Builds == 11 && p.PanelVisible, "abgeschaltet: PoVs Verhalten (11 Rechnungen sofort), hier " + p.Builds);
        });

        Run("20-vorschau-aus", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.PanelOn = false;                               // PoVs eigener Schalter
            p.Enter(v[3]); p.Settle();
            Check(p.Builds == 1 && !p.PanelVisible && p.Core.Totals().PanelDeferred == 0, "PoVs Vorschau aus: 1 Rechnung, nichts zurueckgestellt");
        });

        Run("21-ansicht-zerstoert", delegate
        {
            View[] v; FakePov p = Make(true, 4, out v);
            p.Enter(v[3]); p.Frame(16);
            v[3].Alive = false;                              // Fenster neu aufgebaut, Ansicht weg
            p.Settle();
            Check(p.TipShown == 0 && !p.Core.HasPendingTooltip, "zerstoerte Knoten-Ansicht: Tooltip verworfen");
        });

        // 1.0.1: PoV rechnet den Klassenwert in einer Werte-Rechnung je vergebenem Knoten neu (im Spiel 730-mal, je 1,3 ms).
        Run("22-klassenwerte", delegate
        {
            View[] v; FakePov p = Make(true, 2, out v);
            p.ClassPerNode = 300;
            float a = p.ClassBoost(p.Player), b = p.ClassBoost(p.Player);
            Check(p.ClassReal == 2 && a == b && p.Core.Totals().ClassHits == 0 && p.Core.Totals().ClassBuilds == 0,
                  "ausserhalb einer Werte-Rechnung rechnet PoV jedes Mal selbst (2 von 2), nichts gemerkt");
            p.ClassReal = 0; p.ClassAsked = 0;
            p.Enter(v[3]); p.Settle();
            Counters t = p.Core.Totals();
            Check(p.ClassAsked == p.Builds * 300, "PoV fragt den Klassenwert 300-mal je Werte-Rechnung ab (" + p.ClassAsked + " bei " + p.Builds + " Rechnungen)");
            Check(p.ClassReal == p.Builds && t.ClassBuilds == p.Builds && t.ClassHits == p.Builds * 299,
                  "gerechnet wird er einmal je Werte-Rechnung (" + p.ClassReal + "), " + t.ClassHits + " kommen aus dem Merker");
            Check(!p.Core.InScope, "nach der Werte-Rechnung gilt kein Klassenwert mehr");
            Check(p.PanelText + " # " + p.TipText == Reference(p, 3, -1, 2), "Anzeige gleich PoV ohne Plugin: " + p.PanelText);
            string line = p.Core.Line();
            Check(line.Contains(" | Klassenwerte " + t.ClassBuilds + " gerechnet, " + t.ClassHits + " gespart") || p.Core.Cur.ClassBuilds != t.ClassBuilds,
                  "Stoppuhr-Zeile nennt die Klassenwerte");

            p.ClassValue = 0.5f; p.Exit(v[3]); p.Frame(16);
            p.Core.StateChanged();                           // Klassenknoten gewaehlt: PoV meldet die Aenderung
            p.Enter(v[5]); p.Settle();
            Check(p.PanelText + " # " + p.TipText == Reference(p, 5, -1, 2), "geaenderter Klassenwert: Anzeige gleich PoV ohne Plugin");

            FakePov q = Make(true, 2, out v); q.ClassPerNode = 300; q.Core.ClassMemo = delegate { return false; };
            q.Enter(v[3]); q.Settle();
            Check(q.ClassReal == q.ClassAsked && q.ClassAsked > 0 && q.Core.Totals().ClassHits == 0, "Reuse class values = false: PoV rechnet jeden selbst");
            Check(q.PanelText + " # " + q.TipText == Reference(q, 3, -1, 2), "ohne Merker: Anzeige gleich PoV ohne Plugin");

            TrimCore c = new TrimCore(); object r0 = null; long st; float f = 0f; bool ran;
            c.StatsPrefix(new object(), null, -1, null, null, ref r0, out st);
            Check(c.InScope, "StatsPrefix oeffnet die Werte-Rechnung");
            bool run1 = c.ClassPrefix(0, p.Player, ref f, out ran); c.ClassPostfix(0, p.Player, 0.75f, ran);
            f = 0f; bool run2 = c.ClassPrefix(0, p.Player, ref f, out ran);
            Check(run1 && !run2 && f == 0.75f, "zweite Abfrage in derselben Werte-Rechnung kommt aus dem Merker (0.75)");
            f = 0f; Check(c.ClassPrefix(0, new object(), ref f, out ran), "ein anderer Spieler bekommt den gemerkten Wert nicht");
            f = 0f; Check(c.ClassPrefix(1, p.Player, ref f, out ran), "eine andere Stelle bekommt den gemerkten Wert nicht");
            c.ScopeAbort();
            f = 0f; Check(c.ClassPrefix(0, p.Player, ref f, out ran) && !c.InScope, "nach einer Ausnahme in der Werte-Rechnung (ScopeAbort) gilt nichts mehr");
            c.StatsPrefix(new object(), null, -1, null, null, ref r0, out st);
            c.ClassPrefix(0, p.Player, ref f, out ran); c.ClassPostfix(0, p.Player, 0.5f, ran);
            c.Tick();
            f = 0f; Check(c.ClassPrefix(0, p.Player, ref f, out ran) && !c.InScope, "ein neues Bild beendet eine haengende Werte-Rechnung");
            c.StatsPrefix(new object(), null, -1, null, null, ref r0, out st);
            c.ClassPrefix(0, p.Player, ref f, out ran); c.ClassPostfix(0, p.Player, 0.5f, ran);
            c.StatsPostfix(new object(), null, -1, null, null, new object(), st);
            f = 0f; Check(c.ClassPrefix(0, p.Player, ref f, out ran) && !c.InScope, "StatsPostfix schliesst die Werte-Rechnung, der Wert gilt nicht weiter");
        });

        // 1.0.1: PoV merkt sich einen Teil der Rechnung nur fuer ein Bild (TreeWindow.PreviewBoost). Im Sammellauf kostete
        // deshalb jeder verteilte Durchgang rund 1 s. Hier: die erste Werte-Rechnung eines Bilds kostet 900 ms mehr.
        Run("23-pov-merker-je-bild", delegate
        {
            View[] v; FakePov p = Make(true, 2, out v);
            p.BuildCostMs = 10; p.FrameOverheadMs = 900;
            long t0 = p.Ms;
            p.Enter(v[3]); p.Settle();
            Counters t = p.Core.Totals();
            Check(t.PassesMax == 1 && t.SlowSpread == 1, "langsame verteilte Werte-Rechnung: die Vorschau wird im selben Bild fertig (meiste Durchgaenge " +
                  t.PassesMax + ", so beendet " + t.SlowSpread + ")");
            Check(p.PanelVisible && p.PanelText + " # " + p.TipText == Reference(p, 3, -1, 2), "Anzeige gleich PoV ohne Plugin");
            Console.WriteLine("        erster Knoten: " + (p.Ms - t0) + " ms auf der Uhr der Attrappe, " + p.Builds + " Werte-Rechnungen");
            Check(p.Ms - t0 < 2 * 900 + 10 * p.Builds + 1000, "Ruhen kostet hoechstens zwei teure Bilder (Text und Vorschau), nicht eines je Durchgang");
            Check(!p.Core.SpreadOff, "nach einem Mal bleibt die Verteilung an");
            for (int i = 4; i <= 5; i++) { p.Exit(v[i - 1]); p.Frame(16); p.Enter(v[i]); p.Settle(); }
            Check(p.Core.SpreadOff, "nach drei Mal nacheinander ist die Verteilung fuer die Sitzung aus");
            int lines = 0; foreach (string s in p.Log) if (s.Contains("nicht mehr ueber mehrere Bilder verteilt")) lines++;
            Check(lines == 1 && p.Warnings.Count == 0, "dazu eine Info-Zeile, keine Warnung (" + lines + "/" + p.Warnings.Count + ")");
            p.Exit(v[5]); p.Frame(16);
            p.Enter(v[6]); p.Settle();
            Counters u = p.Core.Totals();
            Check(u.SlowSpread == 3 && p.PanelVisible, "danach laeuft die Vorschau gleich in einem Bild (Rueckfaelle weiter " + u.SlowSpread + ")");
            Check(p.PanelText + " # " + p.TipText == Reference(p, 6, -1, 2), "Anzeige gleich PoV ohne Plugin");

            FakePov q = Make(true, 2, out v); q.BuildCostMs = 10; q.FrameOverheadMs = 60;
            q.Enter(v[3]); q.Settle();
            Check(q.Core.Totals().SlowSpread == 0 && q.Core.Totals().PassesMax > 1 && !q.Core.SpreadOff,
                  "unter der Grenze (70 ms je Rechnung, Grenze 100) bleibt die Verteilung (" + q.Core.Totals().PassesMax + " Durchgaenge)");

            FakePov z = Make(true, 2, out v); z.BuildCostMs = 10; z.FrameOverheadMs = 900; z.Core.SpreadLimitMs = delegate { return 0f; };
            z.Enter(v[3]); z.Settle();
            Check(z.Core.Totals().SlowSpread == 0 && z.Core.Totals().PassesMax > 1, "Spread limit ms = 0: kein Rueckfall");
        });

        Console.WriteLine("ERGEBNIS: " + ok + " ok, " + fail + " FAIL");
        return fail == 0 ? 0 : 1;
    }
}
