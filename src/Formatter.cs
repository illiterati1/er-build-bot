// Turns a Build into chat messages: one item per section (in config order), packed into messages.
using System;
using System.Collections.Generic;
using System.Linq;

public static class Formatter {
    public const int MaxMessage = 500;

    public static List<string> Format(Build b, Names n, Config c) { return Format(b, n, c, MaxMessage); }
    public static List<string> Format(Build b, Names n, Config c, int max) { return Split(Items(b, n, c), max, c.Separator); }

    public static List<string> Items(Build b, Names n, Config c) {
        var items = new List<string>();
        foreach (var section in c.Show) {
            switch (section) {
                case "name": if (!string.IsNullOrEmpty(b.Name)) items.Add(b.Name); break;
                case "level": items.Add("RL " + b.Level); break;
                case "stats":
                    items.Add(string.Join(" ", Enumerable.Range(0, 8).Select(i => Build.StatNames[i] + " " + b.Stats[i])));
                    break;
                case "weapons":
                    Add(items, "R", Weapons(b.Right, b.RightAsh, c.MarkActive ? b.ActiveRight : -1, n));
                    Add(items, "L", Weapons(b.Left, b.LeftAsh, c.MarkActive ? b.ActiveLeft : -1, n));
                    break;
                case "armor":
                    Add(items, "Armor", b.Armor.Where(id => id > 0 && Array.IndexOf(Build.NakedArmor, id) < 0).Select(n.Armor));
                    break;
                case "talismans": Add(items, "Talismans", Filled(b.Talismans).Select(n.Talisman)); break;
                case "tears": Add(items, "Tears", Filled(b.Tears).Select(n.Goods)); break;
                case "ammo": Add(items, "Ammo", Filled(b.Ammo).Select(n.Weapon)); break;
                case "spells": Add(items, "Spells", Filled(b.Spells).Select(n.Goods)); break;
                case "great_rune":
                    if (b.GreatRune > 0) items.Add("Great Rune: " + n.Goods(b.GreatRune) + (b.GreatRuneActive ? " (active)" : ""));
                    break;
            }
        }
        return items;
    }

    static IEnumerable<int> Filled(int[] ids) { return (ids ?? new int[0]).Where(id => id > 0); }

    static IEnumerable<string> Weapons(int[] ids, int[] ashes, int active, Names n) {
        for (int i = 0; i < ids.Length; i++) {
            if (ids[i] <= 0 || ids[i] == Build.Unarmed) continue;
            string s = (i == active ? "*" : "") + n.Weapon(ids[i]);
            if (ashes != null && i < ashes.Length && ashes[i] >= 0) s += " [" + n.Ash(ashes[i]) + "]";
            yield return s;
        }
    }

    static void Add(List<string> items, string label, IEnumerable<string> names) {
        var list = names.ToList();
        if (list.Count > 0) items.Add(label + ": " + string.Join(", ", list));
    }

    /// <summary>
    /// Packs items into messages of at most max chars, joined by the separator with a space on each side. With more than one message each
    /// starts "(i/n) ", counted in max. Items too long for one message break between their names,
    /// the rest continuing as "Label (cont.): ...".
    /// </summary>
    public static List<string> Split(List<string> items, int max, string separator = Config.DefaultSeparator) {
        string sep = " " + separator + " ";
        if (items.Count == 0) return new List<string>();
        string whole = string.Join(sep, items);
        if (whole.Length <= max) return new List<string> { whole };
        for (int digits = 1; ; digits++) {
            int budget = max - (2 * digits + 4); // "(" + i + "/" + n + ") "
            var bodies = Pack(items.SelectMany(it => Chunk(it, budget)).ToList(), budget, sep);
            if (bodies.Count.ToString().Length > digits) continue;
            return bodies.Select((m, i) => "(" + (i + 1) + "/" + bodies.Count + ") " + m).ToList();
        }
    }

    static List<string> Pack(List<string> pieces, int budget, string sep) {
        var msgs = new List<string>(); string cur = null;
        foreach (var p in pieces) {
            if (cur == null) cur = p;
            else if (cur.Length + sep.Length + p.Length <= budget) cur += sep + p;
            else { msgs.Add(cur); cur = p; }
        }
        if (cur != null) msgs.Add(cur);
        return msgs;
    }

    // Splits one item into pieces of at most budget chars, at ", " between names.
    static IEnumerable<string> Chunk(string item, int budget) {
        if (item.Length <= budget) { yield return item; yield break; }
        int colon = item.IndexOf(": ");
        string label = colon > 0 ? item.Substring(0, colon) : "";
        string body = colon > 0 ? item.Substring(colon + 2) : item;
        string head = colon > 0 ? label + ": " : "", contHead = colon > 0 ? label + " (cont.): " : "";
        string cur = null;
        foreach (var name in body.Split(new[] { ", " }, StringSplitOptions.None)) {
            if (cur == null) cur = head + name;
            else if (cur.Length + 2 + name.Length <= budget) cur += ", " + name;
            else { yield return Cut(cur, budget); head = contHead; cur = head + name; }
        }
        if (cur != null) yield return Cut(cur, budget);
    }

    // Last resort for a single name longer than a whole message.
    static string Cut(string s, int budget) { return s.Length <= budget ? s : s.Substring(0, budget); }
}
