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
    public static void Test_Config_YouTubeCooldown() {
        T.Eq(120, Config.Parse("").YouTubeCooldownSeconds, "default");
        T.Eq(45, Config.Parse("youtube_cooldown=45\n").YouTubeCooldownSeconds, "value");
        T.Eq(0, Config.Parse("youtube_cooldown=0\n").YouTubeCooldownSeconds, "zero ok");
        foreach (var bad in new[] { "abc", "-5" }) {
            var c = Config.Parse("youtube_cooldown=" + bad + "\n");
            T.Eq(120, c.YouTubeCooldownSeconds, "invalid " + bad);
            T.Eq(1, c.Warnings.Count, "warning " + bad);
        }
        var y = Config.Parse("cooldown=10\nyoutube_cooldown=90\n").ForYouTube();
        T.Eq(90, y.CooldownSeconds, "ForYouTube uses youtube_cooldown");
        T.Eq(10, Config.Parse("cooldown=10\nyoutube_cooldown=90\n").CooldownSeconds, "original untouched");
    }
    public static void Test_Config_Separator() {
        T.Eq("|", Config.Parse("").Separator, "default");
        T.Eq("\u2022", Config.Parse("separator = \u2022\n").Separator, "value");
        T.Eq("~", Config.Parse("separator = ~\n").ForYouTube().Separator, "YouTube copy keeps it");
        var c = Config.Parse("separator =\n");
        T.Eq("|", c.Separator, "empty -> default"); T.Eq(1, c.Warnings.Count, "empty warns");
    }
    public static void Test_Config_UnknownKeyWarns() {
        var c = Config.Parse("chanel=x\n");
        T.Eq(1, c.Warnings.Count, "warnings"); T.True(c.Warnings[0].Contains("chanel"), "names key");
    }
}
public static class PlatformConfigTests {
    public static void Test_Config_PlatformsDefaultTwitch() {
        var c = Config.Parse("");
        T.Eq("twitch", string.Join(",", c.Platforms), "platforms"); T.Eq(0, c.Warnings.Count, "warnings");
    }
    public static void Test_Config_PlatformsBoth() {
        var c = Config.Parse("platforms = YouTube, twitch\n");
        T.Eq("youtube,twitch", string.Join(",", c.Platforms), "order, lower-cased");
    }
    public static void Test_Config_PlatformsUnknownWarns() {
        var c = Config.Parse("platforms = twitch, kick\n");
        T.Eq("twitch", string.Join(",", c.Platforms), "twitch kept");
        T.Eq(1, c.Warnings.Count, "warnings"); T.True(c.Warnings[0].Contains("kick"), "names kick");
        c = Config.Parse("platforms = kick\n");
        T.Eq("twitch", string.Join(",", c.Platforms), "fallback");
        T.True(c.Warnings.Count >= 1, "warns");
    }
    public static void Test_Config_YouTubeKeys() {
        var c = Config.Parse("youtube_client_id = id.apps\nyoutube_client_secret = s3cr=t\nyoutube_poll_seconds = 30\n");
        T.Eq("id.apps", c.YouTubeClientId, "id"); T.Eq("s3cr=t", c.YouTubeClientSecret, "secret");
        T.Eq(30, c.YouTubePollSeconds, "poll"); T.Eq(0, c.Warnings.Count, "warnings");
        c = Config.Parse("youtube_poll_seconds = 2\n");
        T.Eq(5, c.YouTubePollSeconds, "min 5"); T.Eq(1, c.Warnings.Count, "warns low");
        c = Config.Parse("youtube_poll_seconds = abc\n");
        T.Eq(15, c.YouTubePollSeconds, "default"); T.Eq(1, c.Warnings.Count, "warns abc");
        T.Eq(15, Config.Parse("").YouTubePollSeconds, "unset default");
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
