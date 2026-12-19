// Tests for the pure IRC parts: line parsing, tag -> ChatMessage mapping, send pacing.
using System;
using System.Collections.Generic;
using System.Linq;

public static class ChatTests {
    public static void Test_Irc_ParsesPrivmsgWithTags() {
        var p = Irc.Parse("@badge-info=;badges=moderator/1;display-name=Foo;mod=1 :foo!foo@foo.tmi.twitch.tv PRIVMSG #chan :!build");
        T.Eq("PRIVMSG", p.Command, "command");
        T.Eq(2, p.Params.Count, "param count");
        T.Eq("#chan", p.Params[0], "channel");
        T.Eq("!build", p.Params[1], "text");
        T.Eq("1", p.Tags["mod"], "mod tag");
        T.Eq("", p.Tags["badge-info"], "empty tag");
        T.Eq("foo!foo@foo.tmi.twitch.tv", p.Prefix, "prefix");
        var m = Irc.ToChatMessage(p);
        T.Eq("chan", m.Channel, "channel");
        T.Eq("Foo", m.User, "user");
        T.Eq("!build", m.Text, "text");
        T.True(m.IsMod, "mod");
        T.True(!m.IsBroadcaster, "not broadcaster");
    }

    public static void Test_Irc_TagUnescape() {
        var p = Irc.Parse("@a=x\\sy\\:z\\\\w;b=\\r\\n :n!n@n PRIVMSG #c :hi: there");
        T.Eq("x y;z\\w", p.Tags["a"], "unescaped");
        T.Eq("\r\n", p.Tags["b"], "crlf");
        T.Eq("hi: there", p.Params[1], "trailing colon kept");
    }

    public static void Test_Irc_ParsesReconnectAndNotice() {
        var r = Irc.Parse(":tmi.twitch.tv RECONNECT");
        T.Eq("RECONNECT", r.Command, "reconnect");
        T.Eq(0, r.Params.Count, "no params");
        var n = Irc.Parse(":tmi.twitch.tv NOTICE * :Login authentication failed");
        T.Eq("NOTICE", n.Command, "notice");
        T.Eq("Login authentication failed", n.Params[1], "text");
        T.True(Irc.IsAuthFailure(n), "auth failure");
        T.True(Irc.IsAuthFailure(Irc.Parse(":tmi.twitch.tv NOTICE * :Improperly formatted auth")), "improper auth");
        T.True(!Irc.IsAuthFailure(Irc.Parse(":tmi.twitch.tv NOTICE #c :Slow mode")), "other notice");
        var ping = Irc.Parse("PING :tmi.twitch.tv");
        T.Eq("PING", ping.Command, "ping");
        T.Eq("tmi.twitch.tv", ping.Params[0], "ping arg");
    }

    public static void Test_Irc_BroadcasterBadge() {
        var m = Irc.ToChatMessage(Irc.Parse("@badges=broadcaster/1,subscriber/12;display-name=Streamer :s!s@s PRIVMSG #s :hello"));
        T.True(m.IsBroadcaster, "broadcaster");
        T.True(!m.IsMod, "not mod");
        var m2 = Irc.ToChatMessage(Irc.Parse("@badges=moderator/1 :x!x@x PRIVMSG #s :a"));
        T.True(m2.IsMod, "mod badge");
        T.Eq("x", m2.User, "falls back to prefix nick");
        T.True(Irc.ToChatMessage(Irc.Parse(":tmi.twitch.tv NOTICE * :x")) == null, "non-privmsg -> null");
    }

    public static void Test_Pacer_SpacingAndWindow() {
        var clock = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        var pacer = new SendPacer(delegate() { return clock; }, delegate(TimeSpan s) { clock = clock + s; });
        var times = new List<DateTime>();
        for (int i = 0; i < 25; i++) { pacer.WaitTurn(); times.Add(clock); }
        for (int i = 1; i < times.Count; i++)
            T.True((times[i] - times[i - 1]).TotalSeconds >= 1.1 - 1e-9, "gap " + i);
        for (int i = 0; i + 20 < times.Count; i++)
            T.True((times[i + 20] - times[i]).TotalSeconds >= 30 - 1e-9, "21 sends inside 30 s at " + i);
        // idle time resets: a send after a long pause is not delayed
        clock = clock.AddMinutes(5);
        var before = clock;
        pacer.WaitTurn();
        T.Eq(before, clock, "no wait after idle");
    }
}
