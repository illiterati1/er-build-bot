// Display names for item IDs, from data/names.json (embedded in the exe as resource "names.json").
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

public class Names {
    // Weapon ID = base + affinity * 100 + upgrade level.
    static readonly string[] Affinities = {
        "", "Heavy", "Keen", "Quality", "Fire", "Flame Art", "Lightning", "Sacred", "Magic", "Cold", "Poison", "Blood", "Occult" };

    Dictionary<string, string> weapons, armor, talismans, ashes, goods;

    public static Names LoadEmbedded() {
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("names.json")) {
            if (s == null) throw new Exception("names.json resource missing from the exe");
            using (var r = new StreamReader(s, Encoding.UTF8)) return FromJson(r.ReadToEnd());
        }
    }

    public static Names FromJson(string json) {
        var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        var d = ser.Deserialize<Dictionary<string, Dictionary<string, string>>>(json);
        var n = new Names();
        n.weapons = Table(d, "weapons"); n.armor = Table(d, "armor"); n.talismans = Table(d, "talismans");
        n.ashes = Table(d, "ashes"); n.goods = Table(d, "goods");
        return n;
    }

    static Dictionary<string, string> Table(Dictionary<string, Dictionary<string, string>> d, string key) {
        Dictionary<string, string> t;
        return d.TryGetValue(key, out t) && t != null ? t : new Dictionary<string, string>();
    }

    static string Get(Dictionary<string, string> t, int id) {
        string s;
        return t.TryGetValue(id.ToString(), out s) ? s : "#" + id;
    }

    public string Weapon(int id) {
        if (id < 0) return "#" + id;
        int baseId = id / 10000 * 10000, affinity = id % 10000 / 100, level = id % 100;
        string name;
        if (affinity >= Affinities.Length || !weapons.TryGetValue(baseId.ToString(), out name)) return "#" + id;
        var sb = new StringBuilder();
        if (affinity > 0) sb.Append(Affinities[affinity]).Append(' ');
        sb.Append(name);
        if (level > 0) sb.Append(" +").Append(level);
        return sb.ToString();
    }
    public string Armor(int id) { return Get(armor, id); }
    public string Talisman(int id) { return Get(talismans, id); }
    public string Ash(int gemId) { return Get(ashes, gemId); }
    public string Goods(int id) { return Get(goods, id); }
}
