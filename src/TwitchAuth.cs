// Twitch sign-in: Device Code flow (public client, no secret), refresh, validate, token storage.
// Tokens are never passed to `say` or put in exception messages.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

public interface IHttp {
    // Returns the response body; non-2xx statuses are returned, not thrown.
    string PostForm(string url, IDictionary<string, string> form, out int status);
    string Get(string url, string bearer, out int status);
    // Bearer-authenticated JSON call; jsonBody may be null (no body). Non-2xx bodies are returned, not thrown.
    string Request(string method, string url, string bearer, string jsonBody, out int status);
}

public class WebHttp : IHttp {
    public WebHttp() { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; }

    public string PostForm(string url, IDictionary<string, string> form, out int status) {
        var sb = new StringBuilder();
        foreach (var kv in form) {
            if (sb.Length > 0) sb.Append('&');
            sb.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(kv.Value));
        }
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.Method = "POST";
        req.ContentType = "application/x-www-form-urlencoded";
        req.Timeout = 20000;
        byte[] body = Encoding.UTF8.GetBytes(sb.ToString());
        req.ContentLength = body.Length;
        using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
        return Read(req, out status);
    }

    public string Get(string url, string bearer, out int status) {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.Timeout = 20000;
        if (bearer != null) req.Headers["Authorization"] = "OAuth " + bearer;
        return Read(req, out status);
    }

    public string Request(string method, string url, string bearer, string jsonBody, out int status) {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.Method = method;
        req.Timeout = 20000;
        req.Headers["Authorization"] = "Bearer " + bearer;
        if (jsonBody != null) {
            req.ContentType = "application/json";
            byte[] body = Encoding.UTF8.GetBytes(jsonBody);
            req.ContentLength = body.Length;
            using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
        }
        return Read(req, out status);
    }

    static string Read(HttpWebRequest req, out int status) {
        HttpWebResponse resp;
        try { resp = (HttpWebResponse)req.GetResponse(); }
        catch (WebException e) {
            resp = e.Response as HttpWebResponse;
            if (resp == null) throw new IOException("Network error: " + e.Status);
        }
        using (resp) {
            status = (int)resp.StatusCode;
            using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return r.ReadToEnd();
        }
    }
}

public class Token {
    public string AccessToken = "";
    public string RefreshToken = "";
    public DateTime ExpiresUtc;
    public string Login = "";
}

public class TokenStore {
    readonly string path;
    public TokenStore(string path) { this.path = path; }

    public Token Load() {
        // A valid .tmp is the newer pair from a crash between write and replace: promote it.
        string tmp = path + ".tmp";
        if (File.Exists(tmp)) {
            var t = Read(tmp);
            if (t != null) {
                try { Promote(tmp, path); }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
                return t;
            }
            try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return File.Exists(path) ? Read(path) : null;
    }

    static Token Read(string file) {
        try {
            var d = Json.Parse(File.ReadAllText(file));
            if (d.Count == 0) return null;
            var t = new Token();
            t.AccessToken = Json.Str(d, "access_token");
            t.RefreshToken = Json.Str(d, "refresh_token");
            t.Login = Json.Str(d, "login");
            t.ExpiresUtc = DateTime.Parse(Json.Str(d, "expires_utc"), null, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime();
            if (t.AccessToken == "" && t.RefreshToken == "") return null;
            return t;
        } catch (Exception) { return null; }
    }

    public void Save(Token t) {
        var d = new Dictionary<string, object>();
        d["access_token"] = t.AccessToken;
        d["refresh_token"] = t.RefreshToken;
        d["login"] = t.Login;
        d["expires_utc"] = t.ExpiresUtc.ToUniversalTime().ToString("o");
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, Json.Serialize(d), new UTF8Encoding(false));
        Promote(tmp, path);
    }

    // tmp -> path. File.Replace is atomic but unsupported on some drives (network shares, WSL paths:
    // "The request is not supported"); then copy over and delete. A crash in between leaves tmp,
    // which Load prefers, so the newest pair is never lost.
    static void Promote(string tmp, string path) {
        if (!File.Exists(path)) { File.Move(tmp, path); return; }
        try { File.Replace(tmp, path, null); return; }
        catch (PlatformNotSupportedException) { }
        catch (IOException) { }
        File.Copy(tmp, path, true);
        File.Delete(tmp);
    }
}

public class TwitchAuth {
    public const string DefaultClientId = "ne8yenngxq8ddd27b1rrpgy2bx55nn";
    const string Scopes = "chat:read chat:edit";
    const string DeviceUrl = "https://id.twitch.tv/oauth2/device";
    const string TokenUrl = "https://id.twitch.tv/oauth2/token";
    const string ValidateUrl = "https://id.twitch.tv/oauth2/validate";

    readonly IHttp http;
    readonly TokenStore store;
    readonly string clientId;
    readonly Action<string> say;
    readonly Action<int> sleepSeconds;
    readonly Func<DateTime> now;

    // Opens the verification page; replaceable so tests never launch a browser.
    // False once the bot is running: a mid-stream sign-in prints the code in the console only, no browser
    // (it could show up on the stream capture).
    public bool AllowBrowser = true;

