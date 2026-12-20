using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public static class GoogleAuthTests {
    const string Dev = "https://oauth2.googleapis.com/device/code";
    const string Tok = "https://oauth2.googleapis.com/token";
    const string Secret = "SECRET-XYZ";
    static readonly DateTime Now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

    static string TmpPath() { return Path.Combine(Path.GetTempPath(), "erbb-g-" + Guid.NewGuid().ToString("N") + ".json"); }

    static GoogleAuth Make(FakeHttp h, TokenStore s, List<string> said, List<int> sleeps, bool browser = true) {
        var a = new GoogleAuth(h, s, "cid", Secret, delegate(string m) { said.Add(m); }, delegate(int n) { sleeps.Add(n); }, delegate() { return Now; });
        a.OpenUrl = delegate(string u) { };
        a.AllowBrowser = browser;
        return a;
    }

    static void ScriptDevice(FakeHttp h) {
        h.On(Dev, 200, "{\"device_code\":\"DEVCODE\",\"user_code\":\"ABCD-EFGH\",\"verification_url\":\"https://www.google.com/device\",\"expires_in\":1800,\"interval\":5}");
    }

    public static void Test_Google_DeviceFlowSavesToken() {
        var h = new FakeHttp(); ScriptDevice(h);
        h.On(Tok, 428, "{\"error\":\"authorization_pending\"}");
        h.On(Tok, 403, "{\"error\":\"slow_down\"}");
        h.On(Tok, 200, "{\"access_token\":\"ACCESS-G\",\"expires_in\":3599,\"refresh_token\":\"REFRESH-G\",\"token_type\":\"Bearer\"}");
        var said = new List<string>(); var sleeps = new List<int>();
        string path = TmpPath(); var store = new TokenStore(path);
        try {
            var t = Make(h, store, said, sleeps).GetValidToken();
            T.Eq("ACCESS-G", t.AccessToken, "access");
            T.Eq("REFRESH-G", t.RefreshToken, "refresh");
            T.Eq(Now.AddSeconds(3599), t.ExpiresUtc, "expiry");
            T.Eq("REFRESH-G", store.Load().RefreshToken, "saved");
            T.Eq("https://www.googleapis.com/auth/youtube", h.Forms[0]["scope"], "scope");
            T.Eq("cid", h.Forms[0]["client_id"], "device client id");
            T.Eq(Secret, h.Forms[1]["client_secret"], "secret in poll");
            T.Eq("DEVCODE", h.Forms[1]["device_code"], "device code");
            T.Eq("urn:ietf:params:oauth:grant-type:device_code", h.Forms[1]["grant_type"], "grant");
            T.Eq(3, sleeps.Count, "sleeps");
            T.Eq(5, sleeps[0], "first interval");
            T.Eq(5, sleeps[1], "second interval");
            T.Eq(10, sleeps[2], "slow_down adds 5");
            T.True(said.Any(m => m.Contains("ABCD-EFGH") && m.StartsWith("Sign in to YouTube: open https://www.google.com/device and enter code")), "say");
        } finally { File.Delete(path); }
    }

    public static void Test_Google_RefreshKeepsRefreshToken() {
        var h = new FakeHttp();
        h.On(Tok, 200, "{\"access_token\":\"ACCESS-NEW\",\"expires_in\":3599,\"token_type\":\"Bearer\"}");
        string path = TmpPath(); var store = new TokenStore(path);
        try {
            store.Save(new Token { AccessToken = "OLD", RefreshToken = "REFRESH-OLD", ExpiresUtc = Now.AddMinutes(2) });
            var t = Make(h, store, new List<string>(), new List<int>()).GetValidToken();
            T.Eq("ACCESS-NEW", t.AccessToken, "new access");
            T.Eq("REFRESH-OLD", t.RefreshToken, "kept refresh");
            var saved = store.Load();
            T.Eq("REFRESH-OLD", saved.RefreshToken, "saved refresh");
            T.Eq("ACCESS-NEW", saved.AccessToken, "saved access");
            T.Eq(Now.AddSeconds(3599), saved.ExpiresUtc, "saved expiry");
            T.Eq("refresh_token", h.Forms[0]["grant_type"], "grant");
            T.Eq(Secret, h.Forms[0]["client_secret"], "secret");
            T.Eq("REFRESH-OLD", h.Forms[0]["refresh_token"], "sent refresh");
        } finally { File.Delete(path); }
    }

    public static void Test_Google_ValidTokenNoNetwork() {
        var h = new FakeHttp();
        string path = TmpPath(); var store = new TokenStore(path);
        try {
            store.Save(new Token { AccessToken = "A", RefreshToken = "R", ExpiresUtc = Now.AddMinutes(30) });
            var t = Make(h, store, new List<string>(), new List<int>()).GetValidToken();
            T.Eq("A", t.AccessToken, "same token");
            T.Eq(0, h.Calls.Count, "no http");
        } finally { File.Delete(path); }
    }

    public static void Test_Google_DeadRefreshRunsDeviceFlow() {
        var h = new FakeHttp();
        h.On(Tok, 400, "{\"error\":\"invalid_grant\"}");
        ScriptDevice(h);
        h.On(Tok, 200, "{\"access_token\":\"ACCESS-G\",\"expires_in\":3599,\"refresh_token\":\"REFRESH-G\"}");
        string path = TmpPath(); var store = new TokenStore(path);
        try {
            store.Save(new Token { AccessToken = "OLD", RefreshToken = "DEAD", ExpiresUtc = Now.AddMinutes(-10) });
            var t = Make(h, store, new List<string>(), new List<int>()).GetValidToken();
            T.Eq(1, h.Count(Dev), "device flow ran");
            T.Eq("REFRESH-G", store.Load().RefreshToken, "saved new");
            T.Eq("ACCESS-G", t.AccessToken, "access");
        } finally { File.Delete(path); }
    }

    public static void Test_Google_AccessDeniedThrows() {
        var h = new FakeHttp(); ScriptDevice(h);
        h.On(Tok, 403, "{\"error\":\"access_denied\"}");
        string path = TmpPath();
        try {
            string msg = "";
            try { Make(h, new TokenStore(path), new List<string>(), new List<int>()).GetValidToken(); }
            catch (IOException e) { msg = e.Message; }
            T.True(msg.Contains("YouTube sign-in was declined"), "declined: " + msg);
        } finally { File.Delete(path); }
    }

    public static void Test_Google_ExpiredTokenTimesOut() {
        var h = new FakeHttp(); ScriptDevice(h);
        h.On(Tok, 400, "{\"error\":\"expired_token\"}");
        string path = TmpPath();
        try {
            bool timedOut = false;
            try { Make(h, new TokenStore(path), new List<string>(), new List<int>()).GetValidToken(); }
            catch (TimeoutException) { timedOut = true; }
            T.True(timedOut, "timeout");
        } finally { File.Delete(path); }
        // Mid-run (no browser) the bot reconnects and prints a fresh code, so the message must not say "run the bot again".
        var h2 = new FakeHttp(); ScriptDevice(h2);
        h2.On(Tok, 400, "{\"error\":\"expired_token\"}");
        string path2 = TmpPath();
        try {
            string msg = "";
            try { Make(h2, new TokenStore(path2), new List<string>(), new List<int>(), false).GetValidToken(); }
            catch (TimeoutException e) { msg = e.Message; }
            T.Eq("YouTube sign-in code expired; a new code follows.", msg, "mid-run text");
        } finally { File.Delete(path2); }
    }

    public static void Test_Google_MissingSecretFailsFast() {
        var h = new FakeHttp();
        var said = new List<string>();
        var a = new GoogleAuth(h, new TokenStore(TmpPath()), "cid", "", delegate(string m) { said.Add(m); }, delegate(int n) { });
        bool threw = false;
        try { a.GetValidToken(); } catch (InvalidOperationException) { threw = true; }
        T.True(threw, "threw");
        T.True(said.Any(m => m.Contains("youtube_client_id and youtube_client_secret")), "message");
        T.Eq(0, h.Calls.Count, "no http");
    }

    public static void Test_Google_SecretNeverSaid() {
        var h = new FakeHttp(); ScriptDevice(h);
        h.On(Tok, 200, "{\"access_token\":\"ACCESS-G\",\"expires_in\":3599,\"refresh_token\":\"REFRESH-G\"}");
        var said = new List<string>();
        string path = TmpPath();
        try {
            Make(h, new TokenStore(path), said, new List<int>(), false).GetValidToken();
            T.True(said.Count > 0, "said something");
            T.True(said.All(m => !m.Contains(Secret) && !m.Contains("ACCESS-G") && !m.Contains("REFRESH-G") && !m.Contains("DEVCODE")), "no secrets");
            T.True(said.Any(m => m.StartsWith("YouTube sign-in needed: go to ")), "no-browser text");
        } finally { File.Delete(path); }
    }

    public static void Test_Google_InvalidClientClearError() {
        var h = new FakeHttp();
        h.On(Tok, 401, "{\"error\":\"invalid_client\"}");
        string path = TmpPath(); var store = new TokenStore(path);
        try {
            store.Save(new Token { AccessToken = "OLD", RefreshToken = "R", ExpiresUtc = Now.AddMinutes(-10) });
            string msg = "";
            try { Make(h, store, new List<string>(), new List<int>()).GetValidToken(); }
            catch (IOException e) { msg = e.Message; }
            T.Eq("Google rejected youtube_client_id / youtube_client_secret; check them in config.ini.", msg, "message");
            T.Eq(0, h.Count(Dev), "no device flow");
        } finally { File.Delete(path); }
    }
}
