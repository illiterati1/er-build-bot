// Tests for TwitchAuth / TokenStore with a scripted fake HTTP layer.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

class FakeHttp : IHttp {
    public class Resp { public int Status; public string Body; }
    public Dictionary<string, Queue<Resp>> Script = new Dictionary<string, Queue<Resp>>();
    public List<string> Calls = new List<string>();
    public List<IDictionary<string, string>> Forms = new List<IDictionary<string, string>>();
    public List<string> Bearers = new List<string>();
    public List<string> Methods = new List<string>();
    public List<string> Bodies = new List<string>();

    public void On(string url, int status, string body) {
        if (!Script.ContainsKey(url)) Script[url] = new Queue<Resp>();
        Script[url].Enqueue(new Resp { Status = status, Body = body });
    }
    public int Count(string url) { return Calls.Count(c => c == url); }
    string Next(string url, out int status) {
        Calls.Add(url);
        if (Script.ContainsKey(url) && Script[url].Count > 0 && Script[url].Peek().Status == -1) { Script[url].Dequeue(); throw new IOException("net down"); }
        if (!Script.ContainsKey(url) || Script[url].Count == 0) throw new Exception("unscripted call " + url);
        var r = Script[url].Dequeue();
        status = r.Status;
        return r.Body;
    }
    public string PostForm(string url, IDictionary<string, string> form, out int status) {
        Forms.Add(form);
        return Next(url, out status);
    }
    public string Get(string url, string bearer, out int status) {
        Bearers.Add(bearer);
        return Next(url, out status);
    }
    public string Request(string method, string url, string bearer, string jsonBody, out int status) {
        Methods.Add(method);
        Bearers.Add(bearer);
        Bodies.Add(jsonBody);
        return Next(url, out status);
    }
}

public static class AuthTests {
    const string Dev = "https://id.twitch.tv/oauth2/device";
    const string Tok = "https://id.twitch.tv/oauth2/token";
    const string Val = "https://id.twitch.tv/oauth2/validate";
    static readonly DateTime Now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

    static string TmpPath() { return Path.Combine(Path.GetTempPath(), "erbb-" + Guid.NewGuid().ToString("N") + ".json"); }

    static void ScriptDevice(FakeHttp h, int pendings) {
        h.On(Dev, 200, "{\"device_code\":\"DEVCODE\",\"expires_in\":1800,\"interval\":5,\"user_code\":\"ABCDEFGH\",\"verification_uri\":\"https://www.twitch.tv/activate?device-code=ABCDEFGH\"}");
        for (int i = 0; i < pendings; i++) h.On(Tok, 400, "{\"status\":400,\"message\":\"authorization_pending\"}");
        h.On(Tok, 200, "{\"access_token\":\"ACCESS-DEV\",\"expires_in\":14000,\"refresh_token\":\"REFRESH-DEV\",\"scope\":[\"chat:read\",\"chat:edit\"],\"token_type\":\"bearer\"}");
        h.On(Val, 200, "{\"client_id\":\"cid\",\"login\":\"streamer\",\"scopes\":[\"chat:read\",\"chat:edit\"],\"user_id\":\"1\",\"expires_in\":14000}");
    }

    static TwitchAuth Make(FakeHttp h, TokenStore s, List<string> said, List<int> sleeps) {
        var a = new TwitchAuth(h, s, "cid", delegate(string m) { said.Add(m); }, delegate(int n) { sleeps.Add(n); }, delegate() { return Now; });
        a.OpenUrl = delegate(string u) { };
        return a;
    }

    public static void Test_Auth_DeviceFlowHappyPath() {
        var h = new FakeHttp(); ScriptDevice(h, 2);
        var said = new List<string>(); var sleeps = new List<int>();
        string path = TmpPath(); var store = new TokenStore(path);
        try {
            var t = Make(h, store, said, sleeps).GetValidToken();
            T.Eq("ACCESS-DEV", t.AccessToken, "access");
            T.Eq("REFRESH-DEV", t.RefreshToken, "refresh");
            T.Eq("streamer", t.Login, "login");
            T.Eq(Now.AddSeconds(14000), t.ExpiresUtc, "expiry");
            T.True(said.Any(m => m.Contains("ABCDEFGH")), "say got user code");
            T.Eq(3, sleeps.Count, "sleep count");
            T.True(sleeps.All(s => s == 5), "sleeps == interval");
            var saved = store.Load();
            T.Eq("REFRESH-DEV", saved.RefreshToken, "saved refresh");
            T.Eq("streamer", saved.Login, "saved login");
            T.Eq("chat:read chat:edit", h.Forms[0]["scopes"], "scopes");
            T.Eq("urn:ietf:params:oauth:grant-type:device_code", h.Forms[1]["grant_type"], "grant");
            T.Eq("DEVCODE", h.Forms[1]["device_code"], "device_code");
            T.Eq("ACCESS-DEV", h.Bearers[0], "validate bearer");
        } finally { File.Delete(path); }
    }

