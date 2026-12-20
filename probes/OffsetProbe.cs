// Dev tool: find PlayerGameData offsets. Read-only.
//   offset-probe guess                 values at the hinted offsets (stats, level, name, equipped IDs)
//   offset-probe dump <from> <len>     hex + i32 + UTF-16 view of PlayerGameData (hex args)
//   offset-probe find <u32> [<u32>...] offsets in PGD 0..0x1000 holding these values, in order, 4 apart
//   offset-probe watch <secs>          print every 4-byte change in PGD 0..0x1000
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;

public static class OffsetProbe {
    const int Span = 0x1000;
    static Mem m;

    static long Pgd() {
        long at = m.Scan("48 8B 05 ?? ?? ?? ?? 48 85 C0 74 05 48 8B 40 58 C3 C3");
        if (at == 0) throw new Exception("GameDataMan pattern not found");
        return m.Ptr(m.Ptr(m.Rip(at, 3, 7)) + 8);
    }

    public static int Main(string[] a) {
        m = Mem.Attach();
        if (m == null) { Console.WriteLine("eldenring.exe not running"); return 1; }
        if (a.Length > 0 && a[0] == "near") { // near <hexaddr>...: 12 i32s from addr-0x10, for each address
            for (int i = 1; i < a.Length; i++) {
                long at = Convert.ToInt64(a[i], 16); var b = m.Read(at - 0x10, 48);
                var sb = new StringBuilder(a[i] + ":");
                if (b != null) for (int j = 0; j < 48; j += 4) sb.Append(" " + BitConverter.ToInt32(b, j));
                Console.WriteLine(sb);
            }
            return 0;
        }
        long pgd = Pgd();
        Console.WriteLine("PlayerGameData {0:X}", pgd);
        if (pgd == 0) return 1;
        string mode = a.Length > 0 ? a[0] : "guess";
        if (mode == "guess") Guess(pgd);
        else if (mode == "dump") Dump(pgd, Convert.ToInt32(a[1], 16), Convert.ToInt32(a[2], 16));
        else if (mode == "find") Find(pgd, a);
        else if (mode == "watch") Watch(pgd, a.Length > 1 ? double.Parse(a[1]) : 60);
        else { Console.WriteLine("modes: guess | dump <from> <len> | find <u32>... | watch <secs>"); return 2; }
        return 0;
    }

    static void Guess(long pgd) {
        var b = m.Read(pgd, Span);
        Console.Write("stats @3C:"); for (int i = 0; i < 8; i++) Console.Write(" " + BitConverter.ToInt32(b, 0x3C + i * 4)); Console.WriteLine();
        Console.WriteLine("level @68: " + BitConverter.ToInt32(b, 0x68));
        Console.WriteLine("name  @9C: " + Utf16(b, 0x9C, 32));
        Console.WriteLine("grip @324: {0}  active L/R @328/@32C: {1} {2}", BitConverter.ToInt32(b, 0x324), BitConverter.ToInt32(b, 0x328), BitConverter.ToInt32(b, 0x32C));
        string[] slots = { "L1", "R1", "L2", "R2", "L3", "R3", "arrow1", "bolt1", "arrow2", "bolt2", "unk", "unk", "head", "chest", "arms", "legs", "unk", "tal1", "tal2", "tal3", "tal4", "unk" };
        for (int i = 0; i < slots.Length; i++) {
            int off = 0x398 + i * 4, v = BitConverter.ToInt32(b, off);
            Console.WriteLine("  +{0:X3} {1,-7} {2,11}  0x{3:X8}  masked {4}", off, slots[i], v, v, v & 0x0FFFFFFF);
        }
    }

    static string Utf16(byte[] b, int off, int chars) {
        var s = Encoding.Unicode.GetString(b, off, Math.Min(chars * 2, b.Length - off));
        int z = s.IndexOf('\0'); return z >= 0 ? s.Substring(0, z) : s;
    }

    static void Dump(long pgd, int from, int len) {
        var b = m.Read(pgd + from, len);
        for (int o = 0; o < len; o += 16) {
            var hex = new StringBuilder(); var ints = new StringBuilder();
            for (int i = 0; i < 16 && o + i < len; i++) hex.AppendFormat("{0:X2} ", b[o + i]);
            for (int i = 0; i + 4 <= 16 && o + i + 4 <= len; i += 4) ints.AppendFormat("{0,11}", BitConverter.ToInt32(b, o + i));
            Console.WriteLine("+{0:X4}  {1,-48} {2}  {3}", from + o, hex, ints, Utf16(b, o, 8).Replace('\n', ' '));
        }
    }

    static void Find(long pgd, string[] a) {
        var want = new List<uint>();
        for (int i = 1; i < a.Length; i++) want.Add(uint.Parse(a[i]));
        var b = m.Read(pgd, Span);
        for (int o = 0; o + want.Count * 4 <= Span; o += 4) {
            bool ok = true;
            for (int i = 0; i < want.Count && ok; i++) ok = BitConverter.ToUInt32(b, o + i * 4) == want[i];
            if (ok) Console.WriteLine("match at +{0:X3}", o);
        }
    }

    static void Watch(long pgd, double secs) {
        var prev = m.Read(pgd, Span); var count = new Dictionary<int, int>();
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < secs) {
            var b = m.Read(pgd, Span);
            if (b != null) {
                for (int o = 0; o < Span; o += 4) {
                    int v = BitConverter.ToInt32(b, o), p = BitConverter.ToInt32(prev, o);
                    if (v == p) continue;
                    int c; count.TryGetValue(o, out c); count[o] = ++c;
                    if (c <= 6) Console.WriteLine("{0,8:F2}s  +{1:X3}: {2} -> {3}{4}", clock.Elapsed.TotalSeconds, o, p, v, c == 6 ? "  (muted)" : "");
                }
                prev = b;
            }
            Thread.Sleep(20);
        }
    }
}
