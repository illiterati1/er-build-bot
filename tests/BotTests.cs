// Tests for CommandGate and Bot with a fake chat and fake clock.
using System;
using System.Collections.Generic;
using System.Linq;

class FakeChat : IChat {
    public List<ChatMessage> Inbox = new List<ChatMessage>();
    public List<string> Sent = new List<string>();
    public int Connects;
    public int FailConnectsFrom = -1, FailConnectsCount;   // Connect #n (1-based) for n in [From, From+Count) throws
    public bool AuthFail;
    public bool ConnectAuthRejected;   // every Connect throws AuthRejectedException
    public string Reason = "";
    public string Name { get; set; }
    public int MaxMessage { get; set; }
    public FakeChat() { Name = "Fake"; MaxMessage = 500; }
    public Action<int> OnConnect;
    public Action OnReceive;
    public event Action Disconnected;
    public bool IsConnected { get; set; }
    public bool LastDisconnectWasAuthFailure { get { return AuthFail; } }
    public string LastDisconnectReason { get { return Reason; } }
    public void Connect() {
        Connects++;
        if (ConnectAuthRejected) throw new AuthRejectedException("rejected");
        if (FailConnectsFrom > 0 && Connects >= FailConnectsFrom && Connects < FailConnectsFrom + FailConnectsCount)
            throw new Exception("connect failed");
        IsConnected = true;
        if (OnConnect != null) OnConnect(Connects);
    }
    public ChatMessage Receive(int timeoutMs) {
        if (OnReceive != null) { var a = OnReceive; OnReceive = null; a(); }
        if (Inbox.Count == 0) return null;
        var m = Inbox[0]; Inbox.RemoveAt(0); return m;
    }
    public void Send(string text) { Sent.Add(text); }
    public void Drop() { IsConnected = false; if (Disconnected != null) Disconnected(); }
}

public static class BotTests {
    static readonly DateTime T0 = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

    static ChatMessage Msg(string text, bool mod = false, bool bc = false) {
        return new ChatMessage { Channel = "c", User = "viewer", Text = text, IsMod = mod, IsBroadcaster = bc };
    }
    static Build Valid() {
        var b = new Build();
        b.Stats = new[] { 20, 20, 20, 20, 20, 20, 20, 20 };
        b.Level = 81;
        return b;
    }
    static Bot MakeBot(Config c, FakeChat chat, Func<BuildResult> read, Func<DateTime> now, Action<int> sleep, Action refresh, Action<string> log = null) {
        return new Bot(c, chat, read, Names.LoadEmbedded(), now, sleep, refresh, log ?? delegate(string s) { });
    }
    static BuildResult NotRunning() { return new BuildResult { Status = ReadStatus.NotRunning }; }

    public static void Test_Gate_MatchesCommand() {
        var g = new CommandGate(new Config(), delegate() { return T0; });
        T.True(g.Allow(Msg("!build")), "plain");
        var g2 = new CommandGate(new Config { CooldownSeconds = 0 }, delegate() { return T0; });
        T.True(g2.Allow(Msg("!BUILD")), "upper");
        T.True(g2.Allow(Msg("  !build please  ")), "with args");
        T.True(!g2.Allow(Msg("!builds")), "!builds");
        T.True(!g2.Allow(Msg("x !build")), "x !build");
        T.True(!g2.Allow(Msg("hello")), "other");
    }

    public static void Test_Gate_ModsOnly() {
        var g = new CommandGate(new Config { ModsOnly = true, CooldownSeconds = 0 }, delegate() { return T0; });
        T.True(!g.Allow(Msg("!build")), "viewer");
        T.True(g.Allow(Msg("!build", true)), "mod");
        T.True(g.Allow(Msg("!build", false, true)), "broadcaster");
    }

    public static void Test_Gate_CooldownBoundary() {
        var now = T0;
        var g = new CommandGate(new Config(), delegate() { return now; });
        T.True(g.Allow(Msg("!build")), "t=0");
        now = T0.AddSeconds(10);
        T.True(!g.Allow(Msg("!build")), "t=10 ignored");
        T.True(!g.Allow(Msg("hello")), "other ignored");
        now = T0.AddSeconds(29.9);
        T.True(!g.Allow(Msg("!build")), "t=29.9 ignored (ignored commands don't reset)");
        now = T0.AddSeconds(30);
        T.True(g.Allow(Msg("!build")), "t=30 answered");
        now = T0.AddSeconds(59.9);
        T.True(!g.Allow(Msg("!build")), "cooldown from last answered");
    }

