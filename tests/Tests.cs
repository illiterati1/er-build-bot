// Minimal test runner: runs every public static void Test_*() in this assembly.
using System;
using System.Linq;
using System.Reflection;

public static class T {
    public static void Eq(object want, object got, string what) {
        if (!Equals(want, got)) throw new Exception(what + ": want <" + want + ">, got <" + got + ">");
    }
    public static void True(bool cond, string what) { if (!cond) throw new Exception(what); }

    public static int Main(string[] args) {
        int pass = 0, fail = 0;
        var tests = Assembly.GetExecutingAssembly().GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.Name.StartsWith("Test_") && m.GetParameters().Length == 0)
            .OrderBy(m => m.DeclaringType.Name).ThenBy(m => m.Name);
        foreach (var m in tests) {
            string name = m.Name.Substring(5);
            if (args.Length > 0 && !name.Contains(args[0])) continue;
            try { m.Invoke(null, null); pass++; Console.WriteLine("PASS " + name); }
            catch (TargetInvocationException e) { fail++; Console.WriteLine("FAIL " + name + ": " + e.InnerException.Message); }
        }
        Console.WriteLine(pass + " passed, " + fail + " failed");
        return fail;
    }
}
