// Entry point: load config, sign in to Twitch, run the bot. Kept thin; logic lives in Bot/TwitchAuth/TwitchChat.
using System;
using System.IO;
using System.Text;
using System.Threading;

public static class Program {
    // TODO Task 4: replace with GameReader.
    static BuildResult ReadGame() {
        return new BuildResult { Status = ReadStatus.NotRunning, Detail = "game reader not built yet" };
    }

    public static int Main(string[] args) {
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch (Exception) { }
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        string cfgPath = Path.Combine(dir, "config.ini");
        string example = Path.Combine(dir, "config.example.ini");
        if (!File.Exists(cfgPath)) {
            if (File.Exists(example)) {
                File.Copy(example, cfgPath);
                Console.WriteLine("Created config.ini. Open it, set channel=, then run the bot again.");
            } else {
                Console.WriteLine("config.ini not found next to the exe. Create it with at least: channel = yourchannel");
            }
            return 1;
        }
        var cfg = Config.Load(cfgPath);
        foreach (var w in cfg.Warnings) Console.WriteLine("Config: " + w);
        if (cfg.Channel == "") { Console.WriteLine("Set channel= in config.ini."); return 1; }
        if (cfg.ClientId == "" || cfg.ClientId == TwitchAuth.DefaultClientId) {
            Console.WriteLine("No Twitch client_id set. Register a Twitch application (public client) and put client_id = ... in config.ini.");
            return 1;
        }

        var auth = new TwitchAuth(new WebHttp(), new TokenStore(Path.Combine(dir, "token.json")), cfg.ClientId,
            Console.WriteLine, delegate(int s) { Thread.Sleep(s * 1000); });
        try { auth.GetValidToken(); }
        catch (Exception e) { Console.WriteLine("Twitch sign-in failed: " + e.Message); return 1; }

        // GetValidToken reloads from token.json, so reconnects pick up a refreshed token.
        var chat = new TwitchChat(cfg.Channel, delegate() { return auth.GetValidToken(); });
        var bot = new Bot(cfg, chat, ReadGame, Names.LoadEmbedded(), delegate() { return DateTime.UtcNow; },
            delegate(int s) { Thread.Sleep(s * 1000); }, delegate() { auth.ForceRefresh(); });
        Console.WriteLine("Joining #" + cfg.Channel + " as the bot; command " + cfg.Command);
        bot.Run();
        return 0;
    }
}