    public static void Test_Gate_YouTubeCooldownApplies() {
        var now = T0;
        var cfg = Config.Parse("cooldown=30\nyoutube_cooldown=120\n");
        var yt = new CommandGate(cfg.ForYouTube(), delegate() { return now; });
        var tw = new CommandGate(cfg, delegate() { return now; });
        T.True(yt.Allow(Msg("!build")) && tw.Allow(Msg("!build")), "first answered");
        now = T0.AddSeconds(60);
        T.True(!yt.Allow(Msg("!build")), "youtube still cooling at 60s");
        T.True(tw.Allow(Msg("!build")), "twitch uses cooldown (30s)");
        now = T0.AddSeconds(120);
        T.True(yt.Allow(Msg("!build")), "youtube answers at 120s");
    }

    public static void Test_Bot_SendsAllParts() {
        var chat = new FakeChat();
        var cfg = new Config(); cfg.Show = new List<string> { "level", "stats", "weapons", "armor", "talismans", "tears", "name", "ammo", "spells", "great_rune" };
        var b = Valid();
        var expected = Formatter.Format(b, Names.LoadEmbedded(), cfg);
        var bot = MakeBot(cfg, chat, delegate() { return new BuildResult { Status = ReadStatus.Ok, Build = b }; }, delegate() { return T0; }, delegate(int s) { }, null);
        chat.Inbox.Add(Msg("!build"));
        bot.RunOnce(0);
        T.True(expected.Count >= 1, "formatter produced messages");
        T.Eq(expected.Count, chat.Sent.Count, "sent count");
        for (int i = 0; i < expected.Count; i++) T.Eq(expected[i], chat.Sent[i], "part " + i);
    }

    public static void Test_Bot_StatusReplies() {
        var cases = new Dictionary<ReadStatus, string> {
            { ReadStatus.NotRunning, "Elden Ring isn't running right now." },
            { ReadStatus.NoCharacter, "No character loaded right now." },
            { ReadStatus.Unsupported, "This game version isn't supported yet \u2014 check for a bot update." } };
        foreach (var kv in cases) {
            var chat = new FakeChat();
            var st = kv.Key;
            var bot = MakeBot(new Config(), chat, delegate() { return new BuildResult { Status = st }; }, delegate() { return T0; }, delegate(int s) { }, null);
            chat.Inbox.Add(Msg("!build"));
            bot.RunOnce(0);
            T.Eq(1, chat.Sent.Count, st + " count");
            T.Eq(kv.Value, chat.Sent[0], st + " text");
        }
    }

    public static void Test_Bot_ReaderExceptionIsNotRunning() {
        var chat = new FakeChat();
        var logs = new List<string>();
        var bot = MakeBot(new Config(), chat, delegate() { throw new InvalidOperationException("boom detail"); },
            delegate() { return T0; }, delegate(int s) { }, null, delegate(string s) { logs.Add(s); });
        chat.Inbox.Add(Msg("!build"));
        bot.RunOnce(0);
        T.Eq("Elden Ring isn't running right now.", chat.Sent[0], "chat text");
        T.True(logs.Any(l => l.Contains("boom detail")), "console has full message");
        T.True(chat.Sent.All(s => !s.Contains("boom")), "chat has no detail");
    }

    public static void Test_Bot_ReconnectsOnDrop() {
        var chat = new FakeChat();
        var sleeps = new List<int>();
        var logs = new List<string>();
        Bot bot = null;
        bot = MakeBot(new Config(), chat, NotRunning, delegate() { return T0; }, delegate(int s) { sleeps.Add(s); }, null, delegate(string s) { logs.Add(s); });
        chat.Reason = "RECONNECT from server";
        chat.FailConnectsFrom = 2; chat.FailConnectsCount = 2;       // connects #2 and #3 fail
        chat.OnConnect = delegate(int n) { if (n == 4) bot.Stop(); };
        chat.OnReceive = delegate() { chat.Drop(); };
        bot.Run();
        T.Eq(4, chat.Connects, "connects");
        T.Eq("1,2,4", string.Join(",", sleeps.Select(s => s.ToString()).ToArray()), "backoff");
        T.True(logs.Any(l => l.Contains("RECONNECT from server")), "reason logged");
    }

