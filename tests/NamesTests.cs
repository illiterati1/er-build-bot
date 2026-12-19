public static class NamesTests {
    static Names N() {
        return Names.FromJson("{\"weapons\":{\"1000000\":\"Dagger\",\"1030000\":\"Mis\u00e9ricorde\",\"9000000\":\"Uchigatana\"}," +
            "\"armor\":{\"40000\":\"Iron Helmet\"},\"talismans\":{\"1000\":\"Crimson Amber Medallion\"}," +
            "\"ashes\":{\"10000\":\"Lion's Claw\"},\"goods\":{\"4000\":\"Glintstone Pebble\"}}");
    }
    public static void Test_Names_WeaponAffinityLevel() {
        var n = N();
        T.Eq("Keen Dagger +25", n.Weapon(1000225), "keen +25");
        T.Eq("Dagger", n.Weapon(1000000), "plain");
        T.Eq("Occult Uchigatana +3", n.Weapon(9001203), "occult +3");
        T.Eq("Flame Art Dagger", n.Weapon(1000500), "flame art +0");
    }
    public static void Test_Names_UnknownIds() {
        var n = N();
        T.Eq("#999999999", n.Weapon(999999999), "weapon");
        T.Eq("#1001300", n.Weapon(1001300), "affinity 13 unknown");
        T.Eq("#-1", n.Goods(-1), "goods");
        T.Eq("#5", n.Armor(5), "armor"); T.Eq("#5", n.Talisman(5), "talisman"); T.Eq("#5", n.Ash(5), "ash");
    }
    public static void Test_Names_Lookups() {
        var n = N();
        T.Eq("Iron Helmet", n.Armor(40000), "armor"); T.Eq("Crimson Amber Medallion", n.Talisman(1000), "talisman");
        T.Eq("Lion's Claw", n.Ash(10000), "ash"); T.Eq("Glintstone Pebble", n.Goods(4000), "goods");
    }
    public static void Test_Names_NonAscii() { T.Eq("Mis\u00e9ricorde", N().Weapon(1030000), "name"); }
    public static void Test_Names_EmbeddedLoads() {
        var n = Names.LoadEmbedded();
        T.Eq("Crimson Amber Medallion", n.Talisman(1000), "talisman");
        T.Eq("Mis\u00e9ricorde", n.Weapon(1030000), "utf-8 from embedded file");
        T.Eq("Glintstone Pebble", n.Goods(4000), "spell");
    }
}
