// Entry point: load config, sign in to Twitch, run the bot. Kept thin; logic lives in Bot/TwitchAuth/TwitchChat.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class Program {
    static readonly GameReader reader = new GameReader();
    static BuildResult ReadGame() { return reader.Read(); }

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
        string clientId = cfg.ClientId != "" ? cfg.ClientId : TwitchAuth.DefaultClientId;
        if (clientId == TwitchAuth.DefaultClientId && clientId.StartsWith("REPLACE")) {
            Console.WriteLine("No Twitch client_id set. Register a Twitch application (public client) and put client_id = ... in config.ini.");
            return 1;
        }

        var auth = new TwitchAuth(new WebHttp(), new TokenStore(Path.Combine(dir, "token.json")), clientId,
            Console.WriteLine, delegate(int s) { Thread.Sleep(s * 1000); });
        Token signedIn;
        try { signedIn = auth.GetValidToken(); }
        catch (Exception e) { Console.WriteLine("Twitch sign-in failed: " + e.Message); return 1; }
        string channel = cfg.ResolveChannel(signedIn.Login);
        if (channel == "") { Console.WriteLine("Couldn't tell which channel to join. Set channel= in config.ini."); return 1; }

        // GetValidToken reloads from token.json, so reconnects pick up a refreshed token.
        var chat = new TwitchChat(channel, delegate() { return auth.GetValidToken(); });
        var bot = new Bot(cfg, chat, ReadGame, Names.LoadEmbedded(), delegate() { return DateTime.UtcNow; },
            delegate(int s) { Thread.Sleep(s * 1000); }, delegate() { auth.ForceRefresh(); });
        Console.WriteLine("Joining #" + channel + " as " + signedIn.Login + "; command " + cfg.Command);
        auth.AllowBrowser = false;   // a mid-stream sign-in must not open a browser on stream
        bot.Run();
        return bot.GaveUp ? 1 : 0;
    }
}