    public static void Test_Bot_SplitsToChatMaxMessage() {
        var chat = new FakeChat { MaxMessage = 200 };
        var cfg = new Config(); cfg.Show = new List<string> { "level", "stats", "weapons", "armor", "talismans", "tears", "name", "ammo", "spells", "great_rune" };
        var b = Valid();
        b.Armor = new[] { 680000, 930100, 790200, 790300 };
        b.Talismans = new[] { 1231, 2081, 1250, 2160 };
        b.Tears = new[] { 11000, 11011 };
        var bot = MakeBot(cfg, chat, delegate() { return new BuildResult { Status = ReadStatus.Ok, Build = b }; }, delegate() { return T0; }, delegate(int s) { }, null);
        chat.Inbox.Add(Msg("!build"));
        bot.RunOnce(0);
        T.True(chat.Sent.Count >= 2, "split into several: " + chat.Sent.Count);
        T.True(chat.Sent.All(m => m.Length <= 200), "all <= 200");
    }

    public static void Test_Bot_DisconnectLogNamesPlatform() {
        var chat = new FakeChat { Name = "YouTube" };
        var logs = new List<string>();
        Bot bot = null;
        bot = MakeBot(new Config(), chat, NotRunning, delegate() { return T0; }, delegate(int s) { }, null, delegate(string s) { logs.Add(s); });
        chat.OnConnect = delegate(int n) { if (n == 2) bot.Stop(); };
        chat.OnReceive = delegate() { chat.Drop(); };
        bot.Run();
        T.True(logs.Any(l => l.Contains("Disconnected from YouTube")), "log names platform");
    }

    public static void Test_Bot_BackoffCapsAt60() {
        var chat = new FakeChat();
        var sleeps = new List<int>();
        Bot bot = null;
        bot = MakeBot(new Config(), chat, NotRunning, delegate() { return T0; }, delegate(int s) { sleeps.Add(s); }, null);
        chat.FailConnectsFrom = 2; chat.FailConnectsCount = 9;
        chat.OnConnect = delegate(int n) { if (n == 11) bot.Stop(); };
        chat.OnReceive = delegate() { chat.Drop(); };
        bot.Run();
        T.Eq("1,2,4,8,16,32,60,60,60,60", string.Join(",", sleeps.Select(s => s.ToString()).ToArray()), "capped");
    }

    public static void Test_Bot_AuthFailureRefreshesOnce() {
        var chat = new FakeChat();
        int refreshes = 0;
        Bot bot = null;
        bot = MakeBot(new Config(), chat, NotRunning, delegate() { return T0; },
            delegate(int s) { }, delegate() { refreshes++; throw new Exception("refresh failed"); });
        chat.AuthFail = true;
        chat.FailConnectsFrom = 2; chat.FailConnectsCount = 2;
        chat.OnConnect = delegate(int n) { if (n == 4) bot.Stop(); };
        chat.OnReceive = delegate() { chat.Drop(); };
        bot.Run();
        T.Eq(1, refreshes, "refresh once per drop even with failing connects; throwing refresh doesn't stop the loop");
        T.Eq(4, chat.Connects, "kept reconnecting");
    }

    public static void Test_Bot_ImmediateDropsBackOff() {
        var chat = new FakeChat();
        var sleeps = new List<int>();
        Bot bot = null;
        bot = MakeBot(new Config(), chat, NotRunning, delegate() { return T0; }, delegate(int s) { sleeps.Add(s); }, null);
        chat.OnConnect = delegate(int n) { if (n == 5) bot.Stop(); else chat.OnReceive = delegate() { chat.Drop(); }; };
        bot.Run();
        T.Eq("1,2,4,8", string.Join(",", sleeps.Select(s => s.ToString()).ToArray()), "backoff keeps growing");
    }

