using System.Collections.Generic;
using System.Linq;

public static class FormatterTests {
    static Names names;
    static Names N() { return names ?? (names = Names.LoadEmbedded()); }

    // The spec's example build (level matches the stats: sum 203 - 79).
    static Build Sample() {
        return new Build {
            Name = "Tarnished", Level = 124, Stats = new[] { 60, 20, 30, 18, 50, 9, 9, 7 },
            Right = new[] { 9000225, 9040010, Build.Unarmed }, RightAsh = new[] { 11400, -1, -1 }, ActiveRight = 0,
            Left = new[] { 2260010, -1, -1 }, LeftAsh = new[] { -1, -1, -1 }, ActiveLeft = 0,
            Armor = new[] { 680000, 930100, 790200, 790300 },
            Talismans = new[] { 1231, 2081, 1250, 2160 },
            Tears = new[] { 11000, 11011 },
            Ammo = new[] { 50000000, -1, -1, -1 }, Spells = new[] { 4000 }, GreatRune = 191, GreatRuneActive = true,
        };
    }
    static Config Cfg(string ini) { return Config.Parse(ini); }
    static string J(List<string> l) { return string.Join("\n", l); }

    public static void Test_Format_DefaultExample() {
        T.Eq("RL 124 | Vig 60 Mnd 20 End 30 Str 18 Dex 50 Int 9 Fai 9 Arc 7 | R: Keen Uchigatana +25 [Unsheathe], Rivers of Blood +10 | L: Rotten Crystal Sword +10 | Armor: White Mask, Raptor's Black Feathers, Bloodhound Knight Gauntlets, Bloodhound Knight Greaves | Talismans: Shard of Alexander, Rotten Winged Sword Insignia, Millicent's Prosthesis, Lord of Blood's Exultation | Tears: Crimsonspill Crystal Tear, Opaline Hardtear",
            J(Formatter.Format(Sample(), N(), Cfg(""))), "default build fits one message, no prefix");
    }
    public static void Test_Format_AllSectionsSplitInTwo() {
        var b = Sample(); b.Left = new[] { 2260010, 9040010, 9000225 }; b.LeftAsh = new[] { -1, 20400, -1 };
        var msgs = Formatter.Format(b, N(), Cfg("show = name, level, stats, weapons, armor, talismans, tears, ammo, spells, great_rune"));
        T.Eq(2, msgs.Count, "messages: " + J(msgs));
        T.Eq("(1/2) Tarnished | RL 124 | Vig 60 Mnd 20 End 30 Str 18 Dex 50 Int 9 Fai 9 Arc 7 | R: Keen Uchigatana +25 [Unsheathe], Rivers of Blood +10 | L: Rotten Crystal Sword +10, Rivers of Blood +10 [Bloody Slash], Keen Uchigatana +25 | Armor: White Mask, Raptor's Black Feathers, Bloodhound Knight Gauntlets, Bloodhound Knight Greaves | Talismans: Shard of Alexander, Rotten Winged Sword Insignia, Millicent's Prosthesis, Lord of Blood's Exultation | Tears: Crimsonspill Crystal Tear, Opaline Hardtear", msgs[0], "first");
        T.True(msgs[0].Length <= 500, "first <= 500");
        T.Eq("(2/2) Ammo: Arrow | Spells: Glintstone Pebble | Great Rune: Godrick's Great Rune (active)", msgs[1], "second");
    }
    public static void Test_Format_MaxParam() {
        var b = Sample(); b.Left = new[] { 2260010, 9040010, 9000225 }; b.LeftAsh = new[] { -1, 20400, -1 };
        var c = Cfg("show = name, level, stats, weapons, armor, talismans, tears, ammo, spells, great_rune");
        var small = Formatter.Format(b, N(), c, 200);
        T.True(small.Count >= 2, "split: " + small.Count);
        T.True(small.All(m => m.Length <= 200), "all <= 200");
        T.Eq(J(Formatter.Format(b, N(), c, 500)), J(Formatter.Format(b, N(), c)), "3-arg is 500");
    }
    public static void Test_Format_SingleMessageNoPrefix() {
        T.Eq("RL 124", J(Formatter.Format(Sample(), N(), Cfg("show = level"))), "level only");
    }
    public static void Test_Format_ShowOrderRespected() {
        T.Eq("Talismans: Shard of Alexander, Rotten Winged Sword Insignia, Millicent's Prosthesis, Lord of Blood's Exultation | RL 124",
            J(Formatter.Format(Sample(), N(), Cfg("show = talismans, level"))), "order");
    }
    public static void Test_Format_EmptySectionsSkipped() {
        var b = Sample(); b.Talismans = new[] { -1, 0, -1, -1 }; b.Armor = new[] { 10000, 10100, 790200, 10300 };
        b.Left = new[] { Build.Unarmed, -1, 0 }; b.Tears = new[] { -1, -1 }; b.GreatRune = -1;
        T.Eq("R: Keen Uchigatana +25 [Unsheathe], Rivers of Blood +10 | Armor: Bloodhound Knight Gauntlets",
            J(Formatter.Format(b, N(), Cfg("show = talismans, weapons, armor, tears, great_rune"))), "empty skipped");
    }
    public static void Test_Format_MarkActive() {
        var b = Sample(); b.ActiveRight = 1;
        T.Eq("R: Keen Uchigatana +25 [Unsheathe], *Rivers of Blood +10 | L: *Rotten Crystal Sword +10",
            J(Formatter.Format(b, N(), Cfg("show = weapons\nmark_active = true"))), "marked");
    }
    public static void Test_Format_OwnSkillHidden() {
        T.True(!J(Formatter.Format(Sample(), N(), Cfg("show = weapons"))).Contains("Rivers of Blood +10 ["), "no brackets for own skill");
    }
    public static void Test_Format_GreatRuneActive() {
        var b = Sample();
        T.Eq("Great Rune: Godrick's Great Rune (active)", J(Formatter.Format(b, N(), Cfg("show = great_rune"))), "active");
        b.GreatRuneActive = false;
        T.Eq("Great Rune: Godrick's Great Rune", J(Formatter.Format(b, N(), Cfg("show = great_rune"))), "inactive");
    }
    public static void Test_Format_NameSection() {
        T.Eq("Tarnished | RL 124", J(Formatter.Format(Sample(), N(), Cfg("show = name, level"))), "name");
    }

