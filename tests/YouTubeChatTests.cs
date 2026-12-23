// Tests for YouTubeChat with FakeHttp and a fake clock (every sleep advances it).
using System;
using System.Collections.Generic;
using System.Linq;

public static class YouTubeChatTests {
    const string Bc = "https://www.googleapis.com/youtube/v3/liveBroadcasts?part=snippet&broadcastStatus=active&broadcastType=all";
    const string Post = "https://www.googleapis.com/youtube/v3/liveChat/messages?part=snippet";
    static readonly DateTime T0 = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
    const string QuotaLine = "YouTube's daily API quota is used up; it resets at midnight Pacific time. Checking again in 15 minutes.";

    class Rig {
        public FakeHttp Http = new FakeHttp();
        public DateTime Now = T0;
        public List<int> Sleeps = new List<int>();
        public List<string> Logs = new List<string>();
        public int Refreshes;
        public string NotReady = null;   // reason the game gate gives, null = ready
        public int ReadyCalls;
        public string Access = "ACCESS-YT";
        public YouTubeChat Chat;
        public bool Dropped;
        public Rig(int pollSeconds = 15) {
            Chat = new YouTubeChat(Http,
                delegate() { return new Token { AccessToken = Access }; },
                delegate() { Refreshes++; },
                delegate() { ReadyCalls++; return NotReady; },
                pollSeconds,
                delegate(string s) { Logs.Add(s); },
                delegate(int n) { Sleeps.Add(n); Now = Now.AddSeconds(n); },
                delegate() { return Now; });
            Chat.Disconnected += delegate() { Dropped = true; };
        }
        public int ChatCalls { get { return Http.Calls.Count(c => c.StartsWith(PollPrefix)); } }
        // Receive until a message arrives or the fake clock passes `seconds`.
        public ChatMessage ReceiveFor(int seconds) {
            var end = Now.AddSeconds(seconds);
            while (Now < end && !Dropped) {
                var m = Chat.Receive(1000);
                if (m != null) return m;
            }
            return null;
        }
    }

    const string PollPrefix = "https://www.googleapis.com/youtube/v3/liveChat/messages?liveChatId=";
    static string Poll(string chatId, string page) {
        return PollPrefix + Uri.EscapeDataString(chatId) + "&part=snippet,authorDetails&maxResults=200"
            + (page == null ? "" : "&pageToken=" + Uri.EscapeDataString(page));
    }

    static string Live(string chatId, string title) {
        return "{\"items\":[{\"id\":\"b0\",\"snippet\":{\"title\":\"old\"}},{\"id\":\"b1\",\"snippet\":{\"title\":\"" + title + "\",\"liveChatId\":\"" + chatId + "\"}}]}";
    }
    const string NoneLive = "{\"items\":[]}";

    static string Item(string type, string text, string user, bool owner = false, bool mod = false) {
        return "{\"snippet\":{\"type\":\"" + type + "\",\"textMessageDetails\":{\"messageText\":\"" + text + "\"}},"
            + "\"authorDetails\":{\"displayName\":\"" + user + "\",\"isChatOwner\":" + (owner ? "true" : "false")
            + ",\"isChatModerator\":" + (mod ? "true" : "false") + "}}";
    }
    static string Text(string text, string user = "viewer", bool owner = false, bool mod = false) {
        return Item("textMessageEvent", text, user, owner, mod);
    }
    static string Page(string next, int intervalMs, params string[] items) {
        return "{\"nextPageToken\":\"" + next + "\",\"pollingIntervalMillis\":" + intervalMs + ",\"items\":[" + string.Join(",", items) + "]}";
    }
    static string Err(int code, string reason) {
        return "{\"error\":{\"code\":" + code + ",\"errors\":[{\"reason\":\"" + reason + "\"}],\"message\":\"m\"}}";
    }

    // Broadcast live with chat "CH 1" (needs escaping), primed with page p1.
    static Rig Attached(int pollSeconds = 15, params string[] backlog) {
        var r = new Rig(pollSeconds);
        r.Http.On(Bc, 200, Live("CH 1", "My stream"));
        r.Http.On(Poll("CH 1", null), 200, Page("p1", 1000, backlog));
        return r;
    }

