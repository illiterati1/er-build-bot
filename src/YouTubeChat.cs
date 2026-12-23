// YouTube Live chat over the Data API: find the active broadcast, poll its chat, post replies.
// Synchronous on the Bot's thread (no reader thread); all waiting goes through the injected clock.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;

public class YouTubeChat : IChat {
    public string Name { get { return "YouTube"; } }
    public int MaxMessage { get { return 200; } }

    const string BroadcastsUrl = "https://www.googleapis.com/youtube/v3/liveBroadcasts?part=snippet&broadcastStatus=active&broadcastType=all";
    const string MessagesUrl = "https://www.googleapis.com/youtube/v3/liveChat/messages";
    const string PostUrl = MessagesUrl + "?part=snippet";
    public const string MsgWaiting = "Waiting for you to go live on YouTube\u2026";
    public const string MsgQuota = "YouTube's daily API quota is used up; it resets at midnight Pacific time. Checking again in 15 minutes.";
    public const string MsgPausedPrefix = "Pausing YouTube chat reads: ";
    public const string MsgResumed = "Resuming YouTube chat reads.";
    const int WaitLiveSeconds = 60;
    const int QuotaWaitSeconds = 900;
    const double MaxIntervalSeconds = 120;   // cap for rateLimitExceeded doubling
    const int MaxErrorStreak = 5;            // non-2xx polls in a row before dropping
    const int PageSize = 200;                // maxResults; a full page means more backlog may follow
    const int MaxPrimePages = 5;

    readonly IHttp http;
    readonly Func<Token> token;
    readonly Action forceRefresh;
    readonly Func<string> gameReady;   // null when ready, else why chat reads are paused
    readonly int pollSeconds;
    readonly Action<string> log;
    readonly Action<int> sleepSeconds;
    readonly Func<DateTime> now;
    readonly SendPacer pacer;

    readonly Queue<ChatMessage> inbox = new Queue<ChatMessage>();
    string chatId = "";
    string pageToken = "";
    DateTime nextPollAt;
    double intervalSeconds;   // pollSeconds, doubled on each rateLimitExceeded for this chat
    string pausedReason;      // why reads are paused (last logged), null when reading
    bool primeDue;            // next poll is a priming poll (after a pause, or more backlog pages)
    bool connected;
    int errorStreak;          // unexpected non-2xx polls in a row
    int primePages;           // pages skipped so far in the current priming

    public event Action Disconnected;
    bool lastAuthFail;
    public bool LastDisconnectWasAuthFailure { get { return lastAuthFail; } }
    string lastReason = "";
    public string LastDisconnectReason { get { return lastReason; } }
    public bool IsConnected { get { return connected; } }

    // pollSeconds: shortest gap between chat polls (YouTube's pollingIntervalMillis wins if longer).
    public YouTubeChat(IHttp http, Func<Token> token, Action forceRefresh, Func<string> gameReady, int pollSeconds,
                       Action<string> log, Action<int> sleepSeconds, Func<DateTime> now) {
        this.http = http; this.token = token; this.forceRefresh = forceRefresh; this.gameReady = gameReady;
        this.pollSeconds = Math.Max(1, pollSeconds); this.log = log; this.sleepSeconds = sleepSeconds; this.now = now;
        pacer = new SendPacer(now, delegate(TimeSpan t) { sleepSeconds(Math.Max(1, (int)Math.Ceiling(t.TotalSeconds))); });
    }