    public static void Test_Format_Separator() {
        T.Eq("Tarnished \u2022 RL 124", J(Formatter.Format(Sample(), N(), Cfg("show = name, level\nseparator = \u2022"))), "custom");
    }
    public static void Test_Format_LongSeparatorCountedInMax() {
        var msgs = Formatter.Format(Sample(), N(), Cfg("separator = <=====>"), 200);
        T.True(msgs.Count >= 2 && msgs.Any(m => m.Contains(" <=====> ")), "split, separator used: " + J(msgs));
        T.True(msgs.All(m => m.Length <= 200), "all <= 200");
        T.True(!J(msgs).Contains("|"), "no default separator left");
    }

    static List<string> LongItems(int count, int len) {
        return Enumerable.Range(0, count).Select(i => ("Item" + i + ": ") + new string((char)('a' + i % 26), len)).ToList();
    }
    static string Strip(string m) { return m.StartsWith("(") ? m.Substring(m.IndexOf(") ") + 2) : m; }

    public static void Test_Split_NeverOver500() {
        var items = LongItems(40, 90);
        var msgs = Formatter.Split(items, 500);
        T.True(msgs.All(m => m.Length <= 500), "all <= 500: " + string.Join(",", msgs.Select(m => m.Length)));
        T.Eq(string.Join(" | ", items), string.Join(" | ", msgs.Select(Strip)), "all items, in order");
        T.True(msgs[0].StartsWith("(1/" + msgs.Count + ") "), "prefix");
    }
    public static void Test_Split_TenOrMoreMessages() {
        var msgs = Formatter.Split(LongItems(60, 200), 500);
        T.True(msgs.Count >= 10, "count " + msgs.Count);
        T.True(msgs.All(m => m.Length <= 500), "all <= 500 with 2-digit prefix");
        T.True(msgs[9].StartsWith("(10/" + msgs.Count + ") "), "prefix 10");
    }
    public static void Test_Split_LongItemBreaksAtCommas() {
        var spells = Enumerable.Range(0, 80).Select(i => "Spell Name Number " + i).ToList();
        var item = "Spells: " + string.Join(", ", spells);
        T.True(item.Length > 1200, "fixture long");
        var msgs = Formatter.Split(new List<string> { "RL 1", item }, 500);
        T.True(msgs.Count >= 3, "count " + msgs.Count);
        T.True(msgs.All(m => m.Length <= 500), "<= 500");
        var got = msgs.Select(Strip).SelectMany(m => m.Split(new[] { " | " }, System.StringSplitOptions.None))
            .Where(p => p.StartsWith("Spells"))
            .SelectMany(p => p.Substring(p.IndexOf(": ") + 2).Split(new[] { ", " }, System.StringSplitOptions.None));
        T.Eq(string.Join(";", spells), string.Join(";", got), "every name whole, in order");
        T.True(msgs[2].Contains("Spells (cont.): "), "continuation label: " + msgs[2]);
    }
    public static void Test_Split_CountsCharsNotBytes() {
        var item = new string('\u00e9', 499);
        T.Eq(1, Formatter.Split(new List<string> { item }, 500).Count, "499 é fit one message");
        var msgs = Formatter.Split(new List<string> { item, "x" }, 500);
        T.Eq(2, msgs.Count, "plus one more item -> 2");
        T.True(msgs.All(m => m.Length <= 500), "<= 500 chars");
    }
    public static void Test_Split_Empty() { T.Eq(0, Formatter.Split(new List<string>(), 500).Count, "none"); }

    public static void Test_BuildValidate_RejectsEmpty() {
        T.True(new Build().Validate() != null, "all zero rejected");
        T.Eq(null, new Build { Level = 1, Stats = new[] { 10, 10, 10, 10, 10, 10, 10, 10 } }.Validate(), "level 1 ok");
        T.True(new Build { Level = 2, Stats = new[] { 10, 10, 10, 10, 10, 10, 10, 10 } }.Validate() != null, "level mismatch");
        T.True(new Build { Level = 1, Stats = new[] { 100, 10, 10, 10, 10, 10, 10, -60 } }.Validate() != null, "out of range");
        T.Eq(null, Sample().Validate(), "sample valid");
    }
    public static void Test_Config_EmptyShowFallsBack() {
        var c = Config.Parse("show = bogus\n");
        T.Eq(Config.DefaultShow.Replace(" ", ""), string.Join(",", c.Show), "default used");
        T.Eq(2, c.Warnings.Count, "unknown + fallback warnings");
    }
}