    public static void Test_YT_NameAndMax() {
        var r = new Rig();
        T.Eq("YouTube", r.Chat.Name, "name");
        T.Eq(200, r.Chat.MaxMessage, "max");
    }

    public static void Test_YT_WaitsThenAttaches() {
        var r = new Rig();
        r.Http.On(Bc, 200, NoneLive);
        r.Http.On(Bc, 200, "{}");
        r.Http.On(Bc, 200, Live("CH 1", "My stream"));
        r.Http.On(Poll("CH 1", null), 200, Page("p1", 1000));
        r.Chat.Connect();
        T.True(r.Chat.IsConnected, "connected");
        T.Eq(1, r.Logs.Count(l => l == "Waiting for you to go live on YouTube\u2026"), "waiting once");
        T.Eq("60,60", string.Join(",", r.Sleeps), "sleeps");
        T.True(r.Logs.Contains("Attached to YouTube chat: My stream"), "attached log");
        T.Eq(3, r.Http.Count(Bc), "broadcast calls");
        T.Eq("ACCESS-YT", r.Http.Bearers[0], "bearer");
        T.Eq("GET", r.Http.Methods[0], "method");
    }

    public static void Test_YT_IgnoresBacklog() {
        var r = Attached(15, Text("!build", "early"));
        r.Http.On(Poll("CH 1", "p1"), 200, Page("p2", 1000, Text("!build", "late")));
        r.Chat.Connect();
        var m = r.ReceiveFor(30);
        T.True(m != null, "got message");
        T.Eq("late", m.User, "only the second poll");
        T.Eq("!build", m.Text, "text");
        T.True(r.ReceiveFor(1) == null, "nothing else");
    }

    public static void Test_YT_MapsFlags() {
        var r = Attached();
        r.Http.On(Poll("CH 1", "p1"), 200, Page("p2", 1000,
            Text("a", "Owner", true, false),
            Item("superChatEvent", "x", "Rich"),
            Text("b", "Mod", false, true),
            Item("chatEndedEvent", "", "sys"),
            Text("c", "Pleb")));
        r.Chat.Connect();
        var a = r.ReceiveFor(30); var b = r.Chat.Receive(1000); var c = r.Chat.Receive(1000);
        T.Eq("Owner", a.User, "owner user"); T.True(a.IsBroadcaster && !a.IsMod, "owner flags");
        T.Eq("Mod", b.User, "mod user"); T.True(!b.IsBroadcaster && b.IsMod, "mod flags");
        T.Eq("Pleb", c.User, "pleb user"); T.True(!c.IsBroadcaster && !c.IsMod, "pleb flags");
        T.Eq("c", c.Text, "pleb text");
        T.Eq(2, r.ChatCalls, "no extra poll while queue non-empty");
    }

    public static void Test_YT_PollInterval() {
        foreach (var ms in new[] { 5000, 20000 }) {
            int want = ms == 5000 ? 15 : 20;
            var r = new Rig(15);
            r.Http.On(Bc, 200, Live("CH 1", "s"));
            r.Http.On(Poll("CH 1", null), 200, Page("p1", ms));
            r.Http.On(Poll("CH 1", "p1"), 200, Page("p2", ms));
            r.Http.On(Poll("CH 1", "p2"), 200, Page("p3", ms));
            r.Chat.Connect();
            var start = r.Now;
            while (r.ChatCalls < 2) r.Chat.Receive(1000);
            T.Eq((double)want, (r.Now - start).TotalSeconds, "first wait " + ms);
            var second = r.Now;
            while (r.ChatCalls < 3) r.Chat.Receive(1000);
            T.Eq((double)want, (r.Now - second).TotalSeconds, "second wait " + ms);
            T.True(r.Sleeps.All(s => s <= 1), "short sleeps");
        }
    }