    // Blocks until a broadcast is live, then attaches to its chat and primes past the backlog.
    // Network errors and unexpected statuses throw (Bot logs them and retries with backoff).
    public void Connect() {
        connected = false;
        inbox.Clear();
        chatId = ""; pageToken = ""; pausedReason = null; primeDue = false;
        intervalSeconds = pollSeconds;
        errorStreak = 0; primePages = 0;
        lastAuthFail = false;
        bool refreshed = false, saidWaiting = false, saidQuota = false;
        while (true) {
            int status;
            string body = Call("GET", BroadcastsUrl, null, out status);
            var d = Json.Parse(body);
            string reason = Reason(d);
            if (status == 401) {
                if (refreshed) throw new AuthRejectedException("YouTube rejected the login");
                refreshed = true;
                forceRefresh();
                continue;
            }
            refreshed = false;
            if (IsQuota(reason)) {
                if (!saidQuota) log(MsgQuota);
                saidQuota = true;
                sleepSeconds(QuotaWaitSeconds);
                continue;
            }
            if (!Ok(status)) throw new IOException("YouTube: HTTP " + status + " " + reason);
            string id = "", title = "";
            foreach (var o in Json.Arr(d, "items")) {
                var item = o as Dictionary<string, object>;
                if (item == null) continue;
                var sn = Json.Obj(item, "snippet");
                if (Json.Str(sn, "liveChatId") == "") continue;
                id = Json.Str(sn, "liveChatId"); title = Json.Str(sn, "title");
                break;
            }
            if (id == "") {
                if (!saidWaiting) log(MsgWaiting);
                saidWaiting = true;
                sleepSeconds(WaitLiveSeconds);
                continue;
            }
            chatId = id;
            log("Attached to YouTube chat: " + title);
            break;
        }
        // Priming poll: keep the page token, drop the backlog.
        while (true) {
            int status;
            var d = Json.Parse(Call("GET", PollUrl(), null, out status));
            string reason = Reason(d);
            if (status == 401) {
                if (refreshed) throw new AuthRejectedException("YouTube rejected the login");
                refreshed = true;
                forceRefresh();
                continue;
            }
            if (IsQuota(reason)) {
                if (!saidQuota) log(MsgQuota);
                saidQuota = true;
                sleepSeconds(QuotaWaitSeconds);
                continue;
            }
            if (IsChatEnded(reason) || d.ContainsKey("offlineAt"))
                throw new IOException("YouTube chat ended while attaching");
            if (!Ok(status)) throw new IOException("YouTube: HTTP " + status + " " + reason);
            // Keep skipping while pages come back full, so the whole backlog is dropped.
            if (Advance(d).Length >= PageSize && ++primePages < MaxPrimePages) continue;
            break;
        }
        primePages = 0;
        connected = true;
    }

    public ChatMessage Receive(int timeoutMs) {
        if (inbox.Count > 0) return inbox.Dequeue();
        if (!connected) { SleepMs(timeoutMs); return null; }
        var t = now();
        if (t < nextPollAt) {
            SleepMs(Math.Min(timeoutMs, (nextPollAt - t).TotalMilliseconds));
            return null;
        }
        string notReady = gameReady();
        if (notReady != null) {
            if (notReady != pausedReason) log(MsgPausedPrefix + notReady);
            pausedReason = notReady;
            primeDue = true;
            nextPollAt = t.AddSeconds(intervalSeconds);
            SleepMs(timeoutMs);
            return null;
        }
        if (pausedReason != null) log(MsgResumed);
        pausedReason = null;
        bool priming = primeDue;
        primeDue = false;
        int status;
        Dictionary<string, object> d;
        try {
            d = Json.Parse(Call("GET", PollUrl(), null, out status));
        } catch (IOException e) {
            Drop(false, "network: " + e.Message);
            return null;
        } catch (WebException e) {
            Drop(false, "network: " + e.Status);
            return null;
        } catch (InvalidOperationException e) {   // token func failed (e.g. sign-in): token-free message
            Drop(false, "sign-in: " + e.Message);
            return null;
        } catch (TimeoutException e) {
            Drop(false, "sign-in: " + e.Message);
            return null;
        }
        string reason = Reason(d);
        if (d.ContainsKey("offlineAt") || IsChatEnded(reason)) { Drop(false, "stream ended"); return null; }
        if (status == 401) { Drop(true, "auth failed"); return null; }
        if (IsQuota(reason)) { Drop(false, "daily quota used up"); return null; }
        if (reason == "rateLimitExceeded") {
            intervalSeconds = Math.Max(intervalSeconds, Math.Min(MaxIntervalSeconds, intervalSeconds * 2));
            nextPollAt = now().AddSeconds(intervalSeconds);
            if (priming) primeDue = true;   // still owe a priming poll
            return null;
        }
        if (!Ok(status)) {
            if (++errorStreak >= MaxErrorStreak) {
                Drop(false, "HTTP " + status + " " + reason + " " + MaxErrorStreak + " times in a row");
                return null;
            }
            log("YouTube chat poll: HTTP " + status + " " + reason);
            nextPollAt = now().AddSeconds(intervalSeconds);
            if (priming) primeDue = true;
            return null;
        }
        errorStreak = 0;
        var items = Advance(d);
        if (priming) {
            // A full page means more backlog: fetch the next page right away (still priming).
            if (items.Length >= PageSize && ++primePages < MaxPrimePages) { primeDue = true; nextPollAt = now(); }
            else primePages = 0;
        } else {
            foreach (var o in items) {
                var item = o as Dictionary<string, object>;
                if (item == null) continue;
                var sn = Json.Obj(item, "snippet");
                if (Json.Str(sn, "type") != "textMessageEvent") continue;
                var au = Json.Obj(item, "authorDetails");
                var m = new ChatMessage();
                m.Channel = chatId;
                m.Text = Json.Str(Json.Obj(sn, "textMessageDetails"), "messageText");
                m.User = Json.Str(au, "displayName");
                m.IsMod = Json.Bool(au, "isChatModerator");
                m.IsBroadcaster = Json.Bool(au, "isChatOwner");
                inbox.Enqueue(m);
            }
        }
        return inbox.Count > 0 ? inbox.Dequeue() : null;
    }

