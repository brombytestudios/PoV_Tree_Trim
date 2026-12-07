// Bindungstest von PoV Tree Trim gegen eine echte PathOfValheiman.dll, ausserhalb des Spiels (.NET Framework):
// ruft Refs.Resolve des gebauten Plugins auf (dieselbe Pruefung wie beim Spielstart) und haengt die Patches zur Probe ein.
// Fuehrt keinen Code von Path of Valheiman aus.
// Aufruf: BindTest.exe "<Ordner;Ordner;...>" <PathOfValheiman.dll> [pflicht|auskunft]
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Senfdeckel.PoVTreeTrim;

static class BindTest
{
    static int Main(string[] a)
    {
        string[] dirs = a[0].Split(';');
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object s, ResolveEventArgs e)
        {
            string n = new AssemblyName(e.Name).Name + ".dll";
            foreach (string d in dirs) { string p = Path.Combine(d, n); if (File.Exists(p)) return Assembly.LoadFrom(p); }
            return null;
        };
        try { return Run(a[1], a.Length > 2 && a[2] == "auskunft"); }
        catch (Exception e) { Console.WriteLine("FEHLER " + e); return 2; }
    }

    static int Run(string povPath, bool infoOnly)
    {
        Assembly pov = Assembly.LoadFrom(povPath);
        Console.WriteLine("PoV: " + povPath);
        List<string> missing = new List<string>(), notes = new List<string>();
        Refs r = Refs.Resolve(pov, missing, notes);
        if (r == null)
        {
            Console.WriteLine((infoOnly ? "anders" : "FAIL") + "  Stufe A: " + string.Join("; ", missing.ToArray()));
            Console.WriteLine("ERGEBNIS: Plugin bliebe aus");
            return infoOnly ? 0 : 1;
        }
        Console.WriteLine("  ok    Stufe A: ShowTooltip, FillDmgPanel, PlaceDmgPanel, IsOpen, NodeView.OnPointerEnter, tipNode, hoveredOption, dmgPanel, NodeView.hover; Aufbau OnPointerEnter -> ShowTooltip -> FillDmgPanel");
        Console.WriteLine("  " + (r.ShowDamagePanel != null ? "ok   " : "fehlt") + " Plugin.ShowDamagePanel (PoVs eigener Schalter; darf fehlen)");
        Console.WriteLine("  MARKEN Fill " + r.FillMark + "  Stats " + r.StatsMark + "  Worn " + r.WornMark + "  Build " + r.BuildMark);
        if (r.StatsShown != null && r.AsIfWorn != null && r.PreviewBuild != null)
            Console.WriteLine("  RUEMPFE im Fingerabdruck (Methode samt Lambdas und Iteratoren): Fill " + Refs.MarkBodies(r.FillDmgPanel) + "  Stats " + Refs.MarkBodies(r.StatsShown) + "  Worn " + Refs.MarkBodies(r.AsIfWorn) + "  Build " + Refs.MarkBodies(r.PreviewBuild));
        if (r.MemoOk) Console.WriteLine("  ok    Stufe B: StatsShown, AsIfWorn, Preview.Build, Progress.AfterChange, bound, Allocated, pendingAdd, refundSel; Preview liest Werte-Saetze nur; Fingerabdruecke wie hinterlegt");
        else Console.WriteLine((infoOnly ? "  anders" : "FAIL ") + " Stufe B bliebe aus: " + string.Join("; ", notes.ToArray()));
        Console.WriteLine("  " + (r.FinishStats != null ? "ok   " : "fehlt") + " Progress.FinishStats (nur Tiefen-Stoppuhr)");
        Console.WriteLine("  " + (r.KeystoneHash != null ? "ok   " : "fehlt") + " KeystoneAreas.Hash (Zustandsstempel; gibt es erst ab PoV 7.3.0, darf fehlen)");
        Console.WriteLine("  MARKEN Klasse " + string.Join(" ", r.ClassMarks) + "  AddStats " + r.ClassAddMark + "  Rows " + r.ClassRowsMark);
        if (r.ClassCount == Refs.ClassTargets.Length) Console.WriteLine("  ok    Klassenwerte: " + r.ClassCount + " von " + Refs.ClassTargets.Length + " Stellen (JotunHeir.SmallNodeBoost, NornOracle.SaturationShare, NornOracle.SaturationRadius); Fingerabdruecke wie hinterlegt");
        else Console.WriteLine((infoOnly ? "  anders" : "FAIL ") + " Klassenwerte: " + r.ClassCount + " von " + Refs.ClassTargets.Length + " Stellen: " + string.Join("; ", r.ClassNotes.ToArray()));

        // Patches zur Probe einhaengen: prueft, dass Harmony die Signaturen unserer Prefixe, Postfixe und Finalizer annimmt.
        bool patched = false;
        string why = null;
        Harmony h = new Harmony("senfdeckel.povtreetrim.bindtest");
        try
        {
            Glue.Bind(new TrimCore(), r);
            Glue.Install(h, r);
            int n = 0;
            foreach (MethodBase m in h.GetPatchedMethods()) n++;
            patched = true;
            Console.WriteLine("  ok    Harmony nimmt die Patches an: " + n + " gepatchte Methoden");
            int deep = 0;
            Harmony hd = new Harmony("senfdeckel.povtreetrim.bindtest.deep");
            try { deep = Deep.Install(hd, r); Console.WriteLine("  ok    Tiefen-Stoppuhr: " + deep + " Schritte von FinishStats gepatcht"); }
            catch (Exception e) { Console.WriteLine("  anders Tiefen-Stoppuhr liess sich nicht einhaengen: " + Inner(e)); }
            finally { try { hd.UnpatchSelf(); } catch (Exception) { } Deep.Clear(); }
        }
        catch (Exception e) { why = Inner(e); }
        finally { try { h.UnpatchSelf(); } catch (Exception) { } }
        if (!patched) Console.WriteLine((infoOnly ? "  anders" : "FAIL ") + " Harmony lehnt einen Patch ab: " + why);

        if (patched && r.ClassNotes.Count > 0 && r.ClassCount < Refs.ClassTargets.Length)
            Console.WriteLine((infoOnly ? "  anders" : "FAIL ") + " Klassenwerte nach dem Einhaengen: " + r.ClassCount + " Stellen: " + string.Join("; ", r.ClassNotes.ToArray()));
        bool good = r.MemoOk && patched && r.ClassCount == Refs.ClassTargets.Length;
        Console.WriteLine("ERGEBNIS: Stufe " + (r.MemoOk ? "B (Ruhezeit, Verzoegerung, Verteilung, Speicher)" : "A (nur Ruhezeit und Verzoegerung)") + (patched ? ", Patches angenommen" : ", Patches abgelehnt"));
        return good || infoOnly ? 0 : 1;
    }

    static string Inner(Exception e)
    {
        while (e.InnerException != null) e = e.InnerException;
        return e.GetType().Name + ": " + e.Message;
    }
}
