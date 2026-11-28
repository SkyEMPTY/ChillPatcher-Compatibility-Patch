using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ChillPatcher.NeteaseFix
{
    [BepInPlugin("com.chillpatcher.neteasefix", "NetEase Favorites Fix", "1.0.0")]
    public class NeteaseFixPlugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        private static int _tagFixCount;
        private const int ChunkSize = 800;
        private const string UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36";

        private void Awake()
        {
            Log = Logger;
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
            Log.LogInfo("[NeteaseFix] loaded (chunk size " + ChunkSize + ")");
            try { var go = new GameObject("ChillPatcherQueueRestore"); UnityEngine.Object.DontDestroyOnLoad(go); go.AddComponent<QueueRestoreRunner>(); } catch (Exception ex) { Log.LogWarning("[NeteaseFix] queue runner create failed: " + ex.Message); }

        }

        private float _nextRetry;
        private int _retryTries;

        private void Update()
        {
            if (Time.time < _nextRetry) return;
            _nextRetry = Time.time + 3f;
            if (_retryTries++ > 80) return;
            try
            {
                if (_retryTries == 1) Log.LogInfo("[NeteaseFix] queue restore retry started");
                var mgrType = Type.GetType("ChillPatcher.UIFramework.Music.PlaybackStateManager, ChillPatcher");
                if (mgrType == null) return;
                var instProp = mgrType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var inst = instProp == null ? null : instProp.GetValue(null, null);
                if (inst == null) return;
                var getSaved = mgrType.GetMethod("GetSavedSongUUID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var saved = getSaved == null ? null : getSaved.Invoke(inst, null) as string;
                if (string.IsNullOrEmpty(saved)) { _retryTries = 999; return; }

                var qmType = Type.GetType("ChillPatcher.UIFramework.Music.PlayQueueManager, ChillPatcher");
                var qmProp = qmType == null ? null : qmType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var qm = qmProp == null ? null : qmProp.GetValue(null, null);
                var qProp = qm == null ? null : qmType.GetProperty("Queue", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var queue = qProp == null ? null : qProp.GetValue(qm, null) as System.Collections.ICollection;
                if (queue != null && queue.Count > 0) { _retryTries = 999; return; }

                var svcType = Type.GetType("Bulbul.MusicService, Assembly-CSharp");
                var curProp = svcType == null ? null : svcType.GetProperty("CurrentInstance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var svc = curProp == null ? null : curProp.GetValue(null, null);
                var listProp = svc == null ? null : svc.GetType().GetProperty("AllMusicList", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var list = listProp == null ? null : listProp.GetValue(svc, null);
                if (list == null) return;

                var tryRestore = mgrType.GetMethod("TryRestoreQueueAndHistory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (tryRestore == null) return;
                var ok = (bool)tryRestore.Invoke(inst, new object[] { list });
                var q2 = qProp == null ? null : qProp.GetValue(qm, null) as System.Collections.ICollection;
                if (ok && q2 != null && q2.Count > 0)
                {
                    Log.LogInfo("[NeteaseFix] queue restore retry succeeded, items=" + q2.Count);
                    _retryTries = 999;
                }
            }
            catch (Exception e) { Log.LogDebug("[NeteaseFix] queue retry: " + e.Message); }
        }
        public static object GetLikeSongsFixed(object self, bool getAll)
        {
            try
            {
                var t = self.GetType();
                var songInfoType = t.GetNestedType("SongInfo", BindingFlags.Public | BindingFlags.NonPublic);
                if (songInfoType == null) return NativeGetLikeSongs(t, null, getAll);
                try
                {
                    var um = t.GetMethod("GetUserPlaylists", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (um != null)
                    {
                        var resp = um.Invoke(self, new object[] { 200, 0 });
                        if (resp != null)
                        {
                            var pp = resp.GetType().GetProperty("Playlists");
                            var pls = pp == null ? null : pp.GetValue(resp, null) as IEnumerable;
                            int n = 0;
                            if (pls != null) foreach (var p in pls)
                            {
                                n++;
                                var pt = p.GetType();
                                Log.LogInfo("[NeteaseFix] user playlist " + pt.GetProperty("Id").GetValue(p, null) + " | " + pt.GetProperty("Name").GetValue(p, null) + " | songs=" + pt.GetProperty("SongCount").GetValue(p, null));
                            }
                            Log.LogInfo("[NeteaseFix] user playlists count=" + n);
                        }
                    }
                }
                catch (Exception ue) { Log.LogWarning("[NeteaseFix] GetUserPlaylists failed: " + ue.Message); }
                var ids = GetLikeIds(self);
                Log.LogInfo("[NeteaseFix] GetLikeSongsFixed ids=" + ids.Count + " getAll=" + getAll);
                if (ids.Count > ChunkSize)
                {
                    var list = FetchSongs(ids, songInfoType);
                    if (list != null && list.Count > 0) { Log.LogInfo("[NeteaseFix] favorites fetched: " + list.Count + "/" + ids.Count); return list; }
                }
            }
            catch (Exception e) { Log.LogError("[NeteaseFix] GetLikeSongsFixed failed: " + e.Message); }
            try { return NativeGetLikeSongs(self.GetType(), self.GetType().GetNestedType("SongInfo", BindingFlags.Public | BindingFlags.NonPublic), getAll); }
            catch { return null; }
        }

        public static object GetPlaylistDetailFixed(object self, long playlistId)
        {
            try
            {
                var t = self.GetType();
                var detailType = t.GetNestedType("PlaylistDetail", BindingFlags.Public | BindingFlags.NonPublic);
                var songInfoType = t.GetNestedType("SongInfo", BindingFlags.Public | BindingFlags.NonPublic);
                if (detailType == null || songInfoType == null) return null;

                var jo = HttpGet("https://music.163.com/api/v6/playlist/detail?id=" + playlistId);
                var pl = jo["playlist"] as JObject;
                if (pl == null) { Log.LogWarning("[NeteaseFix] playlist detail null: " + playlistId); return null; }

                var ids = new List<long>();
                var tids = pl["trackIds"] as JArray;
                if (tids != null) foreach (var x in tids) ids.Add(ToLong(x["id"]));
                Log.LogInfo("[NeteaseFix] playlist " + playlistId + " trackIds=" + ids.Count);

                IList songs = ids.Count > 0 ? FetchSongs(ids, songInfoType) : (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(songInfoType));

                var detail = Activator.CreateInstance(detailType);
                Set(detailType, detail, "Id", ToLong(pl["id"]));
                Set(detailType, detail, "Name", ToStr(pl["name"]));
                Set(detailType, detail, "SongCount", (int)ToDouble(pl["trackCount"]));
                Set(detailType, detail, "CoverUrl", ToStr(pl["coverImgUrl"]));
                var creator = pl["creator"] as JObject;
                if (creator != null) Set(detailType, detail, "CreatorId", ToLong(creator["userId"]));
                Set(detailType, detail, "Songs", songs);
                Log.LogInfo("[NeteaseFix] playlist '" + ToStr(pl["name"]) + "' songs=" + songs.Count);
                return detail;
            }
            catch (Exception e) { Log.LogError("[NeteaseFix] GetPlaylistDetailFixed failed: " + e.Message); return null; }
        }

        public static void EnsurePlaylistTag(object music, string tag, object registry, string moduleId)
        {
            try
            {
                if (music == null || registry == null || string.IsNullOrEmpty(tag)) return;
                var t = music.GetType();
                var tagIdsProp = t.GetProperty("TagIds");
                var list = tagIdsProp == null ? null : tagIdsProp.GetValue(music, null) as IList<string>;
                if (list == null)
                {
                    list = new List<string>();
                    if (tagIdsProp != null) tagIdsProp.SetValue(music, list, null);
                }
                var legacyProp = t.GetProperty("TagId");
                var legacy = legacyProp == null ? null : legacyProp.GetValue(music, null) as string;
                if (!string.IsNullOrEmpty(legacy) && !list.Contains(legacy)) list.Add(legacy);
                if (!list.Contains(tag)) list.Add(tag);
                var reg = registry.GetType().GetMethod("RegisterMusic");
                if (reg != null) reg.Invoke(registry, new object[] { music, moduleId });
                if (++_tagFixCount % 100 == 1) Log.LogInfo("[NeteaseFix] playlist tag fixes=" + _tagFixCount);
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] EnsurePlaylistTag failed: " + e.Message); }
        }

        public static void FixOverlap(object topIconsObj, object rightIconsObj)
        {
            try
            {
                FixTopIcons(topIconsObj);
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] FixOverlap failed: " + e.Message); }
        }

        private static void FixTopIcons(object obj)
        {
            var go = obj as UnityEngine.GameObject;
            if (go == null) return;
            var lg = go.GetComponent<UnityEngine.UI.LayoutGroup>();
            if (lg != null) lg.enabled = false;
            int n = go.transform.childCount;
            Log.LogInfo("[NeteaseFix] FixTopIcons children=" + n);
            for (int i = 0; i < n; i++)
            {
                var c = go.transform.GetChild(i);
                var rt = c as UnityEngine.RectTransform;
                if (rt == null) continue;
                int col = i < 4 ? 0 : 1;
                int row = i < 4 ? i : i - 4;
                rt.anchoredPosition = new UnityEngine.Vector2(44f - col * 88f, -44f - row * 90.6f);
                Log.LogInfo("[NeteaseFix]   " + c.name + " -> " + rt.anchoredPosition.ToString());
            }
        }

        private static void DumpChildren(string label, object obj)
        {
            var go = obj as UnityEngine.GameObject;
            if (go == null) { Log.LogWarning("[NeteaseFix] " + label + " null"); return; }
            Log.LogInfo("[NeteaseFix] " + label + " children=" + go.transform.childCount);
            for (int i = 0; i < go.transform.childCount; i++)
            {
                var c = go.transform.GetChild(i);
                var rt = c as UnityEngine.RectTransform;
                Log.LogInfo("[NeteaseFix]   " + label + "[" + i + "] " + c.name + " active=" + c.gameObject.activeSelf + " pos=" + (rt == null ? "?" : rt.anchoredPosition.ToString()));
            }
        }

        private static void LogButton(string name)
        {
            var all = UnityEngine.Resources.FindObjectsOfTypeAll<UnityEngine.Transform>();
            foreach (var tr in all)
            {
                if (tr == null || tr.name != name) continue;
                var rt = tr as UnityEngine.RectTransform;
                Log.LogInfo("[NeteaseFix] BTN " + name + " parent=" + (tr.parent == null ? "" : tr.parent.name) + " active=" + tr.gameObject.activeInHierarchy + " pos=" + (rt == null ? "?" : rt.anchoredPosition.ToString()));
            }
        }

        private static void FixOne(string label, object obj)
        {
            var go = obj as UnityEngine.GameObject;
            if (go == null) return;
            var vlg = go.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            var hlg = go.GetComponent<UnityEngine.UI.HorizontalLayoutGroup>();
            if (vlg != null)
            {
                float old = vlg.spacing;
                if (vlg.spacing < 14f) vlg.spacing = 14f;
                var rt = go.GetComponent<UnityEngine.RectTransform>();
                if (rt != null) UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
                Log.LogInfo("[NeteaseFix] " + label + " spacing " + old + " -> " + vlg.spacing);
            }
            if (hlg != null)
            {
                float old = hlg.spacing;
                if (hlg.spacing < 14f) hlg.spacing = 14f;
                var rt = go.GetComponent<UnityEngine.RectTransform>();
                if (rt != null) UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
                Log.LogInfo("[NeteaseFix] " + label + " h-spacing " + old + " -> " + hlg.spacing);
            }
        }

        public static object GetSongLyricFixed(object self, long songId)
        {
            try
            {
                var jo = HttpGet("https://music.163.com/api/song/lyric?id=" + songId + "&lv=1&kv=1&tv=-1");
                var lrc = jo["lrc"] as JObject;
                if (lrc == null) return "";
                var ly = lrc["lyric"];
                var text = ly == null ? "" : ly.ToString();
                Log.LogInfo("[NeteaseFix] lyric " + songId + " len=" + text.Length);
                return text;
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] lyric failed " + songId + ": " + e.Message); return ""; }
        }

        public static object GetQQLyricFixed(object self, string songMid)
        {
            try
            {
                var url = "https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?songmid=" + Uri.EscapeDataString(songMid) + "&format=json&nobase64=1";
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Referer = "https://y.qq.com/";
                req.UserAgent = UA;
                req.Timeout = 30000;
                string json;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) json = sr.ReadToEnd();
                var jo = JObject.Parse(json);
                var ly = jo["lyric"];
                var text = ly == null ? "" : System.Net.WebUtility.HtmlDecode(ly.ToString());
                Log.LogInfo("[NeteaseFix] qq lyric " + songMid + " len=" + text.Length + " b64=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).Length);
                return Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] qq lyric failed " + songMid + ": " + e.Message); return ""; }
        }

        public static object EmptyUnitObservable()
        {
            return EmptyObservable("R3.Unit");
        }

        public static object EmptyFloatObservable()
        {
            return EmptyObservable("System.Single");
        }

        private static object EmptyObservable(string typeName)
        {
            try
            {
                var r3 = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "R3");
                if (r3 == null) { var r3t = Type.GetType("R3.Observable, R3"); if (r3t != null) r3 = r3t.Assembly; }
                if (r3 == null) return null;
                var obs = r3.GetType("R3.Observable");
                var elem = r3.GetType(typeName) ?? Type.GetType(typeName + ", " + (typeName.StartsWith("System.") ? "mscorlib" : "R3"));
                var mi = obs.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(m => m.Name == "Empty" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
                return mi == null ? null : mi.MakeGenericMethod(elem).Invoke(null, null);
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] empty observable failed: " + e.Message); return null; }
        }

        public static bool SkipPomodoroCompat(object self)
        {
            try
            {
                var svc = ResolvePomodoroService(self);
                var timer = GetInstanceField(svc, "_pomodoroTimerService");
                if (timer == null) return false;
                var m = timer.GetType().GetMethod("SkipTimer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (m == null) return false;
                m.Invoke(timer, null);
                Log.LogInfo("[NeteaseFix] pomodoro skip");
                return true;
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] pomodoro skip failed: " + e.Message); return false; }
        }

        public static bool ResetPomodoroCompat(object self)
        {
            try
            {
                var svc = ResolvePomodoroService(self);
                var timer = GetInstanceField(svc, "_pomodoroTimerService");
                if (timer == null) return false;
                var m = timer.GetType().GetMethod("ResetTimer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (m == null) return false;
                m.Invoke(timer, null);
                Log.LogInfo("[NeteaseFix] pomodoro reset");
                return true;
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] pomodoro reset failed: " + e.Message); return false; }
        }

        private static object ResolvePomodoroService(object self)
        {
            var m = self.GetType().GetMethod("ResolvePomodoroService", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            return m == null ? null : m.Invoke(null, null);
        }

        private static object GetInstanceField(object obj, string name)
        {
            if (obj == null) return null;
            var f = obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return f == null ? null : f.GetValue(obj);
        }

        private static List<long> GetLikeIds(object self)
        {
            var ids = new List<long>();
            var mi = self.GetType().GetMethod("GetLikeList", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (mi == null) return ids;
            var o = mi.Invoke(self, null);
            var en = o as IEnumerable;
            if (en != null) foreach (var x in en) ids.Add(Convert.ToInt64(x));
            return ids;
        }

        private static object NativeGetLikeSongs(Type bridgeType, Type songInfoType, bool getAll)
        {
            var mi = bridgeType.GetMethod("NeteaseGetLikeSongs", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (mi == null) return null;
            var ptr = (IntPtr)mi.Invoke(null, new object[] { getAll ? 1 : 0 });
            if (ptr == IntPtr.Zero) return null;
            string json;
            try { json = Marshal.PtrToStringAnsi(ptr); }
            finally
            {
                var free = bridgeType.GetMethod("NeteaseFreeString", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (free != null) free.Invoke(null, new object[] { ptr });
            }
            if (string.IsNullOrEmpty(json)) return null;
            if (songInfoType == null) return null;
            return JsonConvert.DeserializeObject(json, typeof(List<>).MakeGenericType(songInfoType));
        }

        private static IList FetchSongs(List<long> ids, Type songInfoType)
        {
            var result = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(songInfoType));
            for (int start = 0; start < ids.Count; start += ChunkSize)
            {
                int count = Math.Min(ChunkSize, ids.Count - start);
                var c = "[" + string.Join(",", ids.Skip(start).Take(count).Select(id => "{\"id\":" + id + "}").ToArray()) + "]";
                var jo = HttpPost("https://music.163.com/api/v3/song/detail", "c=" + Uri.EscapeDataString(c));
                var songs = jo["songs"] as JArray;
                if (songs == null) continue;
                foreach (var s in songs)
                {
                    var si = Activator.CreateInstance(songInfoType);
                    Set(songInfoType, si, "Id", (long)ToDouble(s["id"]));
                    Set(songInfoType, si, "Name", ToStr(s["name"]));
                    Set(songInfoType, si, "Duration", ToDouble(s["dt"]) / 1000.0);
                    var ar = s["ar"] as JArray;
                    var artists = new List<string>();
                    if (ar != null) foreach (var a in ar) artists.Add(ToStr(a["name"]));
                    Set(songInfoType, si, "Artists", artists);
                    var al = s["al"];
                    if (al != null)
                    {
                        Set(songInfoType, si, "Album", ToStr(al["name"]));
                        Set(songInfoType, si, "AlbumId", (long)ToDouble(al["id"]));
                        Set(songInfoType, si, "CoverUrl", ToStr(al["picUrl"]));
                    }
                    result.Add(si);
                }
                Log.LogInfo("[NeteaseFix] song chunk " + (start / ChunkSize + 1) + ": " + result.Count);
            }
            return result;
        }

        private static JObject HttpGet(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Referer = "https://music.163.com/";
            req.UserAgent = UA;
            req.Timeout = 30000;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return JObject.Parse(sr.ReadToEnd());
        }

        private static JObject HttpPost(string url, string body)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/x-www-form-urlencoded";
            req.Referer = "https://music.163.com/";
            req.UserAgent = UA;
            req.Timeout = 30000;
            var bytes = Encoding.UTF8.GetBytes(body);
            using (var rs = req.GetRequestStream()) rs.Write(bytes, 0, bytes.Length);
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return JObject.Parse(sr.ReadToEnd());
        }

        private static void Set(Type t, object obj, string prop, object value)
        {
            var p = t.GetProperty(prop);
            if (p != null && value != null) p.SetValue(obj, value, null);
        }

        private static long ToLong(JToken t) { if (t == null) return 0; long v; return long.TryParse(t.ToString(), out v) ? v : 0; }
        private static double ToDouble(JToken t) { if (t == null) return 0; double v; return double.TryParse(t.ToString(), out v) ? v : 0; }
        private static string ToStr(JToken t) { return t == null ? "" : t.ToString(); }
    }
    public class QueueRestoreRunner : MonoBehaviour
    {
        private float _next;
        private int _tries;

        private void Update()
        {
            if (Time.time < _next) return;
            _next = Time.time + 1f;
            if (_tries++ > 240) { enabled = false; return; }
            try
            {
                if (TryRestoreOnce())
                {
                    NeteaseFixPlugin.Log.LogInfo("[NeteaseFix] queue restore runner succeeded");
                    enabled = false;
                }
            }
            catch (Exception e) { NeteaseFixPlugin.Log.LogDebug("[NeteaseFix] queue runner: " + e.Message); }
        }

        private bool TryRestoreOnce()
        {
            var mgrType = Type.GetType("ChillPatcher.UIFramework.Music.PlaybackStateManager, ChillPatcher");
            if (mgrType == null) return false;
            var instProp = mgrType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            var inst = instProp == null ? null : instProp.GetValue(null, null);
            if (inst == null) return false;
            var getSaved = mgrType.GetMethod("GetSavedSongUUID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var saved = getSaved == null ? null : getSaved.Invoke(inst, null) as string;
            if (string.IsNullOrEmpty(saved)) { enabled = false; return false; }

            var qmType = Type.GetType("ChillPatcher.UIFramework.Music.PlayQueueManager, ChillPatcher");
            var qmProp = qmType == null ? null : qmType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            var qm = qmProp == null ? null : qmProp.GetValue(null, null);
            var qProp = qm == null ? null : qmType.GetProperty("Queue", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var queue = qProp == null ? null : qProp.GetValue(qm, null) as System.Collections.ICollection;
            if (queue != null && queue.Count > 0) return true;

            var svcType = Type.GetType("Bulbul.MusicService, Assembly-CSharp");
            var curProp = svcType == null ? null : svcType.GetProperty("CurrentInstance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            var svc = curProp == null ? null : curProp.GetValue(null, null);
            var listProp = svc == null ? null : svc.GetType().GetProperty("AllMusicList", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var list = listProp == null ? null : listProp.GetValue(svc, null);
            if (list == null) return false;

            var tryRestore = mgrType.GetMethod("TryRestoreQueueAndHistory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (tryRestore == null) return false;
            var ok = (bool)tryRestore.Invoke(inst, new object[] { list });
            var q2 = qProp == null ? null : qProp.GetValue(qm, null) as System.Collections.ICollection;
            return ok && q2 != null && q2.Count > 0;
        }
    }
}



