    public static void Test_Auth_RefreshWhenExpiring() {
        var h = new FakeHttp();
        h.On(Tok, 200, "{\"access_token\":\"ACCESS-NEW\",\"expires_in\":14000,\"refresh_token\":\"REFRESH-NEW\",\"token_type\":\"bearer\"}");
        h.On(Val, 200, "{\"login\":\"streamer\",\"expires_in\":14000}");
        var said = new List<string>(); var sleeps = new List<int>();
        string path = TmpPath(); var store = new TokenStore(path);
        try {
            store.Save(new Token { AccessToken = "ACCESS-OLD", RefreshToken = "REFRESH-OLD", ExpiresUtc = Now.AddMinutes(1), Login = "streamer" });
            var t = Make(h, store, said, sleeps).GetValidToken();
            T.Eq(1, h.Count(Tok), "token endpoint called once");
            T.Eq(0, h.Count(Dev), "no device flow");
            T.Eq("refresh_token", h.Forms[0]["grant_type"], "grant");
            T.Eq("REFRESH-OLD", h.Forms[0]["refresh_token"], "sent old refresh");
            T.True(!h.Forms[0].ContainsKey("client_secret"), "no secret");
            T.Eq("ACCESS-NEW", t.AccessToken, "new access");
            T.Eq("ACCESS-NEW", h.Bearers[0], "validated new token");
            T.Eq("REFRESH-NEW", store.Load().RefreshToken, "new refresh saved");
        } finally { File.Delete(path); }
    }

    public static void Test_Auth_ValidTokenUsedAsIs() {
        var h = new FakeHttp();
        h.On(Val, 200, "{\"login\":\"streamer\",\"expires_in\":9000}");
        string path = TmpPath(); var store = new TokenStore(path);
        try {
            store.Save(new Token { AccessToken = "A", RefreshToken = "R", ExpiresUtc = Now.AddHours(2), Login = "" });
            var t = Make(h, store, new List<string>(), new List<int>()).GetValidToken();
            T.Eq(0, h.Count(Tok), "no refresh");
            T.Eq("streamer", t.Login, "login filled");
        } finally { File.Delete(path); }
    }

    public static void Test_Auth_InvalidRefreshFallsBackToDeviceFlow() {
        var h = new FakeHttp();
        h.On(Tok, 400, "{\"status\":400,\"message\":\"Invalid refresh token\"}");
        ScriptDevice(h, 0);
        var said = new List<string>(); var sleeps = new List<int>();
        string path = TmpPath(); var store = new TokenStore(path);
        try {
            store.Save(new Token { AccessToken = "ACCESS-OLD", RefreshToken = "REFRESH-OLD", ExpiresUtc = Now.AddMinutes(-10), Login = "x" });
            var t = Make(h, store, said, sleeps).GetValidToken();
            T.Eq(1, h.Count(Dev), "device flow ran");
            T.Eq("ACCESS-DEV", t.AccessToken, "new token");
            T.Eq("REFRESH-DEV", store.Load().RefreshToken, "saved");
        } finally { File.Delete(path); }
    }

    public static void Test_Auth_NoBrowserMidRun() {
        foreach (bool allow in new[] { true, false }) {
            var h = new FakeHttp();
            ScriptDevice(h, 0);
            var said = new List<string>(); var sleeps = new List<int>();
            string path = TmpPath(); var store = new TokenStore(path);
            try {
                var a = Make(h, store, said, sleeps);
                int opened = 0;
                a.OpenUrl = delegate(string u) { opened++; };
                a.AllowBrowser = allow;
                a.GetValidToken();
                T.Eq(allow ? 1 : 0, opened, "browser opened = " + allow);
                T.True(said.Any(m => m.Contains("ABCDEFGH") && m.Contains("https://www.twitch.tv/activate")), "url and code printed");
                if (!allow) T.True(said.Any(m => m.StartsWith("Twitch sign-in needed")), "marked");
            } finally { File.Delete(path); }
        }
    }

