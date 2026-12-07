// Test des Fingerabdrucks von PoV Tree Trim (Refs.Mark, Refs.Norm), ausserhalb des Spiels (.NET Framework).
// Erzeugt kleine Assemblies, die so aufgebaut sind wie der Code, den der C#-Compiler fuer Lambdas und Iteratoren schreibt
// ("<>c__DisplayClass783_0", "<>c", "<Nodes>d__70"), und prueft:
//   - andere laufende Nummern des Compilers          -> derselbe Fingerabdruck
//   - anderer Rumpf eines Lambdas oder eines Iterators -> ein anderer Fingerabdruck
//   - anderer Rumpf der Methode selbst                 -> ein anderer Fingerabdruck
// Fuehrt keinen Code der erzeugten Assemblies und keinen Code von Path of Valheiman aus.
// Aufruf: MarkTest.exe "<Ordner;Ordner;...>" <Ausgabeordner>
using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using Senfdeckel.PoVTreeTrim;

static class MarkTest
{
    static int ok, fail;

    static void Check(bool c, string what)
    {
        if (c) { ok++; Console.WriteLine("  ok    " + what); }
        else { fail++; Console.WriteLine("FAIL  " + what); }
    }

    static int Main(string[] a)
    {
        string[] dirs = a[0].Split(';');
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object s, ResolveEventArgs e)
        {
            string n = new AssemblyName(e.Name).Name + ".dll";
            foreach (string d in dirs) { string p = Path.Combine(d, n); if (File.Exists(p)) return Assembly.LoadFrom(p); }
            return null;
        };
        try { return Run(a[1]); }
        catch (Exception e) { Console.WriteLine("FEHLER " + e); return 2; }
    }

    static int Run(string outDir)
    {
        Directory.CreateDirectory(outDir);
        foreach (string f in Directory.GetFiles(outDir, "MarkSample*.dll")) File.Delete(f);

        // ---- Namen
        Check(Refs.Norm("<>c__DisplayClass783_0") == "<>c__DisplayClass#_0", "Norm: Klasse mit eingefangenen Variablen");
        Check(Refs.Norm("<FillDmgPanel>b__783_1") == "<FillDmgPanel>b__#_1", "Norm: Lambda ohne Einfang");
        Check(Refs.Norm("<>9__783_1") == "<>9__#_1", "Norm: Feld fuer den gemerkten Delegaten");
        Check(Refs.Norm("<FillDmgPanel>g__Fmt|783_2") == "<FillDmgPanel>g__Fmt|#_2", "Norm: lokale Funktion");
        Check(Refs.Norm("<CountedNodes>d__70") == "<CountedNodes>d__#", "Norm: Iterator");
        Check(Refs.Norm("<>f__AnonymousType12`2") == "<>f__AnonymousType#`2", "Norm: anonymer Typ");
        Check(Refs.Norm("<FillDmgPanel>b__0") == "<FillDmgPanel>b__0", "Norm: Lambda in einer DisplayClass bleibt (traegt keine Methoden-Nummer)");
        Check(Refs.Norm("<>c") == "<>c" && Refs.Norm("<i>5__2") == "<i>5__2" && Refs.Norm("<>1__state") == "<>1__state", "Norm: Namen ohne Methoden-Nummer bleiben");
        Check(Refs.Norm("StatsShown") == "StatsShown" && Refs.Norm("Add_d__70") == "Add_d__70" && Refs.Norm(null) == null, "Norm: gewoehnliche Namen bleiben");
        Check(Refs.Norm("<>c__DisplayClass783_0") != Refs.Norm("<>c__DisplayClass783_1"), "Norm: die Nummer innerhalb der Methode zaehlt weiter");
        Check(Refs.Norm("<>c__DisplayClass783_0") == Refs.Norm("<>c__DisplayClass785_0"), "Norm: 783 und 785 (PoV 7.2.1 und 7.3.0) ergeben denselben Namen");

        // ---- Ruempfe
        MethodInfo outA, nodesA, outB, nodesB, outC, nodesC, outD, nodesD, outE, nodesE, outF, nodesF;
        Build(outDir, "MarkSampleA", 783, 70, false, false, false, false, out outA, out nodesA);
        Build(outDir, "MarkSampleB", 785, 72, false, false, false, false, out outB, out nodesB);   // nur andere Nummern
        Build(outDir, "MarkSampleC", 783, 70, true, false, false, false, out outC, out nodesC);    // Lambda in der DisplayClass anders
        Build(outDir, "MarkSampleD", 783, 70, false, true, false, false, out outD, out nodesD);    // Lambda in <>c anders
        Build(outDir, "MarkSampleE", 783, 70, false, false, true, false, out outE, out nodesE);    // Iterator (MoveNext) anders
        Build(outDir, "MarkSampleF", 783, 70, false, false, false, true, out outF, out nodesF);    // Methode selbst anders

        string a = Refs.Mark(outA), an = Refs.Mark(nodesA);
        Console.WriteLine("  MARKEN A: Outer " + a + "  Nodes " + an + "  zusammen " + Refs.Mark(outA, nodesA));
        Check(Refs.MarkBodies(outA) == 3, "Outer: 3 Ruempfe im Fingerabdruck (Methode und zwei Lambdas), sind " + Refs.MarkBodies(outA));
        Check(Refs.MarkBodies(nodesA) == 2, "Nodes: 2 Ruempfe im Fingerabdruck (Methode und MoveNext des Iterators), sind " + Refs.MarkBodies(nodesA));
        Check(Refs.Mark(outB) == a && Refs.Mark(nodesB) == an, "andere laufende Nummern des Compilers: derselbe Fingerabdruck");
        Check(Refs.Mark(outA, nodesA) == Refs.Mark(outB, nodesB), "andere laufende Nummern: auch der zusammengesetzte Fingerabdruck gleich");
        Check(Refs.Mark(outC) != a, "anderer Rumpf des Lambdas in der DisplayClass: anderer Fingerabdruck");
        Check(Refs.Mark(outD) != a, "anderer Rumpf des Lambdas in <>c: anderer Fingerabdruck");
        Check(Refs.Mark(nodesE) != an, "anderer Rumpf des Iterators: anderer Fingerabdruck der Methode, die ihn anlegt");
        Check(Refs.Mark(outE) == a, "gewoehnliche Methoden werden nicht verfolgt: Outer bleibt gleich, wenn sich nur Nodes' Iterator aendert");
        Check(Refs.Mark(outA, nodesA) != Refs.Mark(outE, nodesE), "zusammengesetzter Fingerabdruck (Methode + Iterator-Methode) bemerkt den anderen Iterator");
        Check(Refs.Mark(outF) != a, "anderer Rumpf der Methode selbst: anderer Fingerabdruck");
        Check(Refs.Mark(nodesC) == an && Refs.Mark(nodesD) == an && Refs.Mark(nodesF) == an, "Nodes bleibt gleich, wenn sich nur Outer oder dessen Lambdas aendern");

        Console.WriteLine("ERGEBNIS: " + ok + " ok, " + fail + " FAIL");
        return fail == 0 ? 0 : 1;
    }

    // Sample.S mit
    //   static int Outer(int): legt die DisplayClass an, nimmt die Adressen der beiden Lambdas, ruft Nodes
    //   static object Nodes(int): new <Nodes>d__{m}(int)
    // und den verschachtelten Typen <>c__DisplayClass{n}_0 (<Outer>b__0), <>c (<Outer>b__{n}_1, Feld <>9__{n}_1),
    // <Nodes>d__{m} (MoveNext).
    static void Build(string dir, string name, int n, int m, bool lam, bool cLam, bool iter, bool outer, out MethodInfo outerOut, out MethodInfo nodesOut)
    {
        AssemblyBuilder ab = AppDomain.CurrentDomain.DefineDynamicAssembly(new AssemblyName(name), AssemblyBuilderAccess.Save, dir);
        ModuleBuilder mod = ab.DefineDynamicModule(name, name + ".dll");
        TypeBuilder s = mod.DefineType("Sample.S", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        MethodInfo abs = typeof(Math).GetMethod("Abs", new Type[] { typeof(int) });
        MethodInfo sign = typeof(Math).GetMethod("Sign", new Type[] { typeof(int) });
        ConstructorInfo func = typeof(Func<int, int>).GetConstructor(new Type[] { typeof(object), typeof(IntPtr) });
        ConstructorInfo objCtor = typeof(object).GetConstructor(Type.EmptyTypes);

        TypeBuilder dc = s.DefineNestedType("<>c__DisplayClass" + n + "_0", TypeAttributes.NestedPrivate | TypeAttributes.Sealed);
        ConstructorBuilder dcCtor = dc.DefineDefaultConstructor(MethodAttributes.Public);
        MethodBuilder dcLam = dc.DefineMethod("<Outer>b__0", MethodAttributes.Assembly, typeof(int), new Type[] { typeof(int) });
        ILGenerator il = dcLam.GetILGenerator();
        il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Call, lam ? sign : abs); il.Emit(OpCodes.Ret);

        TypeBuilder cc = s.DefineNestedType("<>c", TypeAttributes.NestedPrivate | TypeAttributes.Sealed);
        cc.DefineDefaultConstructor(MethodAttributes.Public);
        FieldBuilder cache = cc.DefineField("<>9__" + n + "_1", typeof(Func<int, int>), FieldAttributes.Public | FieldAttributes.Static);
        MethodBuilder ccLam = cc.DefineMethod("<Outer>b__" + n + "_1", MethodAttributes.Assembly, typeof(int), new Type[] { typeof(int) });
        il = ccLam.GetILGenerator();
        il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Call, cLam ? sign : abs); il.Emit(OpCodes.Ret);

        TypeBuilder it = s.DefineNestedType("<Nodes>d__" + m, TypeAttributes.NestedPrivate | TypeAttributes.Sealed);
        ConstructorBuilder itCtor = it.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, new Type[] { typeof(int) });
        il = itCtor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Call, objCtor); il.Emit(OpCodes.Ret);
        MethodBuilder move = it.DefineMethod("MoveNext", MethodAttributes.Private, typeof(bool), Type.EmptyTypes);
        il = move.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Call, iter ? sign : abs); il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ret);

        MethodBuilder nodes = s.DefineMethod("Nodes", MethodAttributes.Public | MethodAttributes.Static, typeof(object), new Type[] { typeof(int) });
        il = nodes.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Newobj, itCtor); il.Emit(OpCodes.Ret);

        MethodBuilder outerM = s.DefineMethod("Outer", MethodAttributes.Public | MethodAttributes.Static, typeof(int), new Type[] { typeof(int) });
        il = outerM.GetILGenerator();
        il.Emit(OpCodes.Newobj, dcCtor); il.Emit(OpCodes.Ldftn, dcLam); il.Emit(OpCodes.Newobj, func); il.Emit(OpCodes.Stsfld, cache);
        il.Emit(OpCodes.Ldnull); il.Emit(OpCodes.Ldftn, ccLam); il.Emit(OpCodes.Newobj, func); il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Call, nodes); il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Call, outer ? sign : abs); il.Emit(OpCodes.Ret);

        s.CreateType(); dc.CreateType(); cc.CreateType(); it.CreateType();
        ab.Save(name + ".dll");

        Assembly asm = Assembly.LoadFrom(Path.Combine(dir, name + ".dll"));
        Type st = asm.GetType("Sample.S", true);
        outerOut = st.GetMethod("Outer");
        nodesOut = st.GetMethod("Nodes");
    }
}
