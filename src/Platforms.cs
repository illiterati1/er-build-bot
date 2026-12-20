// Which configured platforms can actually start.
using System;
using System.Collections.Generic;

public static class Platforms {
    // Twitch first, whatever the order in platforms=: a pending Google device code mustn't hold it up.
    public static List<string> SignInOrder(List<string> platforms) {
        var r = new List<string>();
        if (platforms.Contains("twitch")) r.Add("twitch");
        foreach (var p in platforms) if (p != "twitch") r.Add(p);
        return r;
    }

    public static List<string> Runnable(Config c, Action<string> say) {
        var r = new List<string>();
        foreach (var p in c.Platforms) {
            if (p == "youtube") {
                if (c.YouTubeClientId == "" || c.YouTubeClientSecret == "") {
                    say("YouTube skipped: set youtube_client_id and youtube_client_secret in config.ini (see the README).");
                    continue;
                }
            } else if (p == "twitch") {
                string id = c.ClientId != "" ? c.ClientId : TwitchAuth.DefaultClientId;
                if (id.StartsWith("REPLACE")) {
                    say("No Twitch client_id set. Register a Twitch application (public client) and put client_id = ... in config.ini.");
                    continue;
                }
            }
            r.Add(p);
        }
        return r;
    }
}