    public static void Test_Auth_ForceRefreshReplacesToken() {
        var h = new FakeHttp();
        h.On(Tok, 200, "{\"access_token\":\"ACCESS-NEW\",\"expires_in\":14000,\"refresh_token\":\"REFRESH-NEW\"}");
        h.On(Val, 200, "{\"login\":\"streamer\",\"expires_in\":14000}");
        string path = TmpPath(); var store = new TokenStore(path);
        try {
            store.Save(new Token { AccessToken = "A", RefreshToken = "R", ExpiresUtc = Now.AddHours(3), Login = "streamer" });
            var t = Make(h, store, new List<string>(), new List<int>()).ForceRefresh();
            T.Eq("ACCESS-NEW", t.AccessToken, "forced");
            T.Eq("REFRESH-NEW", store.Load().RefreshToken, "saved");
        } finally { File.Delete(path); }
    }

    public static void Test_TokenStore_SaveIsAtomic() {
        string path = TmpPath(); var store = new TokenStore(path);
        try {
            T.True(store.Load() == null, "missing file loads null");
            File.WriteAllText(path + ".tmp", "{garbage");  // crash leftover
            T.True(store.Load() == null, "leftover tmp alone does not break Load");
            T.True(!File.Exists(path + ".tmp"), "Load cleans stale tmp");
            File.WriteAllText(path + ".tmp", "{garbage");
            var tok = new Token { AccessToken = "A1", RefreshToken = "R1", ExpiresUtc = Now, Login = "me" };
            store.Save(tok);
            T.True(!File.Exists(path + ".tmp"), "no tmp after first save");
            tok.RefreshToken = "R2";
            store.Save(tok);   // replace existing target
            T.True(!File.Exists(path + ".tmp"), "no tmp after replace");
            File.WriteAllText(path + ".tmp", "{garbage");
            var back = store.Load();
            T.Eq("A1", back.AccessToken, "access round-trip");
            T.Eq("R2", back.RefreshToken, "refresh round-trip");
            T.Eq("me", back.Login, "login round-trip");
            T.Eq(Now, back.ExpiresUtc, "expiry round-trip");
            File.WriteAllText(path, "not json");
            T.True(store.Load() == null, "unparseable loads null");
        } finally { File.Delete(path); File.Delete(path + ".tmp"); }
    }

    public static void Test_Auth_NeverPrintsToken() {
        var h = new FakeHttp();
        h.On(Tok, 400, "{\"status\":400,\"message\":\"Invalid refresh token\"}");
        ScriptDevice(h, 1);
        var said = new List<string>(); var sleeps = new List<int>();
        string path = TmpPath(); var store = new TokenStore(path);
        try {
            store.Save(new Token { AccessToken = "ACCESS-OLD", RefreshToken = "REFRESH-OLD", ExpiresUtc = Now.AddMinutes(-10) });
            Make(h, store, said, sleeps).GetValidToken();
            T.True(said.Count > 0, "said something");
            foreach (var m in said)
                foreach (var secret in new[] { "ACCESS-OLD", "REFRESH-OLD", "ACCESS-DEV", "REFRESH-DEV" })
                    T.True(!m.Contains(secret), "say leaked " + secret);
        } finally { File.Delete(path); }
    }

    public static void Test_Auth_DeviceFlowTimesOut() {
        var h = new FakeHttp();
        h.On(Dev, 200, "{\"device_code\":\"D\",\"expires_in\":10,\"interval\":5,\"user_code\":\"U\",\"verification_uri\":\"https://x\"}");
        for (int i = 0; i < 5; i++) h.On(Tok, 400, "{\"status\":400,\"message\":\"authorization_pending\"}");
        string path = TmpPath();
        try {
            bool threw = false;
            try { Make(h, new TokenStore(path), new List<string>(), new List<int>()).GetValidToken(); }
            catch (Exception) { threw = true; }
            T.True(threw, "gives up");
        } finally { File.Delete(path); }
    }

    public static void Test_TokenStore_PrefersValidTmpAfterCrash() {
        string path = TmpPath(); var store = new TokenStore(path);
        try {
            store.Save(new Token { AccessToken = "A-OLD", RefreshToken = "R-OLD", ExpiresUtc = Now, Login = "me" });
            File.WriteAllText(path + ".tmp", "{\"access_token\":\"A-NEW\",\"refresh_token\":\"R-NEW\",\"login\":\"me\",\"expires_utc\":\"2026-12-19T13:00:00.0000000Z\"}");
            var t = store.Load();
            T.Eq("R-NEW", t.RefreshToken, "tmp preferred");
            T.True(!File.Exists(path + ".tmp"), "tmp promoted");
            T.Eq("R-NEW", new TokenStore(path).Load().RefreshToken, "main now holds new pair");
            File.WriteAllText(path + ".tmp", "{garbage");
            T.Eq("R-NEW", store.Load().RefreshToken, "garbage tmp ignored");
            T.True(!File.Exists(path + ".tmp"), "garbage tmp deleted");
        } finally { File.Delete(path); File.Delete(path + ".tmp"); }
    }

