public static class ConfigTests {
    public static void Test_Config_Defaults() {
        var c = Config.Parse("channel=somechan\n");
        T.Eq("somechan", c.Channel, "channel"); T.Eq("!build", c.Command, "command");
        T.Eq(30, c.CooldownSeconds, "cooldown"); T.Eq(false, c.ModsOnly, "mods_only");
        T.Eq("level,stats,weapons,armor,talismans,tears", string.Join(",", c.Show), "show");
        T.Eq(false, c.MarkActive, "mark_active");
        T.Eq(0, c.Warnings.Count, "warnings");
    }
    public static void Test_Config_ChannelFromUrl() {
        T.Eq("somechan", Config.Parse("channel=https://www.twitch.tv/SomeChan\n").Channel, "https url");
        T.Eq("somechan", Config.Parse("channel = twitch.tv/somechan/\n").Channel, "no scheme, trailing slash");
        T.Eq("somechan", Config.Parse("channel=https://twitch.tv/SomeChan?sr=a\n").Channel, "query");
        T.Eq("somechan", Config.Parse("channel=#SomeChan\n").Channel, "hash");
    }
    public static void Test_Config_ShowOrderAndUnknown() {
        var c = Config.Parse("show = talismans, Weapons , bogus,grip\n");
        T.Eq("talismans,weapons", string.Join(",", c.Show), "show");
        T.Eq(2, c.Warnings.Count, "warning count");
        T.True(c.Warnings[0].Contains("bogus") && c.Warnings[1].Contains("grip"), "warnings name the sections");
    }
    public static void Test_Config_CommentsAndCase() {
        var c = Config.Parse("; comment\n# another\nCHANNEL = #SomeChan\nMods_Only=TRUE\ncommand=!gear\nmark_active=yes\nclient_id=abc123\n");
        T.Eq("somechan", c.Channel, "channel"); T.Eq(true, c.ModsOnly, "mods_only");
        T.Eq("!gear", c.Command, "command"); T.Eq(true, c.MarkActive, "mark_active");
        T.Eq("abc123", c.ClientId, "client_id");
    }
    public static void Test_Config_BadNumber() {
        var c = Config.Parse("cooldown=abc\nmods_only=maybe\n");
        T.Eq(30, c.CooldownSeconds, "cooldown"); T.Eq(false, c.ModsOnly, "mods_only");
        T.Eq(2, c.Warnings.Count, "warnings");
    }
    public static void Test_Config_UnknownKeyWarns() {
        var c = Config.Parse("chanel=x\n");
        T.Eq(1, c.Warnings.Count, "warnings"); T.True(c.Warnings[0].Contains("chanel"), "names key");
    }
}
public static class ConfigExampleTests {
    public static void Test_Config_ExampleFileParsesClean() {
        var c = Config.Load("config.example.ini");
        T.Eq(0, c.Warnings.Count, "warnings: " + string.Join("; ", c.Warnings));
        T.Eq(string.Join(",", Config.Parse("").Show), string.Join(",", c.Show), "example show == default");
    }
}
public static class ChannelDefaultTests {
    public static void Test_Config_ChannelDefaultsToSignedInAccount() {
        T.Eq("someone", Config.Parse("").ResolveChannel("SomeOne"), "empty channel -> signed-in login, lowercased");
        T.Eq("otherchan", Config.Parse("channel = OtherChan").ResolveChannel("someone"), "explicit channel wins");
        T.Eq("", Config.Parse("").ResolveChannel(null), "no login, no channel");
    }
}
