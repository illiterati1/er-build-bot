// Command gate and the bot loop: answer !build, reconnect with backoff.
using System;
using System.Collections.Generic;

public class CommandGate {
    readonly Config cfg;
    readonly Func<DateTime> now;
    DateTime? lastAnswered;

    public CommandGate(Config c, Func<DateTime> now) { cfg = c; this.now = now; }

    // True if this message should be answered; records it as answered (cooldown starts).
    public bool Allow(ChatMessage m) {
        string t = (m.Text ?? "").Trim();
        string cmd = cfg.Command;
        bool match = t.Equals(cmd, StringComparison.OrdinalIgnoreCase)
            || t.StartsWith(cmd + " ", StringComparison.OrdinalIgnoreCase);
        if (!match) return false;
        if (cfg.ModsOnly && !m.IsMod && !m.IsBroadcaster) return false;
        var n = now();
        if (lastAnswered.HasValue && (n - lastAnswered.Value).TotalSeconds < cfg.CooldownSeconds) return false;
        lastAnswered = n;
        return true;
    }
}

public class Bot {
    public const string MsgNotRunning = "Elden Ring isn't running right now.";
    public const string MsgNoCharacter = "No character loaded right now.";
    public const string MsgFailed = "Couldn't read the build right now.";
    public const string MsgUnsupported = "This game version isn't supported yet \u2014 check for a bot update.";

    readonly Config cfg;
    readonly IChat chat;
    readonly Func<BuildResult> read;
    readonly Names names;
    readonly Func<DateTime> now;
    readonly Action<int> sleepSeconds;
    readonly Action refreshToken;
    readonly Action<string> log;
    readonly CommandGate gate;
    readonly string tokenFile;
    volatile bool dropped, stopped;
    public const int MaxAuthFailures = 5;   // consecutive auth-failure disconnects before giving up
    public bool GaveUp { get; private set; }

    // refreshToken: called once per auth-failure disconnect (may be null). log: console line sink (never given tokens).
    public Bot(Config c, IChat chat, Func<BuildResult> read, Names n, Func<DateTime> now, Action<int> sleepSeconds,
               Action refreshToken = null, Action<string> log = null, string tokenFile = "token.json") {
        this.tokenFile = tokenFile;
        cfg = c; this.chat = chat; this.read = read; names = n; this.now = now; this.sleepSeconds = sleepSeconds;
        this.refreshToken = refreshToken; this.log = log ?? Console.WriteLine;
        gate = new CommandGate(c, now);
        chat.Disconnected += delegate() { dropped = true; };
    }

    public void Stop() { stopped = true; }

    public void RunOnce(int timeoutMs) {
        var m = chat.Receive(timeoutMs);
        if (m == null || !gate.Allow(m)) return;
        Answer(m);
    }

    void Answer(ChatMessage m) {
        BuildResult r;
        try { r = read(); }
        catch (Exception e) {
            log("Reader failed: " + e);
            r = new BuildResult { Status = ReadStatus.NotRunning, Detail = e.Message };
        }
        var parts = new List<string>();
        string detail0 = "";
        ReadStatus status = r == null ? ReadStatus.NotRunning : r.Status;
        if (status == ReadStatus.Ok && r.Build == null) status = ReadStatus.NoCharacter;
        switch (status) {
            case ReadStatus.Ok:
                try { parts = Formatter.Format(r.Build, names, cfg, chat.MaxMessage); }
                catch (Exception e) { log("Formatter failed: " + e); parts = new List<string> { MsgFailed }; status = ReadStatus.NotRunning; detail0 = "formatter error"; }
                break;
            case ReadStatus.NoCharacter: parts.Add(MsgNoCharacter); break;
            case ReadStatus.Unsupported: parts.Add(MsgUnsupported); break;
            default: parts.Add(MsgNotRunning); break;
        }
        try { foreach (var p in parts) chat.Send(p); }
        catch (Exception e) { log("Send failed: " + e.Message); }
        string detail = detail0 != "" ? " (" + detail0 + ")" : r != null && !string.IsNullOrEmpty(r.Detail) ? " (" + r.Detail + ")" : "";
        log(now().ToLocalTime().ToString("HH:mm:ss") + " " + m.User + " \u2192 " + status + ", " + parts.Count + " messages" + detail);
    }

    // Backoff only resets after a connection has stayed up StableSeconds (Connect returning proves nothing:
    // auth failures and RECONNECT arrive asynchronously). The token is refreshed at most once per failure streak.
    public const int StableSeconds = 30;

    void GiveUp() {
        log(chat.Name + " keeps rejecting the login. Delete " + tokenFile + " and restart the bot.");
        GaveUp = true;
    }

    public void Run() {
        int backoff = 1;
        bool reconnecting = false, refreshedThisStreak = false;
        int authFailures = 0;
        while (!stopped) {
            if (reconnecting) {
                sleepSeconds(backoff);
                backoff = Math.Min(60, backoff * 2);
                if (stopped) break;
            }
            try {
                dropped = false;
                chat.Connect();
            } catch (Exception e) {
                log("Connect failed: " + e.Message);
                reconnecting = true;
                if (e is AuthRejectedException && ++authFailures >= MaxAuthFailures) { GiveUp(); break; }
                continue;
            }
            if (stopped) break;
            var connectedAt = now();
            reconnecting = false;
            while (!dropped && !stopped) {
                try { RunOnce(1000); } catch (Exception e) { log("Error: " + e.Message); }
            }
            if (stopped) break;
            log("Disconnected from " + chat.Name + ": " + chat.LastDisconnectReason + "; reconnecting.");
            reconnecting = true;
            if ((now() - connectedAt).TotalSeconds >= StableSeconds) { backoff = 1; refreshedThisStreak = false; authFailures = 0; }
            if (!chat.LastDisconnectWasAuthFailure) authFailures = 0;
            else if (++authFailures >= MaxAuthFailures) { GiveUp(); break; }
            if (chat.LastDisconnectWasAuthFailure && refreshToken != null) {
                if (refreshedThisStreak) log("Auth failed again right after a token refresh; not refreshing again.");
                else {
                    refreshedThisStreak = true;
                    try { refreshToken(); }
                    catch (Exception e) { log("Token refresh failed: " + e.Message); }
                }
            }
        }
    }
}