    public static void Test_Auth_DeviceFlowSurvivesNetworkBlip() {
        var h = new FakeHttp();
        h.On(Dev, 200, "{\"device_code\":\"DEVCODE\",\"expires_in\":1800,\"interval\":5,\"user_code\":\"ABCDEFGH\",\"verification_uri\":\"https://x\"}");
        h.On(Tok, -1, null);
        h.On(Tok, 200, "{\"access_token\":\"ACCESS-DEV\",\"expires_in\":14000,\"refresh_token\":\"REFRESH-DEV\"}");
        h.On(Val, 200, "{\"login\":\"streamer\",\"expires_in\":14000}");
        var sleeps = new List<int>();
        string path = TmpPath();
        try {
            var t = Make(h, new TokenStore(path), new List<string>(), sleeps).GetValidToken();
            T.Eq("ACCESS-DEV", t.AccessToken, "signed in after blip");
            T.Eq(2, sleeps.Count, "retried on next interval");
        } finally { File.Delete(path); }
    }
}
public static class AuthDefaultIdTests {
    public static void Test_Auth_BuiltInClientIdIsUsable() {
        T.True(!TwitchAuth.DefaultClientId.StartsWith("REPLACE") && TwitchAuth.DefaultClientId.Length > 10, "real built-in client ID");
    }
}

public static class JsonTests {
    const string Sample = "{\"items\":[{\"id\":\"a\",\"snippet\":{\"text\":\"hi\"}},{\"id\":\"b\"}],\"pollingIntervalMillis\":5000,\"nextPageToken\":\"tok\",\"live\":true}";

    public static void Test_Json_NestedAndMissing() {
        var d = Json.Parse(Sample);
        T.Eq("tok", Json.Str(d, "nextPageToken"), "str");
        T.Eq(5000, Json.Num(d, "pollingIntervalMillis", 1), "num");
        T.True(Json.Bool(d, "live"), "bool");
        var items = Json.Arr(d, "items");
        T.Eq(2, items.Length, "arr len");
        var first = (Dictionary<string, object>)items[0];
        T.Eq("hi", Json.Str(Json.Obj(first, "snippet"), "text"), "nested");
        T.Eq("", Json.Str(d, "nope"), "missing str");
        T.Eq(7, Json.Num(d, "nope", 7), "missing num");
        T.Eq(7, Json.Num(d, "nextPageToken", 7), "mistyped num");
        T.True(!Json.Bool(d, "nope"), "missing bool");
        T.True(!Json.Bool(d, "nextPageToken"), "mistyped bool");
        T.Eq(0, Json.Obj(d, "nope").Count, "missing obj");
        T.Eq(0, Json.Obj(d, "items").Count, "mistyped obj");
        T.Eq(0, Json.Arr(d, "nope").Length, "missing arr");
        T.Eq(0, Json.Arr(d, "live").Length, "mistyped arr");
        T.Eq(0, Json.Parse("<html>junk").Count, "junk");
        T.Eq(0, Json.Parse(null).Count, "null");
        T.Eq(0, Json.Parse("[1,2]").Count, "array root");
        T.Eq("{\"a\":1}", Json.Serialize(new Dictionary<string, object> { { "a", 1 } }), "serialize");
    }

    public static void Test_FakeHttp_Request() {
        var h = new FakeHttp();
        string url = "https://www.googleapis.com/youtube/v3/x?part=snippet";
        h.On(url, 403, "{\"error\":1}");
        int status;
        string body = ((IHttp)h).Request("POST", url, "BEAR", "{\"k\":2}", out status);
        T.Eq(403, status, "status");
        T.Eq("{\"error\":1}", body, "body");
        T.Eq("POST", h.Methods[0], "method");
        T.Eq("{\"k\":2}", h.Bodies[0], "sent body");
        T.Eq("BEAR", h.Bearers[0], "bearer");
        T.Eq(1, h.Count(url), "call recorded");
    }
}