    public static void Test_YT_StreamEndDropsAndReattaches() {
        var r = Attached();
        r.Http.On(Poll("CH 1", "p1"), 200, "{\"offlineAt\":\"2026-12-19T13:00:00Z\",\"nextPageToken\":\"p2\",\"items\":[]}");
        r.Http.On(Bc, 200, NoneLive);
        r.Http.On(Bc, 200, Live("CH2", "New stream"));
        r.Http.On(Poll("CH2", null), 200, Page("q1", 1000));
        r.Http.On(Poll("CH2", "q1"), 200, Page("q2", 1000, Text("!build")));
        r.Chat.Connect();
        T.True(r.ReceiveFor(30) == null, "no message");
        T.True(r.Dropped, "dropped");
        T.True(!r.Chat.IsConnected, "not connected");
        T.Eq("stream ended", r.Chat.LastDisconnectReason, "reason");
        T.True(!r.Chat.LastDisconnectWasAuthFailure, "not auth");
        int calls = r.Http.Calls.Count;
        T.True(r.Chat.Receive(1000) == null, "null after drop");
        T.Eq(calls, r.Http.Calls.Count, "no http after drop");
        r.Dropped = false;
        r.Chat.Connect();
        T.Eq(3, r.Http.Count(Bc), "broadcasts queried again");
        T.True(r.Logs.Contains("Attached to YouTube chat: New stream"), "attached new");
        var m = r.ReceiveFor(30);
        T.True(m != null && m.Text == "!build", "message from new chat");
    }

    public static void Test_YT_ChatEndedReasonsDrop() {
        foreach (var e in new[] { "403 liveChatEnded", "403 liveChatDisabled", "404 liveChatNotFound" }) {
            var parts = e.Split(' ');
            var r = Attached();
            r.Http.On(Poll("CH 1", "p1"), int.Parse(parts[0]), Err(int.Parse(parts[0]), parts[1]));
            r.Chat.Connect();
            r.ReceiveFor(30);
            T.True(r.Dropped, "dropped " + e);
            T.Eq("stream ended", r.Chat.LastDisconnectReason, "reason " + e);
        }
    }

    public static void Test_YT_QuotaWaits() {
        var r = new Rig();
        r.Http.On(Bc, 403, Err(403, "quotaExceeded"));
        r.Http.On(Bc, 403, Err(403, "dailyLimitExceeded"));
        r.Http.On(Bc, 200, Live("CH 1", "s"));
        r.Http.On(Poll("CH 1", null), 200, Page("p1", 1000));
        r.Chat.Connect();
        T.True(r.Chat.IsConnected, "attached");
        T.Eq(1, r.Logs.Count(l => l == QuotaLine), "quota line once");
        T.Eq("900,900", string.Join(",", r.Sleeps), "sleeps");
    }

    public static void Test_YT_QuotaOnPollDrops() {
        var r = Attached();
        r.Http.On(Poll("CH 1", "p1"), 403, Err(403, "quotaExceeded"));
        r.Chat.Connect();
        r.ReceiveFor(30);
        T.True(r.Dropped, "dropped");
        T.Eq("daily quota used up", r.Chat.LastDisconnectReason, "reason");
    }

    public static void Test_YT_RateLimitDoublesInterval() {
        var r = Attached(10);
        r.Http.On(Poll("CH 1", "p1"), 403, Err(403, "rateLimitExceeded"));
        r.Http.On(Poll("CH 1", "p1"), 200, Page("p2", 1000));
        r.Http.On(Poll("CH 1", "p2"), 200, Page("p3", 1000));
        r.Chat.Connect();
        var t = r.Now;
        while (r.ChatCalls < 2) r.Chat.Receive(1000);
        T.Eq(10.0, (r.Now - t).TotalSeconds, "first wait");
        t = r.Now;
        while (r.ChatCalls < 3) r.Chat.Receive(1000);
        T.Eq(20.0, (r.Now - t).TotalSeconds, "after rate limit");
        t = r.Now;
        while (r.ChatCalls < 4) r.Chat.Receive(1000);
        T.Eq(20.0, (r.Now - t).TotalSeconds, "stays doubled");
        T.True(!r.Dropped, "no drop");
    }

