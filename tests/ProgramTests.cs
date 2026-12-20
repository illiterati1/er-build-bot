// Tests for Platforms.Runnable (which configured platforms can start).
using System;
using System.Collections.Generic;

public static class ProgramTests {
    static Config Cfg(string text) { return Config.Parse(text); }

    public static void Test_Platforms_SignInOrderTwitchFirst() {
        T.Eq("twitch,youtube", string.Join(",", Platforms.SignInOrder(new List<string> { "youtube", "twitch" }).ToArray()), "swapped");
        T.Eq("twitch,youtube", string.Join(",", Platforms.SignInOrder(new List<string> { "twitch", "youtube" }).ToArray()), "same");
        T.Eq("youtube", string.Join(",", Platforms.SignInOrder(new List<string> { "youtube" }).ToArray()), "youtube only");
    }

    public static void Test_Platforms_YouTubeNeedsKeys() {
        var c = Cfg("platforms = twitch, youtube\nclient_id = abc\n");
        var said = new List<string>();
        var r = Platforms.Runnable(c, delegate(string s) { said.Add(s); });
        T.Eq("twitch", string.Join(",", r.ToArray()), "only twitch");
        T.Eq(1, said.Count, "one message");
        T.Eq("YouTube skipped: set youtube_client_id and youtube_client_secret in config.ini (see the README).", said[0], "text");
    }

    public static void Test_Platforms_Both() {
        var c = Cfg("platforms = twitch, youtube\nclient_id = abc\nyoutube_client_id = a\nyoutube_client_secret = b\n");
        var said = new List<string>();
        var r = Platforms.Runnable(c, delegate(string s) { said.Add(s); });
        T.Eq("twitch,youtube", string.Join(",", r.ToArray()), "both");
        T.Eq(0, said.Count, "silent");
    }

    public static void Test_Platforms_NoneLeft() {
        var c = Cfg("platforms = youtube\n");
        var r = Platforms.Runnable(c, delegate(string s) { });
        T.Eq(0, r.Count, "empty");
    }
}