    public void Send(string text) {
        text = (text ?? "").Replace("\r", "").Replace("\n", "");
        if (text.Length > MaxMessage) text = text.Substring(0, MaxMessage);
        if (text == "") return;
        if (chatId == "") throw new IOException("YouTube chat not attached");
        pacer.WaitTurn();
        var details = new Dictionary<string, object>();
        details["messageText"] = text;
        var sn = new Dictionary<string, object>();
        sn["liveChatId"] = chatId;
        sn["type"] = "textMessageEvent";
        sn["textMessageDetails"] = details;
        var body = new Dictionary<string, object>();
        body["snippet"] = sn;
        int status;
        string resp;
        try {
            resp = Call("POST", PostUrl, Json.Serialize(body), out status);
            if (status == 401) {   // token expired mid-stream: refresh once and retry
                forceRefresh();
                resp = Call("POST", PostUrl, Json.Serialize(body), out status);
            }
        } catch (WebException e) { throw new IOException("YouTube send failed: network: " + e.Status); }
        if (!Ok(status)) throw new IOException("YouTube send failed: HTTP " + status + " " + Reason(Json.Parse(resp)));
    }

    string Call(string method, string url, string json, out int status) {
        return http.Request(method, url, token().AccessToken, json, out status);
    }

    string PollUrl() {
        string u = MessagesUrl + "?liveChatId=" + Uri.EscapeDataString(chatId) + "&part=snippet,authorDetails&maxResults=200";
        if (pageToken != "") u += "&pageToken=" + Uri.EscapeDataString(pageToken);
        return u;
    }

    // Takes the page token and next poll time from a successful page; returns its items.
    object[] Advance(Dictionary<string, object> d) {
        string next = Json.Str(d, "nextPageToken");
        if (next != "") pageToken = next;
        double wait = Math.Max(intervalSeconds, Json.Num(d, "pollingIntervalMillis", 0) / 1000.0);
        nextPollAt = now().AddSeconds(wait);
        return Json.Arr(d, "items");
    }

    void Drop(bool authFailure, string reason) {
        if (!connected) return;
        connected = false;
        lastAuthFail = authFailure;
        lastReason = reason;
        inbox.Clear();
        var h = Disconnected;
        if (h != null) h();
    }

    void SleepMs(double ms) {
        int s = (int)Math.Ceiling(ms / 1000.0);
        if (s > 0) sleepSeconds(s);
    }

    static bool Ok(int status) { return status >= 200 && status < 300; }
    static bool IsQuota(string r) { return r == "quotaExceeded" || r == "dailyLimitExceeded"; }
    static bool IsChatEnded(string r) { return r == "liveChatEnded" || r == "liveChatDisabled" || r == "liveChatNotFound"; }

    static string Reason(Dictionary<string, object> d) {
        var errs = Json.Arr(Json.Obj(d, "error"), "errors");
        if (errs.Length == 0) return "";
        var e = errs[0] as Dictionary<string, object>;
        return e == null ? "" : Json.Str(e, "reason");
    }
}