    public static void Test_YT_RateLimitCapped() {
        var r = Attached(10);
        for (int i = 0; i < 8; i++) r.Http.On(Poll("CH 1", "p1"), 403, Err(403, "rateLimitExceeded"));
        r.Chat.Connect();
        var gaps = new List<double>();
        var t = r.Now;
        for (int n = 2; n <= 9; n++) {
            while (r.ChatCalls < n) r.Chat.Receive(1000);
            gaps.Add((r.Now - t).TotalSeconds); t = r.Now;
        }
        T.Eq("10,20,40,80,120,120,120,120", string.Join(",", gaps), "gaps");
        T.True(!r.Dropped, "no drop");
    }

    public static void Test_YT_ErrorStreakDrops() {
        var r = Attached();
        for (int i = 0; i < 4; i++) r.Http.On(Poll("CH 1", "p1"), 500, Err(500, "backendError"));
        r.Http.On(Poll("CH 1", "p1"), 200, Page("p2", 1000));
        for (int i = 0; i < 5; i++) r.Http.On(Poll("CH 1", "p2"), 500, Err(500, "backendError"));
        r.Chat.Connect();
        while (r.ChatCalls < 6) r.Chat.Receive(1000);
        T.True(!r.Dropped, "4 errors then success: no drop");
        r.ReceiveFor(200);
        T.True(r.Dropped, "5 in a row drop");
        T.Eq(11, r.ChatCalls, "calls");
        T.Eq("HTTP 500 backendError 5 times in a row", r.Chat.LastDisconnectReason, "reason");
    }

    static string[] Full(string text) {
        var a = new string[200];
        for (int i = 0; i < 200; i++) a[i] = Text(text, "backlog" + i);
        return a;
    }

    public static void Test_YT_PrimingSkipsFullPages() {
        var r = new Rig();
        r.Http.On(Bc, 200, Live("CH 1", "s"));
        r.Http.On(Poll("CH 1", null), 200, Page("p1", 1000, Full("!build")));
        r.Http.On(Poll("CH 1", "p1"), 200, Page("p2", 1000, Text("!build", "backlog-last")));
        r.Http.On(Poll("CH 1", "p2"), 200, Page("p3", 1000, Text("!build", "live")));
        r.Chat.Connect();
        T.Eq(2, r.ChatCalls, "two priming pages in Connect");
        T.Eq(0, r.Sleeps.Count, "no sleep between priming pages");
        var m = r.ReceiveFor(30);
        T.True(m != null && m.User == "live", "only the live message");
    }

    public static void Test_YT_PrimingMaxFivePages() {
        var r = new Rig();
        r.Http.On(Bc, 200, Live("CH 1", "s"));
        r.Http.On(Poll("CH 1", null), 200, Page("p1", 1000, Full("x")));
        for (int i = 1; i < 6; i++) r.Http.On(Poll("CH 1", "p" + i), 200, Page("p" + (i + 1), 1000, Full("x")));
        r.Chat.Connect();
        T.Eq(5, r.ChatCalls, "stops at 5 pages");
    }

    public static void Test_YT_PrimingAfterPauseSkipsFullPages() {
        var r = Attached();
        r.Http.On(Poll("CH 1", "p1"), 200, Page("p2", 1000, Full("!build")));
        r.Http.On(Poll("CH 1", "p2"), 200, Page("p3", 1000, Text("!build", "backlog-last")));
        r.Http.On(Poll("CH 1", "p3"), 200, Page("p4", 1000, Text("!build", "live")));
        r.Chat.Connect();
        r.NotReady = "no character loaded";
        r.ReceiveFor(30);
        r.NotReady = null;
        while (r.ChatCalls < 2) T.True(r.Chat.Receive(1000) == null, "first priming page");
        var t = r.Now;
        while (r.ChatCalls < 3) T.True(r.Chat.Receive(1000) == null, "second priming page");
        T.Eq(0.0, (r.Now - t).TotalSeconds, "second page right away");
        var m = r.ReceiveFor(30);
        T.True(m != null && m.User == "live", "only the live message");
    }

    public static void Test_YT_ReceiveWhenDisconnectedSleeps() {
        var r = new Rig();
        T.True(r.Chat.Receive(1000) == null, "null");
        T.Eq("1", string.Join(",", r.Sleeps), "slept the timeout");
        T.Eq(0, r.Http.Calls.Count, "no http");
    }

