// Google sign-in for YouTube: Device Code flow, refresh, token storage (via TokenStore).
// Tokens and the client secret are never passed to `say` or put in exception messages.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;

public class GoogleAuth {
    public const string Scope = "https://www.googleapis.com/auth/youtube";
    const string DeviceUrl = "https://oauth2.googleapis.com/device/code";
    const string TokenUrl = "https://oauth2.googleapis.com/token";

    readonly IHttp http;
    readonly TokenStore store;
    readonly string clientId;
    readonly string clientSecret;
    readonly Action<string> say;
    readonly Action<int> sleepSeconds;
    readonly Func<DateTime> now;

    // False once the bot is running: a mid-stream sign-in prints the code in the console only, no browser.
    public bool AllowBrowser = true;

    public Action<string> OpenUrl = delegate(string url) {
        try { Process.Start(url); } catch (Exception) { }
    };

    public GoogleAuth(IHttp http, TokenStore store, string clientId, string clientSecret, Action<string> say, Action<int> sleepSeconds, Func<DateTime> now = null) {
        this.http = http; this.store = store; this.say = say; this.sleepSeconds = sleepSeconds;
        this.clientId = clientId ?? ""; this.clientSecret = clientSecret ?? "";
        this.now = now ?? (() => DateTime.UtcNow);
    }

    public Token GetValidToken() {
        CheckConfig();
        var t = store.Load();
        if (t != null && t.AccessToken != "" && t.ExpiresUtc > now().AddMinutes(5)) return t;
        if (t != null) t = TryRefresh(t);
        return t ?? DeviceFlow();
    }

    public Token ForceRefresh() {
        CheckConfig();
        var t = store.Load();
        if (t != null) t = TryRefresh(t);
        return t ?? DeviceFlow();
    }

    void CheckConfig() {
        if (clientId == "" || clientSecret == "") {
            const string m = "YouTube needs youtube_client_id and youtube_client_secret in config.ini (see the README).";
            say(m);
            throw new InvalidOperationException(m);
        }
    }

    // Returns the refreshed (and saved) token, or null if there is no usable refresh token.
    Token TryRefresh(Token old) {
        if (old.RefreshToken == "") return null;
        var form = new Dictionary<string, string>();
        form["client_id"] = clientId;
        form["client_secret"] = clientSecret;
        form["refresh_token"] = old.RefreshToken;
        form["grant_type"] = "refresh_token";
        int status;
        string body = http.PostForm(TokenUrl, form, out status);
        if (status != 200) {
            string err = Json.Str(Json.Parse(body), "error");
            CheckInvalidClient(err);
            if ((status == 400 || status == 401) && err == "invalid_grant") return null;
            throw new IOException("Google token refresh failed (HTTP " + status + ").");
        }
        var t = ParseToken(body);
        if (t.RefreshToken == "") t.RefreshToken = old.RefreshToken;   // Google usually omits it on refresh
        store.Save(t);
        return t;
    }

    Token DeviceFlow() {
        var form = new Dictionary<string, string>();
        form["client_id"] = clientId;
        form["scope"] = Scope;
        int status;
        string body = http.PostForm(DeviceUrl, form, out status);
        var d = Json.Parse(body);
        if (status != 200) CheckInvalidClient(Json.Str(d, "error"));
        if (status != 200) throw new IOException("Google device code request failed (HTTP " + status + "): " + Json.Str(d, "error"));
        string deviceCode = Json.Str(d, "device_code"), userCode = Json.Str(d, "user_code"), uri = Json.Str(d, "verification_url");
        int interval = Math.Max(1, Json.Num(d, "interval", 5)), expires = Json.Num(d, "expires_in", 1800);
        if (AllowBrowser) {
            say("Sign in to YouTube: open " + uri + " and enter code " + userCode);
            OpenUrl(uri);
        } else {
            say("YouTube sign-in needed: go to " + uri + " and enter " + userCode);
        }
        int waited = 0;
        while (waited < expires) {
            sleepSeconds(interval);
            waited += interval;
            var p = new Dictionary<string, string>();
            p["client_id"] = clientId;
            p["client_secret"] = clientSecret;
            p["device_code"] = deviceCode;
            p["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code";
            string r;
            try { r = http.PostForm(TokenUrl, p, out status); }
            catch (IOException) { continue; }       // transient network failure: retry next interval
            catch (WebException) { continue; }
            if (status == 200) {
                var t = ParseToken(r);
                store.Save(t);
                return t;
            }
            string err = Json.Str(Json.Parse(r), "error");
            CheckInvalidClient(err);
            if (err == "authorization_pending") continue;
            if (err == "slow_down") { interval += 5; continue; }
            if (err == "access_denied") throw new IOException("YouTube sign-in was declined.");
            if (err == "expired_token") break;
            throw new IOException("YouTube sign-in failed (HTTP " + status + "): " + err);
        }
        throw new TimeoutException(AllowBrowser ? "YouTube sign-in timed out; run the bot again to get a new code."
            : "YouTube sign-in code expired; a new code follows.");
    }

    static void CheckInvalidClient(string error) {
        if (error == "invalid_client") throw new IOException("Google rejected youtube_client_id / youtube_client_secret; check them in config.ini.");
    }

    Token ParseToken(string body) {
        var d = Json.Parse(body);
        var t = new Token();
        t.AccessToken = Json.Str(d, "access_token");
        t.RefreshToken = Json.Str(d, "refresh_token");
        t.ExpiresUtc = now().AddSeconds(Json.Num(d, "expires_in", 0));
        if (t.AccessToken == "") throw new IOException("Google reply had no access token.");
        return t;
    }
}
