// Entry point: load config, sign in, run one bot per platform. Kept thin; logic lives in Bot/TwitchAuth/TwitchChat.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class Program {
    static readonly GameReader reader = new GameReader();
    static readonly object gameLock = new object();   // GameReader caches pointers and isn't thread-safe
    static BuildResult ReadGame() { lock (gameLock) { return reader.Read(); } }
    // null when a character is loaded and readable, else a short reason (never contains tokens).
    static string GameNotReady() {
        BuildResult r;
        try { r = ReadGame(); } catch (Exception e) { return "reader failed: " + e.Message; }
        if (r == null) return "game not running";
        if (r.Status == ReadStatus.Ok) return r.Build != null ? null : "no character loaded";
        if (r.Status == ReadStatus.NoCharacter) return "no character loaded";
        if (r.Status == ReadStatus.Unsupported) return "unsupported game version";
        return string.IsNullOrEmpty(r.Detail) ? "game not running" : r.Detail;
    }

    // --dump [--all] [--repeat <secs>]: print what !build would post, without Twitch.
    static int Dump(string[] args, string cfgPath) {
        var cfg = File.Exists(cfgPath) ? Config.Load(cfgPath) : Config.Parse("");
        if (Array.IndexOf(args, "--all") >= 0) cfg.Show = new System.Collections.Generic.List<string>(Config.KnownSections);
        int at = Array.IndexOf(args, "--repeat"), every = at >= 0 && at + 1 < args.Length ? int.Parse(args[at + 1]) : 0;
        var names = Names.LoadEmbedded();
        do {
            var r = ReadGame();
            Console.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + r.Status + (r.Detail != null ? " (" + r.Detail + ")" : ""));
            if (r.Status == ReadStatus.Ok) foreach (var msg in Formatter.Format(r.Build, names, cfg)) Console.WriteLine(msg);
            if (every > 0) Thread.Sleep(every * 1000);
        } while (every > 0);
        return 0;
    }

    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int n);
    [DllImport("kernel32.dll")] static extern bool GetConsoleMode(IntPtr h, out int mode);
    [DllImport("kernel32.dll")] static extern bool SetConsoleMode(IntPtr h, int mode);

    // A stray click in the console window starts text selection, which freezes the bot until Enter.
    static void DisableQuickEdit() {
        try {
            var h = GetStdHandle(-10);
            int mode;
            if (GetConsoleMode(h, out mode)) SetConsoleMode(h, (mode & ~0x40) | 0x80);
        } catch (Exception) { }
    }

    public static int Main(string[] args) {
        bool dump = Array.IndexOf(args, "--dump") >= 0;
        int code;
        try { code = Run(args); }
        catch (Exception e) { Console.WriteLine("Error: " + e.Message); code = 1; }
        // Double-clicked: keep the window open so the message can be read.
        if (code != 0 && !dump && !Console.IsInputRedirected) {
            Console.WriteLine("Press Enter to close.");
            try { Console.ReadLine(); } catch (Exception) { }
        }
        return code;
    }

    static int Run(string[] args) {
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch (Exception) { }
        DisableQuickEdit();
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        string cfgPath = Path.Combine(dir, "config.ini");
        string example = Path.Combine(dir, "config.example.ini");
        if (Array.IndexOf(args, "--dump") >= 0) return Dump(args, cfgPath);
        if (!File.Exists(cfgPath)) {
            if (File.Exists(example)) {
                File.Copy(example, cfgPath);
                Console.WriteLine("Created config.ini with the default settings (edit it to change what !build shows).");
            }
        }
        var cfg = File.Exists(cfgPath) ? Config.Load(cfgPath) : Config.Parse("");
        foreach (var w in cfg.Warnings) Console.WriteLine("Config: " + w);
        var runnable = Platforms.Runnable(cfg, Console.WriteLine);
        if (runnable.Count == 0) return 1;
        Action<int> sleep = delegate(int sec) { Thread.Sleep(sec * 1000); };
        Func<DateTime> now = delegate() { return DateTime.UtcNow; };
        var names = Names.LoadEmbedded();

        // Sign in to each platform in turn (device codes must not interleave); a failure drops only that platform.
        var bots = new List<Bot>();
        var botNames = new List<string>();
        var auths = new List<Action>();   // switch off browser opening once all sign-ins are done
        foreach (var platform in Platforms.SignInOrder(runnable)) {
            try {
                if (platform == "twitch") {
                    string clientId = cfg.ClientId != "" ? cfg.ClientId : TwitchAuth.DefaultClientId;
                    var auth = new TwitchAuth(new WebHttp(), new TokenStore(Path.Combine(dir, "token.json")), clientId, Console.WriteLine, sleep);
                    var signedIn = auth.GetValidToken();
                    string channel = cfg.ResolveChannel(signedIn.Login);
                    if (channel == "") { Console.WriteLine("Couldn't tell which channel to join. Set channel= in config.ini."); continue; }
                    // GetValidToken reloads from token.json, so reconnects pick up a refreshed token.
                    var chat = new TwitchChat(channel, delegate() { return auth.GetValidToken(); });
                    botNames.Add("Twitch");
                    bots.Add(new Bot(cfg, chat, ReadGame, names, now, sleep, delegate() { auth.ForceRefresh(); },
                        delegate(string m) { Console.WriteLine("[Twitch] " + m); }));
                    Console.WriteLine("Joining #" + channel + " as " + signedIn.Login + "; command " + cfg.Command);
                    auths.Add(delegate() { auth.AllowBrowser = false; });
                } else {
                    var gauth = new GoogleAuth(new WebHttp(), new TokenStore(Path.Combine(dir, "youtube_token.json")),
                        cfg.YouTubeClientId, cfg.YouTubeClientSecret, Console.WriteLine, sleep);
                    gauth.GetValidToken();
                    Action<string> ylog = delegate(string m) { Console.WriteLine("[YouTube] " + m); };
                    var ychat = new YouTubeChat(new WebHttp(), delegate() { return gauth.GetValidToken(); },
                        delegate() { gauth.ForceRefresh(); }, GameNotReady, cfg.YouTubePollSeconds, ylog, sleep, now);
                    botNames.Add("YouTube");
                    bots.Add(new Bot(cfg.ForYouTube(), ychat, ReadGame, names, now, sleep, delegate() { gauth.ForceRefresh(); }, ylog, "youtube_token.json"));
                    Console.WriteLine("Watching YouTube chat as your channel; command " + cfg.Command);
                    auths.Add(delegate() { gauth.AllowBrowser = false; });
                }
            } catch (Exception e) {
                Console.WriteLine((platform == "twitch" ? "Twitch" : "YouTube") + " sign-in failed: " + e.Message);
            }
        }
        if (bots.Count == 0) return 1;
        foreach (var a in auths) a();   // a mid-stream sign-in must not open a browser on stream

        var threads = new List<Thread>();
        var crashed = new bool[bots.Count];
        for (int i = 0; i < bots.Count; i++) {
            int idx = i;
            var t = new Thread(delegate() {
                try { bots[idx].Run(); }
                catch (Exception e) { crashed[idx] = true; Console.WriteLine("[" + botNames[idx] + "] stopped: " + e.Message); }
            });
            threads.Add(t);
            t.Start();
        }
        foreach (var t in threads) t.Join();
        for (int i = 0; i < bots.Count; i++) if (!bots[i].GaveUp && !crashed[i]) return 0;
        return 1;
    }
}