    public static void Test_YT_NetworkErrorDrops() {
        var r = Attached();
        r.Http.On(Poll("CH 1", "p1"), -1, "");
        r.Chat.Connect();
        r.ReceiveFor(30);
        T.True(r.Dropped, "dropped");
        T.True(r.Chat.LastDisconnectReason.StartsWith("network: "), "reason: " + r.Chat.LastDisconnectReason);
    }

    public static void Test_YT_OtherConnectErrorThrows() {
        var r = new Rig();
        r.Http.On(Bc, 500, Err(500, "backendError"));
        string msg = "";
        try { r.Chat.Connect(); } catch (Exception e) { msg = e.Message; }
        T.True(msg.Contains("HTTP 500 backendError"), "message: " + msg);
    }

    public static void Test_YT_401IsAuthFailure() {
        var r = Attached();
        r.Http.On(Poll("CH 1", "p1"), 401, Err(401, "authError"));
        r.Chat.Connect();
        r.ReceiveFor(30);
        T.True(r.Dropped, "dropped");
        T.True(r.Chat.LastDisconnectWasAuthFailure, "auth failure");
        T.Eq("auth failed", r.Chat.LastDisconnectReason, "reason");

        var r2 = new Rig();
        r2.Http.On(Bc, 401, Err(401, "authError"));
        r2.Http.On(Bc, 200, Live("CH 1", "s"));
        r2.Http.On(Poll("CH 1", null), 200, Page("p1", 1000));
        r2.Access = "OLD";
        r2.Chat.Connect();
        T.Eq(1, r2.Refreshes, "refreshed once");
        T.True(r2.Chat.IsConnected, "attached");

        var r3 = new Rig();
        r3.Http.On(Bc, 401, Err(401, "authError"));
        r3.Http.On(Bc, 401, Err(401, "authError"));
        string msg = "";
        try { r3.Chat.Connect(); } catch (Exception e) { msg = e.Message; }
        T.True(msg.Contains("YouTube rejected the login"), "second 401: " + msg);
        bool typed = false;
        try { RejectingRig().Chat.Connect(); } catch (AuthRejectedException) { typed = true; }
        T.True(typed, "AuthRejectedException");
        T.Eq(1, r3.Refreshes, "refreshed once only");
    }

    static Rig RejectingRig() {
        var r = new Rig();
        r.Http.On(Bc, 401, Err(401, "authError"));
        r.Http.On(Bc, 401, Err(401, "authError"));
        return r;
    }

    public static void Test_YT_Send401RefreshesAndRetries() {
        var r = Attached();
        r.Http.On(Post, 401, Err(401, "authError"));
        r.Http.On(Post, 200, "{}");
        r.Chat.Connect();
        r.Chat.Send("hi");
        T.Eq(1, r.Refreshes, "refreshed");
        T.Eq(2, r.Http.Count(Post), "retried once");

        var r2 = Attached();
        r2.Http.On(Post, 401, Err(401, "authError"));
        r2.Http.On(Post, 401, Err(401, "authError"));
        r2.Chat.Connect();
        string msg = "";
        try { r2.Chat.Send("hi"); } catch (System.IO.IOException e) { msg = e.Message; }
        T.True(msg.Contains("401"), "second 401 throws: " + msg);
        T.Eq(2, r2.Http.Count(Post), "no third try");
    }

    public static void Test_YT_SendBody() {
        var r = Attached();
        r.Http.On(Post, 200, "{}");
        r.Http.On(Post, 200, "{}");
        r.Chat.Connect();
        r.Access = "ACCESS-2";
        r.Chat.Send("hello\r\nthere");
        r.Chat.Send(new string('x', 250));
        int i = r.Http.Calls.IndexOf(Post);
        T.Eq("POST", r.Http.Methods[i], "method");
        T.Eq("ACCESS-2", r.Http.Bearers[i], "bearer from token func");
        var d = Json.Parse(r.Http.Bodies[i]);
        var sn = Json.Obj(d, "snippet");
        T.Eq("CH 1", Json.Str(sn, "liveChatId"), "chat id");
        T.Eq("textMessageEvent", Json.Str(sn, "type"), "type");
        T.Eq("hellothere", Json.Str(Json.Obj(sn, "textMessageDetails"), "messageText"), "text");
        var t2 = Json.Str(Json.Obj(Json.Obj(Json.Parse(r.Http.Bodies[i + 1]), "snippet"), "textMessageDetails"), "messageText");
        T.Eq(200, t2.Length, "truncated");
        T.True(r.Sleeps.Sum() >= 1, "paced");
    }

