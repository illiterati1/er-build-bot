// Twitch chat over IRC (TLS). Parsing and pacing are pure; the socket part is thin.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;

public class ChatMessage {
    public string Channel = "";
    public string User = "";
    public string Text = "";
    public bool IsMod;
    public bool IsBroadcaster;
}

// Connect saw the login rejected even after a token refresh; Bot counts it toward giving up.
public class AuthRejectedException : System.IO.IOException {
    public AuthRejectedException(string m) : base(m) { }
}

public interface IChat {
    string Name { get; }       // "Twitch" / "YouTube", for console logs
    int MaxMessage { get; }    // longest chat message in characters
    void Connect();
    bool IsConnected { get; }
    ChatMessage Receive(int timeoutMs); // null on timeout
    void Send(string text);
    event Action Disconnected;
    // True if the most recent Disconnected was an auth failure (caller should refresh the token).
    bool LastDisconnectWasAuthFailure { get; }
    // Token-free reason for the most recent disconnect (for console logging).
    string LastDisconnectReason { get; }
}

public class ParsedLine {
    public Dictionary<string, string> Tags = new Dictionary<string, string>();
    public string Prefix = "";
    public string Command = "";
    public List<string> Params = new List<string>();
}

public static class Irc {
    public static ParsedLine Parse(string line) {
        var p = new ParsedLine();
        line = (line ?? "").TrimEnd('\r', '\n');
        int i = 0;
        if (line.StartsWith("@")) {
            int sp = line.IndexOf(' ');
            if (sp < 0) sp = line.Length;
            foreach (var kv in line.Substring(1, sp - 1).Split(';')) {
                if (kv == "") continue;
                int eq = kv.IndexOf('=');
                if (eq < 0) p.Tags[kv] = "";
                else p.Tags[kv.Substring(0, eq)] = Unescape(kv.Substring(eq + 1));
            }
            i = sp;
        }
        while (i < line.Length && line[i] == ' ') i++;
        if (i < line.Length && line[i] == ':') {
            int sp = line.IndexOf(' ', i);
            if (sp < 0) sp = line.Length;
            p.Prefix = line.Substring(i + 1, sp - i - 1);
            i = sp;
        }
        while (i < line.Length && line[i] == ' ') i++;
        while (i < line.Length) {
            if (line[i] == ':' && p.Command != "") { p.Params.Add(line.Substring(i + 1)); break; }
            int sp = line.IndexOf(' ', i);
            if (sp < 0) sp = line.Length;
            string tok = line.Substring(i, sp - i);
            if (p.Command == "") p.Command = tok; else p.Params.Add(tok);
            i = sp;
            while (i < line.Length && line[i] == ' ') i++;
        }
        return p;
    }