    public Action<string> OpenUrl = delegate(string url) {
        try { Process.Start(url); } catch (Exception) { }
    };

    // clientId: pass Config.ClientId ("" falls back to DefaultClientId). now: injectable UTC clock (default DateTime.UtcNow).
    public TwitchAuth(IHttp http, TokenStore store, string clientId, Action<string> say, Action<int> sleepSeconds, Func<DateTime> now = null) {
        this.http = http; this.store = store; this.say = say; this.sleepSeconds = sleepSeconds;
        this.clientId = string.IsNullOrEmpty(clientId) ? DefaultClientId : clientId;
        this.now = now ?? (() => DateTime.UtcNow);
    }

    public Token GetValidToken() {
        CheckClientId();
        var t = store.Load();
        if (t != null && t.RefreshToken != "" && t.ExpiresUtc <= now().AddMinutes(5)) t = TryRefresh(t);
        if (t != null) {
            if (Validate(t)) return t;
            t = TryRefresh(t);               // token revoked or expired early
            if (t != null && Validate(t)) return t;
        }
        return DeviceFlow();
    }

    public Token ForceRefresh() {
        CheckClientId();
        var t = store.Load();
        if (t != null) t = TryRefresh(t);
        if (t != null && Validate(t)) return t;
        return DeviceFlow();
    }

    void CheckClientId() {
        if (clientId == "" || clientId.StartsWith("REPLACE")) {
            say("No Twitch client_id set. Register a Twitch application (public client) and put client_id = ... in config.ini.");
            throw new InvalidOperationException("Twitch client_id is not configured.");
        }
    }

    // Returns the refreshed (and saved) token, or null if the refresh token is rejected.
    Token TryRefresh(Token old) {
        if (old.RefreshToken == "") return null;
        var form = new Dictionary<string, string>();
        form["grant_type"] = "refresh_token";
        form["refresh_token"] = old.RefreshToken;
        form["client_id"] = clientId;
        int status;
        string body = http.PostForm(TokenUrl, form, out status);
        if (status == 400 || status == 401) return null;
        if (status != 200) throw new IOException("Twitch token refresh failed (HTTP " + status + ").");
        var t = ParseToken(body);
        t.Login = old.Login;
        store.Save(t);   // one-time-use refresh token: persist before anything else
        return t;
    }

    bool Validate(Token t) {
        int status;
        string body = http.Get(ValidateUrl, t.AccessToken, out status);
        if (status == 401) return false;
        if (status != 200) throw new IOException("Twitch token validation failed (HTTP " + status + ").");
        var d = Json.Parse(body);
        t.Login = Json.Str(d, "login");
        store.Save(t);
        return true;
    }

    Token DeviceFlow() {
        var form = new Dictionary<string, string>();
        form["client_id"] = clientId;
        form["scopes"] = Scopes;
        int status;
        string body = http.PostForm(DeviceUrl, form, out status);
        if (status != 200) throw new IOException("Twitch device code request failed (HTTP " + status + "): " + Message(body));
        var d = Json.Parse(body);
        string deviceCode = Json.Str(d, "device_code"), userCode = Json.Str(d, "user_code"), uri = Json.Str(d, "verification_uri");
        int interval = Math.Max(1, Json.Num(d, "interval", 5)), expires = Json.Num(d, "expires_in", 1800);
        if (AllowBrowser) {
            say("Sign in to Twitch: open " + uri + " and enter code " + userCode);
            OpenUrl(uri);
        } else {
            say("Twitch sign-in needed: go to " + uri + " and enter " + userCode);
        }
        int waited = 0;
        while (waited < expires) {
            sleepSeconds(interval);
            waited += interval;
            var p = new Dictionary<string, string>();
            p["client_id"] = clientId;
            p["scopes"] = Scopes;
            p["device_code"] = deviceCode;
            p["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code";
            string r;
            try { r = http.PostForm(TokenUrl, p, out status); }
            catch (IOException) { continue; }       // transient network failure: retry next interval
            catch (WebException) { continue; }
            if (status == 200) {
                var t = ParseToken(r);
                store.Save(t);
                if (!Validate(t)) throw new IOException("Twitch rejected the new token.");
                return t;
            }
            string msg = Message(r);
            if (msg.IndexOf("authorization_pending", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (msg.IndexOf("slow_down", StringComparison.OrdinalIgnoreCase) >= 0) { interval += 5; continue; }
            throw new IOException("Twitch sign-in failed (HTTP " + status + "): " + msg);
        }
        throw new TimeoutException(AllowBrowser ? "Twitch sign-in timed out; run the bot again to get a new code."
            : "Twitch sign-in code expired; a new code follows.");
    }

    Token ParseToken(string body) {
        var d = Json.Parse(body);
        var t = new Token();
        t.AccessToken = Json.Str(d, "access_token");
        t.RefreshToken = Json.Str(d, "refresh_token");
        t.ExpiresUtc = now().AddSeconds(Json.Num(d, "expires_in", 0));
        if (t.AccessToken == "") throw new IOException("Twitch reply had no access token.");
        return t;
    }

    static string Message(string body) { return Json.Str(Json.Parse(body), "message"); }
}