    public static void Test_YT_SendErrorThrows() {
        var r = Attached();
        r.Http.On(Post, 403, Err(403, "forbidden"));
        r.Chat.Connect();
        string msg = "";
        try { r.Chat.Send("hi"); } catch (System.IO.IOException e) { msg = e.Message; }
        T.True(msg.Contains("403") && msg.Contains("forbidden"), "message: " + msg);
    }

    public static void Test_YT_GameGate() {
        var r = Attached();
        r.Http.On(Poll("CH 1", "p1"), 200, Page("p2", 1000, Text("!build", "paused")));
        r.Http.On(Poll("CH 1", "p2"), 200, Page("p3", 1000, Text("!build", "live")));
        r.Chat.Connect();
        int after = r.ChatCalls;
        r.NotReady = "no character loaded";
        int receives = 0;
        var end = r.Now.AddSeconds(60);
        while (r.Now < end) { T.True(r.Chat.Receive(1000) == null, "null while paused"); receives++; }
        T.Eq(after, r.ChatCalls, "no chat http while paused");
        T.Eq(1, r.Logs.Count(l => l == "Pausing YouTube chat reads: no character loaded"), "pause line once");
        T.True(r.ReadyCalls < receives / 2, "gameReady not called every Receive: " + r.ReadyCalls + "/" + receives);
        r.NotReady = "eldenring.exe not running";
        end = r.Now.AddSeconds(60);
        while (r.Now < end) r.Chat.Receive(1000);
        T.Eq(1, r.Logs.Count(l => l == "Pausing YouTube chat reads: eldenring.exe not running"), "new reason logged once");
        r.NotReady = null;
        var m = r.ReceiveFor(60);
        T.True(m != null, "got message");
        T.Eq("live", m.User, "paused-time message skipped");
        T.Eq(1, r.Logs.Count(l => l == YouTubeChat.MsgResumed), "resume line once");
    }

    public static void Test_YT_BotEndToEnd() {
        var r = Attached();
        r.Http.On(Poll("CH 1", "p1"), 200, Page("p2", 1000, Text("!build")));
        for (int i = 0; i < 10; i++) r.Http.On(Post, 200, "{}");
        var b = new Build();
        b.Stats = new[] { 20, 20, 20, 20, 20, 20, 20, 20 };
        b.Level = 81;
        Bot bot = null;
        int sleeps = 0;   // safety stop if the bot never answers
        // The chat sleeps through the rig; the Bot shares the rig's clock.
        bot = new Bot(new Config(), r.Chat, delegate() { return new BuildResult { Status = ReadStatus.Ok, Build = b }; },
            Names.LoadEmbedded(), delegate() { return r.Now; }, delegate(int s) { if (++sleeps > 50) bot.Stop(); r.Now = r.Now.AddSeconds(s); },
            null, delegate(string s) { if (s.Contains(" messages")) bot.Stop(); });
        r.Http.On(Poll("CH 1", "p2"), 200, Page("p3", 1000));
        bot.Run();
        int posts = r.Http.Methods.Count(m => m == "POST");
        T.True(posts >= 1, "sent: " + posts);
        for (int i = 0; i < r.Http.Methods.Count; i++)
            if (r.Http.Methods[i] == "POST") {
                var text = Json.Str(Json.Obj(Json.Obj(Json.Parse(r.Http.Bodies[i]), "snippet"), "textMessageDetails"), "messageText");
                T.True(text.Length <= 200 && text.Length > 0, "len " + text.Length);
            }
        T.True(sleeps <= 50, "answered without the safety stop");
    }
}