    static string Unescape(string s) {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++) {
            if (s[i] != '\\' || i + 1 >= s.Length) { if (s[i] != '\\') sb.Append(s[i]); continue; }
            char c = s[++i];
            switch (c) {
                case 's': sb.Append(' '); break;
                case ':': sb.Append(';'); break;
                case 'r': sb.Append('\r'); break;
                case 'n': sb.Append('\n'); break;
                default: sb.Append(c); break;   // "\\" -> "\"
            }
        }
        return sb.ToString();
    }

    public static bool IsAuthFailure(ParsedLine p) {
        if (p.Command != "NOTICE" || p.Params.Count == 0) return false;
        string t = p.Params[p.Params.Count - 1];
        return t.IndexOf("Login authentication failed", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("Improperly formatted auth", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // PRIVMSG -> ChatMessage; null for anything else.
    public static ChatMessage ToChatMessage(ParsedLine p) {
        if (p.Command != "PRIVMSG" || p.Params.Count < 2) return null;
        var m = new ChatMessage();
        m.Channel = p.Params[0].TrimStart('#');
        m.Text = p.Params[1];
        string name;
        if (p.Tags.TryGetValue("display-name", out name) && name != "") m.User = name;
        else { int bang = p.Prefix.IndexOf('!'); m.User = bang > 0 ? p.Prefix.Substring(0, bang) : p.Prefix; }
        string badges;
        p.Tags.TryGetValue("badges", out badges);
        badges = badges ?? "";
        foreach (var b in badges.Split(',')) {
            if (b.StartsWith("broadcaster/")) m.IsBroadcaster = true;
            else if (b.StartsWith("moderator/")) m.IsMod = true;
        }
        string mod;
        if (p.Tags.TryGetValue("mod", out mod) && mod == "1") m.IsMod = true;
        return m;
    }
}

// Blocks until a send is allowed: >= 1.1 s since the last, <= 20 in any rolling 30 s.
public class SendPacer {
    public static readonly TimeSpan MinGap = TimeSpan.FromSeconds(1.1);
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(30);
    public const int MaxPerWindow = 20;

    readonly Func<DateTime> now;
    readonly Action<TimeSpan> sleep;
    readonly Queue<DateTime> sent = new Queue<DateTime>();

    public SendPacer(Func<DateTime> now, Action<TimeSpan> sleep) { this.now = now; this.sleep = sleep; }

    public void WaitTurn() {
        while (true) {
            var t = now();
            while (sent.Count > 0 && t - sent.Peek() >= Window) sent.Dequeue();
            var wait = TimeSpan.Zero;
            if (sent.Count > 0) {
                DateTime last = DateTime.MinValue;
                foreach (var s in sent) last = s;
                var w = last + MinGap - t;
                if (w > wait) wait = w;
            }
            if (sent.Count >= MaxPerWindow) {
                var w = sent.Peek() + Window - t;
                if (w > wait) wait = w;
            }
            if (wait <= TimeSpan.Zero) { sent.Enqueue(t); return; }
            sleep(wait);
        }
    }
}

public class TwitchChat : IChat {
    public string Name { get { return "Twitch"; } }
    public int MaxMessage { get { return Formatter.MaxMessage; } }
    const string Host = "irc.chat.twitch.tv";
    const int Port = 6697;
    const int ReadTimeoutMs = 6 * 60 * 1000;   // Twitch PINGs about every 5 min

    readonly string channel;
    readonly Func<Token> token;
    readonly SendPacer pacer = new SendPacer(delegate() { return DateTime.UtcNow; }, delegate(TimeSpan s) { Thread.Sleep(s); });
    readonly object sendLock = new object();
    BlockingCollection<ChatMessage> inbox = new BlockingCollection<ChatMessage>();
    TcpClient tcp;
    SslStream ssl;
    volatile bool connected;
    int generation;

    public event Action Disconnected;
    volatile bool lastAuthFail;
    public bool LastDisconnectWasAuthFailure { get { return lastAuthFail; } }
    volatile string lastReason = "";
    public string LastDisconnectReason { get { return lastReason; } }

    public TwitchChat(string channel, Func<Token> token) {
        this.channel = channel.TrimStart('#').ToLowerInvariant();
        this.token = token;
    }

    public bool IsConnected { get { return connected; } }

    public void Connect() {
        Close();
        lastAuthFail = false;
        var tok = token();
        int gen = Interlocked.Increment(ref generation);
        inbox = new BlockingCollection<ChatMessage>();
        tcp = new TcpClient();
        tcp.Connect(Host, Port);
        var ns = tcp.GetStream();
        ns.ReadTimeout = ReadTimeoutMs;   // silent network loss must not block the reader forever
        ssl = new SslStream(ns, false);
        ssl.ReadTimeout = ReadTimeoutMs;
        ssl.AuthenticateAsClient(Host, null, SslProtocols.Tls12, true);
        connected = true;
        RawSend("CAP REQ :twitch.tv/tags twitch.tv/commands");
        RawSend("PASS oauth:" + tok.AccessToken);
        RawSend("NICK " + tok.Login.ToLowerInvariant());
        RawSend("JOIN #" + channel);
        var stream = ssl;
        var box = inbox;
        var th = new Thread(delegate() { ReadLoop(stream, box, gen); });
        th.IsBackground = true;
        th.Start();
    }

    void ReadLoop(SslStream stream, BlockingCollection<ChatMessage> box, int gen) {
        try {
            var reader = new StreamReader(stream, new UTF8Encoding(false));
            string line;
            while ((line = reader.ReadLine()) != null) {
                var p = Irc.Parse(line);
                if (p.Command == "PING") { RawSend("PONG :" + (p.Params.Count > 0 ? p.Params[0] : "tmi.twitch.tv")); continue; }
                if (p.Command == "RECONNECT") { Drop(gen, false, "RECONNECT from server"); return; }
                if (Irc.IsAuthFailure(p)) { Drop(gen, true, "auth failed"); return; }
                var m = Irc.ToChatMessage(p);
                if (m != null) box.Add(m);
            }
        } catch (Exception e) {
            if (IsTimeout(e)) { Drop(gen, false, "no data from Twitch for 6 min"); return; }
            Drop(gen, false, "socket closed: " + e.GetType().Name + ": " + e.Message);
            return;
        }
        Drop(gen, false, "socket closed: end of stream");
    }

    static bool IsTimeout(Exception e) {
        for (; e != null; e = e.InnerException) {
            if (e is TimeoutException) return true;
            var se = e as SocketException;
            if (se != null && se.SocketErrorCode == SocketError.TimedOut) return true;
        }
        return false;
    }

    void Drop(int gen, bool authFailure, string reason) {
        if (gen != Volatile.Read(ref generation) || !connected) return;   // stale connection or already dropped
        connected = false;
        lastAuthFail = authFailure;
        lastReason = reason;
        try { ssl.Close(); tcp.Close(); } catch (Exception) { }
        var h = Disconnected;
        if (h != null) h();
    }

    void Close() {
        connected = false;
        Interlocked.Increment(ref generation);   // orphan any old reader
        try { if (ssl != null) ssl.Close(); } catch (Exception) { }
        try { if (tcp != null) tcp.Close(); } catch (Exception) { }
    }

    public ChatMessage Receive(int timeoutMs) {
        ChatMessage m;
        return inbox.TryTake(out m, timeoutMs) ? m : null;
    }

    public void Send(string text) {
        text = (text ?? "").Replace("\r", "").Replace("\n", "");
        if (text == "") return;
        pacer.WaitTurn();
        RawSend("PRIVMSG #" + channel + " :" + text);
    }

    void RawSend(string line) {
        line = line.Replace("\r", "").Replace("\n", "");
        lock (sendLock) {
            try {
                byte[] b = new UTF8Encoding(false).GetBytes(line + "\r\n");
                ssl.Write(b, 0, b.Length);
                ssl.Flush();
            } catch (Exception) {
                // reader loop notices the dead socket and raises Disconnected
            }
        }
    }
}
