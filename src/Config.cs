// config.ini: key = value lines; ';' or '#' starts a comment line. Keys are case-insensitive.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public class Config {
    public static readonly string[] KnownSections = {
        "name", "level", "stats", "weapons", "armor", "talismans", "tears", "ammo", "spells", "great_rune" };
    public const string DefaultShow = "level, stats, weapons, armor, talismans, tears";

    public string Channel = "";
    public string Command = "!build";
    public int CooldownSeconds = 30;
    public bool ModsOnly = false;
    public List<string> Show = ParseShow(DefaultShow, null);
    public const string DefaultSeparator = "|";
    public string Separator = DefaultSeparator;   // between sections; the formatter puts a space on each side
    public bool MarkActive = false;
    public string ClientId = "";
    public List<string> Platforms = new List<string> { "twitch" };
    public string YouTubeClientId = "";
    public string YouTubeClientSecret = "";
    public int YouTubePollSeconds = 15;
    public const int MinPollSeconds = 5;
    public int YouTubeCooldownSeconds = 120;   // each YouTube post costs API quota, so longer than cooldown
    public List<string> Warnings = new List<string>();

    /// <summary>The channel to join: channel= if set, else the signed-in account's own channel.</summary>
    public string ResolveChannel(string login) {
        if (Channel != "") return Channel;
        return string.IsNullOrEmpty(login) ? "" : login.ToLowerInvariant();
    }

    /// <summary>A copy for the YouTube bot: same settings, but its cooldown is youtube_cooldown.</summary>
    public Config ForYouTube() {
        var c = (Config)MemberwiseClone();
        c.CooldownSeconds = YouTubeCooldownSeconds;
        return c;
    }

    public static Config Load(string path) { return Parse(File.ReadAllText(path)); }

    public static Config Parse(string text) {
        var c = new Config();
        foreach (var raw in text.Split('\n')) {
            var line = raw.Trim();
            if (line == "" || line.StartsWith(";") || line.StartsWith("#")) continue;
            int eq = line.IndexOf('=');
            if (eq < 0) { c.Warnings.Add("Ignoring line without '=': " + line); continue; }
            string key = line.Substring(0, eq).Trim().ToLowerInvariant(), val = line.Substring(eq + 1).Trim();
            switch (key) {
                case "channel": c.Channel = ParseChannel(val); break;
                case "command": if (val != "") c.Command = val; break;
                case "cooldown":
                    int n;
                    if (int.TryParse(val, out n) && n >= 0) c.CooldownSeconds = n;
                    else c.Warnings.Add("cooldown must be a whole number of seconds, got '" + val + "'; using 30");
                    break;
                case "mods_only": c.ModsOnly = Bool(val, false, key, c.Warnings); break;
                case "mark_active": c.MarkActive = Bool(val, false, key, c.Warnings); break;
                case "show":
                    c.Show = ParseShow(val, c.Warnings);
                    if (c.Show.Count == 0) {
                        c.Warnings.Add("show= has no known sections; using the default: " + DefaultShow);
                        c.Show = ParseShow(DefaultShow, null);
                    }
                    break;
                case "separator":
                    if (val != "") c.Separator = val;
                    else c.Warnings.Add("separator is empty; using " + DefaultSeparator);
                    break;
                case "client_id": c.ClientId = val; break;
                case "platforms": c.Platforms = ParsePlatforms(val, c.Warnings); break;
                case "youtube_client_id": c.YouTubeClientId = val; break;
                case "youtube_client_secret": c.YouTubeClientSecret = val; break;
                case "youtube_poll_seconds": {
                    int p;
                    if (!int.TryParse(val, out p)) c.Warnings.Add("youtube_poll_seconds must be a whole number of seconds, got '" + val + "'; using " + c.YouTubePollSeconds);
                    else if (p < MinPollSeconds) { c.Warnings.Add("youtube_poll_seconds must be at least " + MinPollSeconds + "; using " + MinPollSeconds); c.YouTubePollSeconds = MinPollSeconds; }
                    else c.YouTubePollSeconds = p;
                    break;
                }
                case "youtube_cooldown":
                    int yc;
                    if (int.TryParse(val, out yc) && yc >= 0) c.YouTubeCooldownSeconds = yc;
                    else c.Warnings.Add("youtube_cooldown must be a whole number of seconds, got '" + val + "'; using 120");
                    break;
                default: c.Warnings.Add("Unknown setting '" + key + "' ignored"); break;
            }
        }
        return c;
    }

    // Accepts a name, #name, or a pasted URL such as https://www.twitch.tv/SomeChan/.
    public static string ParseChannel(string val) {
        string s = val.Trim();
        int i = s.IndexOf("twitch.tv/", StringComparison.OrdinalIgnoreCase);
        if (i >= 0) s = s.Substring(i + "twitch.tv/".Length);
        int cut = s.IndexOfAny(new[] { '/', '?', '#' });
        if (i >= 0 && cut >= 0) s = s.Substring(0, cut);
        return s.TrimStart('#').Trim().ToLowerInvariant();
    }

    static List<string> ParsePlatforms(string val, List<string> warnings) {
        var list = new List<string>();
        foreach (var part in val.Split(',')) {
            var s = part.Trim().ToLowerInvariant();
            if (s == "") continue;
            if (s != "twitch" && s != "youtube") { warnings.Add("Unknown platform '" + s + "' in platforms= skipped"); continue; }
            if (!list.Contains(s)) list.Add(s);
        }
        if (list.Count == 0) {
            warnings.Add("platforms= has no known platforms; using twitch");
            list.Add("twitch");
        }
        return list;
    }

    static List<string> ParseShow(string val, List<string> warnings) {
        var list = new List<string>();
        foreach (var part in val.Split(',')) {
            var s = part.Trim().ToLowerInvariant();
            if (s == "") continue;
            if (!KnownSections.Contains(s)) { if (warnings != null) warnings.Add("Unknown section '" + s + "' in show= skipped"); continue; }
            if (!list.Contains(s)) list.Add(s);
        }
        return list;
    }

    static bool Bool(string val, bool def, string key, List<string> warnings) {
        switch (val.ToLowerInvariant()) {
            case "true": case "yes": case "1": case "on": return true;
            case "false": case "no": case "0": case "off": return false;
        }
        warnings.Add(key + " must be true or false, got '" + val + "'; using " + (def ? "true" : "false"));
        return def;
    }
}
