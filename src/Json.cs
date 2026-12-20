// Shared JSON helpers over JavaScriptSerializer. Missing or mistyped keys never throw.
using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

public static class Json {
    public static Dictionary<string, object> Parse(string body) {
        try {
            var d = new JavaScriptSerializer().DeserializeObject(body) as Dictionary<string, object>;
            if (d != null) return d;
        } catch (Exception) { }
        return new Dictionary<string, object>();
    }

    public static string Str(Dictionary<string, object> d, string key) {
        object v;
        return d.TryGetValue(key, out v) && v != null ? v.ToString() : "";
    }

    public static int Num(Dictionary<string, object> d, string key, int dflt) {
        object v;
        int n;
        if (d.TryGetValue(key, out v) && v != null && int.TryParse(v.ToString(), out n)) return n;
        return dflt;
    }

    public static Dictionary<string, object> Obj(Dictionary<string, object> d, string key) {
        object v;
        if (d.TryGetValue(key, out v)) {
            var o = v as Dictionary<string, object>;
            if (o != null) return o;
        }
        return new Dictionary<string, object>();
    }

    public static object[] Arr(Dictionary<string, object> d, string key) {
        object v;
        if (d.TryGetValue(key, out v)) {
            var a = v as object[];
            if (a != null) return a;
            var l = v as System.Collections.IList;
            if (l != null) { var r = new object[l.Count]; l.CopyTo(r, 0); return r; }
        }
        return new object[0];
    }

    public static bool Bool(Dictionary<string, object> d, string key) {
        object v;
        return d.TryGetValue(key, out v) && v is bool && (bool)v;
    }

    public static string Serialize(object o) { return new JavaScriptSerializer().Serialize(o); }
}