    public static void Test_Bot_StableConnectionResetsBackoff() {
        var chat = new FakeChat();
        var sleeps = new List<int>();
        var now = T0;
        Bot bot = null;
        bot = MakeBot(new Config(), chat, NotRunning, delegate() { return now; }, delegate(int s) { sleeps.Add(s); }, null);
        chat.OnConnect = delegate(int n) {
            if (n == 5) bot.Stop();
            else chat.OnReceive = delegate() { if (n == 3) now = now.AddSeconds(31); chat.Drop(); };
        };
        bot.Run();
        // drops after connects 1,2 immediate (1,2); connect 3 stable -> reset (1); connect 4 immediate (2)
        T.Eq("1,2,1,2", string.Join(",", sleeps.Select(s => s.ToString()).ToArray()), "reset after stable");
    }

    public static void Test_Bot_RepeatedAuthFailureRefreshesOnlyOnce() {
        var chat = new FakeChat();
        int refreshes = 0;
        Bot bot = null;
        bot = MakeBot(new Config(), chat, NotRunning, delegate() { return T0; }, delegate(int s) { }, delegate() { refreshes++; });
        chat.AuthFail = true;
        chat.OnConnect = delegate(int n) { if (n == 5) bot.Stop(); else chat.OnReceive = delegate() { chat.Drop(); }; };
        bot.Run();
        T.Eq(1, refreshes, "one refresh per failure streak");
    }

    public static void Test_Bot_GivesUpAfterRepeatedAuthFailures() {
        var chat = new FakeChat();
        var logs = new List<string>();
        int refreshes = 0;
        var bot = MakeBot(new Config(), chat, NotRunning, delegate() { return T0; }, delegate(int s) { }, delegate() { refreshes++; },
            delegate(string s) { logs.Add(s); });
        chat.AuthFail = true;
        chat.OnConnect = delegate(int n) { if (n > 50) bot.Stop(); chat.OnReceive = delegate() { chat.Drop(); }; };
        bot.Run();
        T.Eq(Bot.MaxAuthFailures, chat.Connects, "stops retrying");
        T.True(bot.GaveUp, "GaveUp set");
        T.Eq(1, refreshes, "one refresh");
        T.True(logs.Any(l => l.Contains("Delete token.json")), "tells the user what to do");
    }

    public static void Test_Bot_GivesUpWhenConnectKeepsRejectingLogin() {
        var chat = new FakeChat { Name = "YouTube", ConnectAuthRejected = true };
        var logs = new List<string>();
        var bot = new Bot(new Config(), chat, NotRunning, Names.LoadEmbedded(), delegate() { return T0; }, delegate(int s) { },
            null, delegate(string s) { logs.Add(s); if (logs.Count > 100) throw new Exception("never gave up"); }, "youtube_token.json");
        bot.Run();
        T.Eq(Bot.MaxAuthFailures, chat.Connects, "stops retrying");
        T.True(bot.GaveUp, "GaveUp set");
        T.True(logs.Any(l => l.Contains("YouTube keeps rejecting the login. Delete youtube_token.json")), "tells the user what to do");
    }

    public static void Test_Bot_FormatterExceptionGivesShortReply() {
        var chat = new FakeChat();
        var logs = new List<string>();
        var bad = new Build(); bad.Stats = null;
        var bot = MakeBot(new Config(), chat, delegate() { return new BuildResult { Status = ReadStatus.Ok, Build = bad }; },
            delegate() { return T0; }, delegate(int s) { }, null, delegate(string s) { logs.Add(s); });
        chat.Inbox.Add(Msg("!build"));
        bot.RunOnce(0);
        T.Eq(1, chat.Sent.Count, "one reply");
        T.Eq("Couldn't read the build right now.", chat.Sent[0], "text");
        T.True(logs.Any(l => l.StartsWith("Formatter failed")), "logged");
    }

    public static void Test_Bot_GiveUpNamesTokenFile() {
        var chat = new FakeChat();
        var logs = new List<string>();
        var bot = new Bot(new Config(), chat, NotRunning, Names.LoadEmbedded(), delegate() { return T0; }, delegate(int s) { }, null,
            delegate(string s) { logs.Add(s); }, "youtube_token.json");
        chat.AuthFail = true;
        chat.OnConnect = delegate(int n) { if (n > 50) bot.Stop(); chat.OnReceive = delegate() { chat.Drop(); }; };
        bot.Run();
        T.True(logs.Any(l => l.Contains("Delete youtube_token.json and restart")), "names the YouTube token file");
        T.True(!logs.Any(l => l.Contains("Delete token.json")), "not the Twitch one");
    }
}
