using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ChillPatcher.NeteaseFix
{
    [BepInPlugin("com.chillpatcher.neteasefix", "NetEase Favorites Fix", "1.0.0")]
    public class NeteaseFixPlugin : BaseUnityPlugin
    {
        internal static NeteaseFixPlugin Instance;
        internal static ManualLogSource Log;
        private static int _tagFixCount;
        private const int ChunkSize = 800;
        private static ConfigEntry<string> _sortOrder;
        private static ConfigEntry<bool> _autoImportPlaylists;
        private static object _loginModule;
        private static readonly HashSet<long> _registeredPlaylistIds = new HashSet<long>();
        private const string UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36";

        private static bool IsNetEaseCookieInvalid(string cookiePath)
        {
            try
            {
                if (!File.Exists(cookiePath)) return true;
                if (new FileInfo(cookiePath).Length < 3000) return true;
                string musicu = null;
                foreach (var line in File.ReadAllLines(cookiePath))
                {
                    var parts = line.Split('\t');
                    if (parts.Length >= 7 && parts[5] == "MUSIC_U") { musicu = parts[6]; break; }
                }
                if (string.IsNullOrEmpty(musicu)) return true;
                var req = (HttpWebRequest)WebRequest.Create("https://music.163.com/api/nuser/account/get?os=pc");
                req.Method = "GET";
                req.UserAgent = UA;
                req.Referer = "https://music.163.com/";
                req.Timeout = 8000;
                req.CookieContainer = new CookieContainer();
                req.CookieContainer.Add(new Uri("https://music.163.com"), new Cookie("MUSIC_U", musicu));
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    var jo = JObject.Parse(sr.ReadToEnd());
                    var acc = jo["account"];
                    if (acc == null || acc.Type == JTokenType.Null)
                    {
                        Log.LogWarning("[NeteaseFix] 网易云 Cookie 已失效（account=null）");
                        return true;
                    }
                }
                return false;
            }
            catch (Exception e)
            {
                Log.LogDebug("[NeteaseFix] cookie check failed: " + e.Message);
                return false;
            }
        }

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            try
            {
                var ndir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "go-musicfox");
                var ncookie = Path.Combine(ndir, "cookie");
                if (IsNetEaseCookieInvalid(ncookie))
                {
                    var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                    if (File.Exists(ncookie)) File.Move(ncookie, ncookie + ".guest_" + stamp);
                    var ndb = Path.Combine(ndir, "db", "musicfox.db");
                    if (File.Exists(ndb)) File.Move(ndb, ndb + ".guest_" + stamp);
                    Log.LogWarning("[NeteaseFix] 检测到游客 Cookie，已移走，重启后会显示扫码登录");
                }
            }
            catch { }
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
            Log.LogInfo("[NeteaseFix] loaded (chunk size " + ChunkSize + ")");
            _unityCtx = SynchronizationContext.Current;
            if (_unityCtx != null)
            {
                _queueTimer = new Timer(_ =>
                {
                    if (_queueAttempts++ > 90) return;
                    try
                    {
                        if (_unityCtx != null) _unityCtx.Post(__ => TrySavedSongResume(), null);
                        else TrySavedSongResume();
                    }
                    catch { }
                }, null, 3000, 3000);
            }
            LoadingOverlay.Show();
            LoadingOverlay.Report(8, "初始化插件");
            CacheSavedUuid();
            LoadTagBits();
            try
            {
                _sortOrder = Config.Bind("Sort", "NeteaseSort", "manual", "manual / title / album / artist");
                _autoImportPlaylists = Config.Bind("Netease", "AutoImportAllPlaylists", false, "true = 登录后自动导入全部个人歌单（请求量大，容易触发网易云风控）");
                _harmony = new Harmony("com.chillpatcher.neteasefix.queue");
                AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
                TryPatchFacilitySetup();
                TryPatchFacilityUpdate();
                TryPatchNextDebounce();
                TryPatchOverlay();
                TryPatchPomoLog();
                TryPatchQQUrlRetry();
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] music update patch setup failed: " + e.Message); }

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
                if (inst == null) { if (_resumeTryLog < 6) Log.LogInfo("[NeteaseFix] resume: manager null"); return; }
                var getSaved = mgrType.GetMethod("GetSavedSongUUID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var saved = getSaved == null ? null : getSaved.Invoke(inst, null) as string;
                if (string.IsNullOrEmpty(saved)) { _retryTries = 999; return; }

                var qmType = Type.GetType("ChillPatcher.UIFramework.Music.PlayQueueManager, ChillPatcher");
                var qmProp = qmType == null ? null : qmType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var qm = qmProp == null ? null : qmProp.GetValue(null, null);
                var qProp = qm == null ? null : qmType.GetProperty("Queue", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var queue = qProp == null ? null : qProp.GetValue(qm, null) as System.Collections.ICollection;
                if (queue != null && queue.Count > 0) { _retryTries = 999; return; }

                var svcType = Type.GetType("ChillPatcher.Patches.UIFramework.MusicService_RemoveLimit_Patch, ChillPatcher");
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
        private static bool _queueRestored;
        private static SynchronizationContext _unityCtx;
        private static Timer _queueTimer;
        private static int _queueAttempts;
        private static Harmony _harmony;
        private static bool _musicPatched;
        private static bool _uiPatched;
        private static bool _tagPatched;
        private static bool _initPatched;
        private static bool _playlistPatched;
        private static bool _restorePatched;
        private static bool _setupPatched;
        private static bool _resolverPatched;
        private static bool _modulesSubscribed;
        private static bool _loadAllPatched;
        private static bool _facilityUpdatePatched;
        private static bool _playbackResumed;
        private static int _resumeStartTick;
        private static int _lastResumeTick;
        private static int _lastNextTick;
        private static bool _nextDebouncePatched;
        private static bool _overlayPatched;
        private static bool _pomoLogPatched;
        private static bool _qqRetryPatched;
        private static bool _neteaseLoginPatched;
        private static bool _qqRetrying;
        private static int _qqLastRefreshTick;
        private static int _lastWatchdogTick;
        private static int _lastMetaTick;
        private static int _koreanTries;
        private static int _lastKoreanTick;
        private static bool _diagLogged;
        private static bool _inResume;
        private static int _lastUiLog;
        private static int _resumeLogCount;
        private static int _resumeTryLog;
        private static readonly object _tagLock = new object();
        private static Dictionary<string, ulong> _tagBits;
        private static string _tagBitsFile;
        private static string _cachedSavedUuid;
        private static List<string> _cachedHistory = new List<string>();
        private static int _lastFrame;

        private static void CacheSavedUuid()
        {
            try
            {
                var baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).Replace("Local", "LocalLow"), "Nestopi", "Chill With You", "ChillPatcher");
                var sf = Path.Combine(baseDir, "playback_state.json");
                if (!File.Exists(sf)) return;
                var jo = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(sf));
                var v = jo["CurrentSongUUID"] == null ? null : jo["CurrentSongUUID"].ToString();
                if (!string.IsNullOrEmpty(v)) { _cachedSavedUuid = v; Log.LogInfo("[NeteaseFix] cached saved uuid " + v); }
                var hist = jo["HistoryUUIDs"] as Newtonsoft.Json.Linq.JArray;
                if (hist != null) { _cachedHistory.Clear(); foreach (var x in hist) { var s = x.ToString(); if (!string.IsNullOrEmpty(s)) _cachedHistory.Add(s); } Log.LogInfo("[NeteaseFix] cached history " + _cachedHistory.Count); }
            }
            catch { }
        }

        private static void LoadTagBits()
        {
            try
            {
                _tagBitsFile = Path.Combine(Path.GetDirectoryName(typeof(NeteaseFixPlugin).Assembly.Location), "tag-bits.json");
                if (File.Exists(_tagBitsFile))
                    _tagBits = JsonConvert.DeserializeObject<Dictionary<string, ulong>>(File.ReadAllText(_tagBitsFile)) ?? new Dictionary<string, ulong>();
                else _tagBits = new Dictionary<string, ulong>();
                var seen = new HashSet<ulong>();
                foreach (var k in _tagBits.Keys.ToList()) { if (!seen.Add(_tagBits[k])) _tagBits.Remove(k); }
            }
            catch { _tagBits = new Dictionary<string, ulong>(); }
        }

        private static void SaveTagBits()
        {
            try { if (_tagBitsFile != null) File.WriteAllText(_tagBitsFile, JsonConvert.SerializeObject(_tagBits, Formatting.Indented)); } catch { }
        }

        private static void TryPatchNeteaseLoginCleanup()
        {
            if (_neteaseLoginPatched || _harmony == null) return;
            try
            {
                var t = Type.GetType("ChillPatcher.Module.Netease.NeteaseModule, ChillPatcher.Module.Netease");
                var m = t == null ? null : t.GetMethod("OnQRLoginSuccess", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) return;
                var post = typeof(NeteaseFixPlugin).GetMethod("NeteaseLoginSuccessPostfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _harmony.Patch(m, postfix: new HarmonyMethod(post));
                var scan = t.GetMethod("ScanAndRegisterAsync", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (scan != null)
                {
                    var sp = typeof(NeteaseFixPlugin).GetMethod("NeteaseScanPostfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    _harmony.Patch(scan, postfix: new HarmonyMethod(sp));
                }
                _neteaseLoginPatched = true;
                Log.LogInfo("[NeteaseFix] patched Netease OnQRLoginSuccess + ScanAndRegisterAsync");
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] patch netease login cleanup: " + e.Message); }
        }

        internal static void NeteaseLoginSuccessPostfix(object __instance)
        {
            try
            {
                _loginModule = __instance;
                if (Instance != null) Instance.StartCoroutine(RegisterPlaylistsLate());
                var qt = Type.GetType("ChillPatcher.UIFramework.Music.PlayQueueManager, ChillPatcher");
                var inst = qt == null ? null : qt.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null, null);
                if (inst != null)
                {
                    var getIds = qt.GetMethod("GetQueueUUIDs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    var rm = qt.GetMethod("RemoveByUUID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    var ids = getIds == null ? null : getIds.Invoke(inst, null) as System.Collections.IEnumerable;
                    if (ids != null && rm != null)
                        foreach (var id in ids)
                        {
                            var s = id as string;
                            if (s != null && s.StartsWith("netease_qr_login_", StringComparison.Ordinal)) rm.Invoke(inst, new object[] { s });
                        }
                }
                var pt = Type.GetType("ChillPatcher.Patches.UIFramework.MusicService_RemoveLimit_Patch, ChillPatcher");
                var svc = pt == null ? null : pt.GetProperty("CurrentInstance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null, null);
                if (svc != null)
                {
                    var pm = svc.GetType().GetProperty("PlayingMusic", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    var cur = pm == null ? null : pm.GetValue(svc, null);
                    var uf = cur == null ? null : cur.GetType().GetField("UUID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    var uuid = uf == null ? null : uf.GetValue(cur) as string;
                    if (uuid != null && uuid.StartsWith("netease_qr_login_", StringComparison.Ordinal))
                    {
                        var skip = svc.GetType().GetMethod("SkipCurrentMusic", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        if (skip != null)
                        {
                            var p = skip.GetParameters()[0];
                            var kind = Enum.ToObject(p.ParameterType, 0);
                            skip.Invoke(svc, new object[] { kind });
                        }
                    }
                }
                Log.LogInfo("[NeteaseFix] cleaned stale Netease login queue");
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] netease login cleanup: " + e.Message); }
        }

        internal static void NeteaseScanPostfix(object __instance)
        {
            try
            {
                _loginModule = __instance;
                if (Instance != null)
                {
                    Instance.StartCoroutine(RegisterPlaylistsLate());
                    Log.LogInfo("[NeteaseFix] scheduled late playlist registration after ScanAndRegisterAsync");
                }
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] scan postfix: " + e.Message); }
        }

        private static System.Collections.IEnumerator RegisterPlaylistsLate()
        {
            yield return new UnityEngine.WaitForSeconds(15f);
            var module = _loginModule;
            if (module == null) yield break;
            _registeredPlaylistIds.Clear();
            RegisterAllPlaylists(module);
        }

        private static void RegisterAllPlaylists(object module)
        {
            try
            {
                if (_autoImportPlaylists == null || !_autoImportPlaylists.Value)
                {
                    Log.LogInfo("[NeteaseFix] AutoImportAllPlaylists=false, skipped late playlist import");
                    return;
                }
                var mt = module.GetType();
                var um = mt.GetMethod("GetUserPlaylists", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var reg = mt.GetMethod("RegisterCustomPlaylistAsync", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var resp = um == null ? null : um.Invoke(module, new object[] { 200, 0 });
                if (resp == null) { Log.LogWarning("[NeteaseFix] late register: no playlists response"); return; }
                var pp = resp.GetType().GetProperty("Playlists");
                var pls = pp == null ? null : pp.GetValue(resp, null) as System.Collections.IEnumerable;
                int n = 0;
                if (pls != null) foreach (var pl in pls)
                {
                    n++;
                    var plt = pl.GetType();
                    long pid = Convert.ToInt64(plt.GetProperty("Id").GetValue(pl, null));
                    Log.LogInfo("[NeteaseFix] late playlist " + pid + " | " + plt.GetProperty("Name").GetValue(pl, null));
                    try { if (_registeredPlaylistIds.Add(pid) && reg != null) reg.Invoke(module, new object[] { pl }); }
                    catch (Exception re) { Log.LogWarning("[NeteaseFix] late register failed: " + re.Message); }
                }
                Log.LogInfo("[NeteaseFix] late playlists count=" + n);
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] late register error: " + e.Message); }
        }

        private static void CycleNeteaseSort()
        {
            try
            {
                var modes = new[] { "manual", "title", "album", "artist" };
                var flag = Path.Combine(Path.GetDirectoryName(typeof(NeteaseFixPlugin).Assembly.Location), "..", "ChillPatcher", "window-states", "netease-sort.txt");
                var cur = "manual";
                try { if (File.Exists(flag)) cur = File.ReadAllText(flag).Trim().ToLowerInvariant(); } catch { }
                var idx = Array.IndexOf(modes, cur);
                var next = modes[(idx + 1) % modes.Length];
                try { Directory.CreateDirectory(Path.GetDirectoryName(flag)); File.WriteAllText(flag, next); } catch { }
                Log.LogInfo("[NeteaseFix] sort mode -> " + next + " (F6)");
                TopInfo.Show("排序已切换", "当前：" + next + "\r\n\r\n重启游戏后重新导入生效。");
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] cycle sort failed: " + e.Message); }
        }

        private static void TryPatchQQUrlRetry()
        {
            if (_qqRetryPatched || _harmony == null) return;
            try
            {
                var t = Type.GetType("ChillPatcher.Module.QQMusic.QQMusicBridge, ChillPatcher.Module.QQMusic");
                if (t == null) return;
                var m = t.GetMethod("QQMusicGetSongURL", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) return;
                var post = typeof(NeteaseFixPlugin).GetMethod("QQUrlPostfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _harmony.Patch(m, postfix: new HarmonyMethod(post));
                _qqRetryPatched = true;
                Log.LogInfo("[NeteaseFix] patched QQMusicGetSongURL retry");
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] patch QQ url retry: " + e.Message); }
        }

        internal static void QQUrlPostfix(string songMid, string quality, ref IntPtr __result)
        {
            if (_qqRetrying) return;
            try
            {
                string s = null;
                if (__result != IntPtr.Zero) s = Marshal.PtrToStringAnsi(__result);
                if (!string.IsNullOrEmpty(s) && s.IndexOf("\"url\":\"\"", StringComparison.Ordinal) < 0) return;
                _qqRetrying = true;
                var t = Type.GetType("ChillPatcher.Module.QQMusic.QQMusicBridge, ChillPatcher.Module.QQMusic");
                var loggedIn = t == null ? null : t.GetMethod("QQMusicIsLoggedIn", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var refresh = t == null ? null : t.GetMethod("QQMusicRefreshLogin", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var get = t == null ? null : t.GetMethod("QQMusicGetSongURL", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                int login = loggedIn == null ? -1 : (int)loggedIn.Invoke(null, null);
                if (login == 0) { Log.LogWarning("[NeteaseFix] QQ url empty, login=0, need QR login"); QQErrorDialog.Show("当前 QQ 音乐登录状态已失效（login=0）。"); return; }
                if (Environment.TickCount - _qqLastRefreshTick < 300000) { Log.LogWarning("[NeteaseFix] QQ url empty, refresh throttled, login=" + login); return; }
                _qqLastRefreshTick = Environment.TickCount;
                if (refresh != null) { var r = refresh.Invoke(null, null); Log.LogWarning("[NeteaseFix] QQ url empty, login=" + login + " RefreshLogin=" + r); }
                if (get != null) __result = (IntPtr)get.Invoke(null, new object[] { songMid, quality });
                string after = __result == IntPtr.Zero ? null : Marshal.PtrToStringAnsi(__result);
                if (string.IsNullOrEmpty(after) || after.IndexOf(@"""url"":""", StringComparison.Ordinal) >= 0) QQErrorDialog.Show("刷新登录后仍然取不到播放地址（会员权益/版权限制）。");
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] QQ url retry failed: " + e.Message); }
            finally { _qqRetrying = false; }
        }

        private static void TryPatchPomoLog()
        {
            if (_pomoLogPatched || _harmony == null) return;
            try
            {
                var t = Type.GetType("ChillPatcher.Integration.GameApiService, ChillPatcher");
                if (t == null) return;
                var pre = typeof(NeteaseFixPlugin).GetMethod("PomoSetPrefix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var post = typeof(NeteaseFixPlugin).GetMethod("PomoSetPostfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                int n = 0;
                foreach (var name in new[] { "setWorkMinutes", "setBreakMinutes", "setLoopCount" })
                {
                    var m = t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (m == null) continue;
                    _harmony.Patch(m, prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
                    n++;
                }
                _pomoLogPatched = true;
                Log.LogInfo("[NeteaseFix] pomodoro setter logging x" + n);
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] pomo log patch: " + e.Message); }
        }

        internal static void PomoSetPrefix(MethodBase __originalMethod, object[] __args)
        {
            try { Log.LogInfo("[PomoSet] " + __originalMethod.Name + " arg=" + (__args != null && __args.Length > 0 ? __args[0] : null)); } catch { }
        }

        internal static void PomoSetPostfix(MethodBase __originalMethod, object __result)
        {
            try { Log.LogInfo("[PomoSet] " + __originalMethod.Name + " result=" + __result); } catch { }
        }

        private static void TryPatchOverlay()
        {
            if (_overlayPatched || _harmony == null) return;
            try
            {
                var t = Type.GetType("ChillPatcher.BuildSetupOverlay, ChillPatcher");
                if (t == null) return;
                var pre = typeof(NeteaseFixPlugin).GetMethod("OverlayShowPrefix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var n = 0;
                foreach (var m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                    if (m.Name == "Show") { _harmony.Patch(m, prefix: new HarmonyMethod(pre)); n++; }
                _overlayPatched = true;
                Log.LogInfo("[NeteaseFix] suppressed BuildSetupOverlay Show x" + n);
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] patch overlay: " + e.Message); }
        }

        internal static bool OverlayShowPrefix() { return false; }

        private static void TryPatchNextDebounce()
        {
            if (_nextDebouncePatched || _harmony == null) return;
            try
            {
                var t = Type.GetType("MusicService, Assembly-CSharp");
                if (t == null) return;
                var pre = typeof(NeteaseFixPlugin).GetMethod("PlayNextDebouncePrefix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var m1 = t.GetMethod("PlayNextMusic", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var m2 = t.GetMethod("SkipCurrentMusic", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (m1 == null && m2 == null) return;
                if (m1 != null) _harmony.Patch(m1, prefix: new HarmonyMethod(pre));
                if (m2 != null) _harmony.Patch(m2, prefix: new HarmonyMethod(pre));
                _nextDebouncePatched = true;
                Log.LogInfo("[NeteaseFix] patched PlayNextMusic debounce");
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] patch next debounce: " + e.Message); }
        }

        internal static bool PlayNextDebouncePrefix(ref UniTask<bool> __result)
        {
            var now = Environment.TickCount;
            try
            {
                var pt = Type.GetType("ChillPatcher.Patches.UIFramework.FacilityMusic_UpdateFacility_Patch, ChillPatcher");
                var f = pt == null ? null : pt.GetField("IsLoadingMusic", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null && (bool)f.GetValue(null)) { __result = UniTask.FromResult(true); return false; }
            }
            catch { }
            if (now - _lastNextTick < 700) { __result = UniTask.FromResult(true); return false; }
            _lastNextTick = now;
            return true;
        }

        private static void TryPatchFacilityUpdate()
        {
            if (_facilityUpdatePatched || _harmony == null) return;
            try
            {
                var ft = Type.GetType("Bulbul.FacilityMusic, Assembly-CSharp") ?? Type.GetType("FacilityMusic, Assembly-CSharp");
                if (ft == null) return;
                var m = ft.GetMethod("UpdateFacility", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) return;
                var post = typeof(NeteaseFixPlugin).GetMethod("FacilityUpdatePostfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _harmony.Patch(m, postfix: new HarmonyMethod(post));
                _facilityUpdatePatched = true;
                Log.LogInfo("[NeteaseFix] patched FacilityMusic.UpdateFacility for timed resume");
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] patch FacilityMusic.UpdateFacility: " + e.Message); }
        }

        private static string MetaFile()
        {
            var baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).Replace("Local", "LocalLow"), "Nestopi", "Chill With You", "ChillPatcher");
            return Path.Combine(baseDir, "playback_last.json");
        }

        private static void WriteMetaFromItem(object item)
        {
            try
            {
                if (item == null) return;
                var t = item.GetType();
                string uuid = null, title = null, artist = null;
                var uf = t.GetField("UUID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); if (uf != null) uuid = uf.GetValue(item) as string;
                var tf = t.GetField("Title", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); if (tf != null) title = tf.GetValue(item) as string;
                foreach (var n in new[] { "Artist", "ArtistName", "ArtistText" }) { var af = t.GetField(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); if (af != null) { artist = af.GetValue(item) as string; if (!string.IsNullOrEmpty(artist)) break; } }
                if (string.IsNullOrEmpty(uuid) && string.IsNullOrEmpty(title)) return;
                var jo = new Newtonsoft.Json.Linq.JObject(); jo["uuid"] = uuid; jo["title"] = title; jo["artist"] = artist;
                File.WriteAllText(MetaFile(), jo.ToString());
            }
            catch { }
        }

        private static void SaveCurrentMeta()
        {
            try
            {
                var pt = Type.GetType("ChillPatcher.Patches.UIFramework.MusicService_RemoveLimit_Patch, ChillPatcher");
                var cp = pt == null ? null : pt.GetProperty("CurrentInstance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var s = cp == null ? null : cp.GetValue(null, null);
                if (s == null) return;
                var pp = s.GetType().GetProperty("PlayingMusic", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var pm = pp == null ? null : pp.GetValue(s, null);
                if (pm == null) return;
                string uuid = null, title = null, artist = null;
                var t = pm.GetType();
                var uf = t.GetField("UUID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); if (uf != null) uuid = uf.GetValue(pm) as string;
                var tf = t.GetField("Title", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); if (tf != null) title = tf.GetValue(pm) as string;
                foreach (var n in new[] { "Artist", "ArtistName", "ArtistText" }) { var af = t.GetField(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); if (af != null) { artist = af.GetValue(pm) as string; if (!string.IsNullOrEmpty(artist)) break; } }
                if (string.IsNullOrEmpty(uuid) && string.IsNullOrEmpty(title)) return;
                var jo = new Newtonsoft.Json.Linq.JObject();
                jo["uuid"] = uuid; jo["title"] = title; jo["artist"] = artist;
                File.WriteAllText(MetaFile(), jo.ToString());
            }
            catch { }
        }

        internal static void FacilityUpdatePostfix()
        {
            try
            {


                if (Input.GetKeyDown(KeyCode.F6)) CycleNeteaseSort();
                if (Input.GetKeyDown(KeyCode.F9)) NeteaseLogoutDialog.Show();
                if (Input.GetKeyDown(KeyCode.F10) || Input.GetKeyDown(KeyCode.F7)) { Log.LogInfo("[NeteaseFix] QQ logout hotkey"); QQLogoutDialog.Show(); }
                if (Environment.TickCount - _lastMetaTick > 3000) { _lastMetaTick = Environment.TickCount; SaveCurrentMeta(); }
                if (Environment.TickCount - _lastWatchdogTick > 1500)
                {
                    _lastWatchdogTick = Environment.TickCount;
                    var pt = Type.GetType("ChillPatcher.Patches.UIFramework.MusicService_RemoveLimit_Patch, ChillPatcher");
                    var cp = pt == null ? null : pt.GetProperty("CurrentInstance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    var s = cp == null ? null : cp.GetValue(null, null);
                    if (s != null)
                    {
                        var pp = s.GetType().GetProperty("PlayingMusic", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        var pm = pp == null ? null : pp.GetValue(s, null);
                        var lp = s.GetType().GetProperty("CurrentPlayList", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        var pl = lp == null ? null : lp.GetValue(s, null) as System.Collections.ICollection;
                        object clip = null; try { var cpp = pm == null ? null : pm.GetType().GetProperty("AudioClip", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); clip = cpp == null ? null : cpp.GetValue(pm, null); } catch { }
                        if ((pm == null || clip == null) && pl != null && pl.Count > 0)
                        {
                            var playNow = s.GetType().GetMethod("PlayMusicInPlaylist", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                            if (playNow != null) { playNow.Invoke(s, new object[] { 0 }); Log.LogInfo("[NeteaseFix] watchdog recovered No Music Selected"); }
                        }
                    }
                }
                if (_playbackResumed) return;
                if (_resumeStartTick == 0) _resumeStartTick = Environment.TickCount;
                if (Environment.TickCount - _resumeStartTick < 10000) return;
                if (Environment.TickCount - _lastResumeTick < 1000) return;
                _lastResumeTick = Environment.TickCount;
                if (string.IsNullOrEmpty(_cachedSavedUuid)) return;
                var patchType = Type.GetType("ChillPatcher.Patches.UIFramework.MusicService_RemoveLimit_Patch, ChillPatcher");
                var curProp = patchType == null ? null : patchType.GetProperty("CurrentInstance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var svc = curProp == null ? null : curProp.GetValue(null, null);
                if (svc == null) { Log.LogInfo("[NeteaseFix] timed resume: service null"); return; }
                var listProp = svc.GetType().GetProperty("AllMusicList", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var list = listProp == null ? null : listProp.GetValue(svc, null) as System.Collections.ICollection;
                if (list == null || list.Count < 100) { Log.LogInfo("[NeteaseFix] timed resume: list=" + (list == null ? -1 : list.Count)); return; }
                int idx = -1, pos = 0;
                foreach (var item in (System.Collections.IEnumerable)list)
                {
                    var uf = item.GetType().GetField("UUID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (uf != null && (uf.GetValue(item) as string) == _cachedSavedUuid) { idx = pos; break; }
                    pos++;
                }
                if (idx < 0)
                {
                    try
                    {
                        var mf = MetaFile();
                        if (File.Exists(mf))
                        {
                            var mj = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(mf));
                            var mt = mj["title"] == null ? null : mj["title"].ToString();
                            if (!string.IsNullOrEmpty(mt))
                            {
                                int tp = 0;
                                foreach (var item in (System.Collections.IEnumerable)list)
                                {
                                    var tf = item.GetType().GetField("Title", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                                    if (tf != null && (tf.GetValue(item) as string) == mt) { idx = tp; break; }
                                    tp++;
                                }
                                if (idx >= 0) Log.LogInfo("[NeteaseFix] timed resume fallback by title: " + mt + " idx=" + idx);
                            }
                        }
                    }
                    catch { }
                }
                if (idx < 0)
                {
                    foreach (var hu in _cachedHistory)
                    {
                        int hp = 0;
                        foreach (var item in (System.Collections.IEnumerable)list)
                        {
                            var uf2 = item.GetType().GetField("UUID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                            if (uf2 != null && (uf2.GetValue(item) as string) == hu) { idx = hp; break; }
                            hp++;
                        }
                        if (idx >= 0) { Log.LogInfo("[NeteaseFix] timed resume fallback history uuid " + hu + " idx=" + idx); break; }
                    }
                }
                if (idx < 0) { Log.LogInfo("[NeteaseFix] timed resume: uuid not in list yet, count=" + list.Count); return; }
                var play = svc.GetType().GetMethod("PlayMusicInPlaylist", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (play == null) return;
                var ok = (bool)play.Invoke(svc, new object[] { idx });
                Log.LogInfo("[NeteaseFix] timed resume play idx=" + idx + " result=" + ok);
                if (ok)
                {
                    _playbackResumed = true; LoadingOverlay.Report(100, "加载完成"); LoadingOverlay.Hide();
                    try { int wi = 0; foreach (var wiItem in (System.Collections.IEnumerable)list) { if (wi == idx) { WriteMetaFromItem(wiItem); break; } wi++; } } catch { }
                }
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] timed resume error: " + e.Message); }
        }

        private static void TryPatchLoadAllModules()
        {
            if (_loadAllPatched || _harmony == null) return;
            try
            {
                var t = Type.GetType("ChillPatcher.ModuleSystem.ModuleLoader, ChillPatcher");
                if (t == null) return;
                Type sm = null;
                foreach (var nt in t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                    if (nt.Name.IndexOf("LoadAllModulesAsync", StringComparison.OrdinalIgnoreCase) >= 0) sm = nt;
                if (sm == null) return;
                var m = sm.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) return;
                var post = typeof(NeteaseFixPlugin).GetMethod("LoadAllModulesPostfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _harmony.Patch(m, postfix: new HarmonyMethod(post));
                _loadAllPatched = true;
                Log.LogInfo("[NeteaseFix] patched ModuleLoader.LoadAllModulesAsync completion");
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] patch LoadAllModulesAsync: " + e.Message); }
        }

        internal static void LoadAllModulesPostfix(object __instance)
        {
            try
            {
                var f = __instance.GetType().GetField("<>1__state", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var st = f == null ? 0 : (int)f.GetValue(__instance);
                if (st == -2)
                {
                    Log.LogInfo("[NeteaseFix] LoadAllModulesAsync completed, trying resume");
                    TrySavedSongResume();
                }
            }
            catch { }
        }

        private static void TrySubscribeModulesLoaded()
        {
            if (_modulesSubscribed) return;
            try
            {
                var t = Type.GetType("ChillPatcher.ModuleSystem.ModuleLoader, ChillPatcher");
                if (t == null) return;
                var instProp = t.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var inst = instProp == null ? null : instProp.GetValue(null, null);
                var ev = t.GetEvent("OnAllModulesLoaded", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (inst == null || ev == null) return;
                var mi = typeof(NeteaseFixPlugin).GetMethod("OnAllModulesLoadedCallback", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var del = Delegate.CreateDelegate(ev.EventHandlerType, mi);
                ev.AddEventHandler(inst, del);
                _modulesSubscribed = true;
                Log.LogInfo("[NeteaseFix] subscribed ModuleLoader.OnAllModulesLoaded");
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] subscribe modules loaded: " + e.Message); }
        }

        internal static void OnAllModulesLoadedCallback()
        {
            LoadingOverlay.Report(45, "模块加载完成，同步歌单");
            Log.LogInfo("[NeteaseFix] all modules loaded, trying resume");
            try
            {
                var ctx = SynchronizationContext.Current;
                if (ctx != null)
                {
                    int n = 0;
                    var timer = new Timer(_ => { if (n++ > 8) return; try { ctx.Post(__ => TrySavedSongResume(), null); } catch { } }, null, 2000, 2000);
                }
                else TrySavedSongResume();
            }
            catch { TrySavedSongResume(); }
        }

        private static void TryPatchResolverHook()
        {
            if (_resolverPatched || _harmony == null) return;
            try
            {
                var t = Type.GetType("ChillPatcher.UIFramework.Audio.StreamingAudioLoader, ChillPatcher");
                if (t == null) return;
                var m = t.GetMethod("GetStreamingResolver", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) return;
                var post = typeof(NeteaseFixPlugin).GetMethod("ResolverPostfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _harmony.Patch(m, postfix: new HarmonyMethod(post));
                _resolverPatched = true;
                Log.LogInfo("[NeteaseFix] patched StreamingAudioLoader.GetStreamingResolver hook");
            }
            catch (Exception e) { Log.LogDebug("[NeteaseFix] patch resolver hook: " + e.Message); }
        }

        internal static void ResolverPostfix(object __result)
        {
            if (__result == null) return;
            TrySavedSongResume();
        }

        private static void TryPatchFacilitySetup()
        {
            if (_setupPatched || _harmony == null) return;
            try
            {
                var ft = Type.GetType("Bulbul.FacilityMusic, Assembly-CSharp") ?? Type.GetType("FacilityMusic, Assembly-CSharp");
                if (ft == null) return;
                var m = ft.GetMethod("Setup", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) return;
                var pre = typeof(NeteaseFixPlugin).GetMethod("FacilitySetupPrefix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _harmony.Patch(m, prefix: new HarmonyMethod(pre));
                _setupPatched = true;
                Log.LogInfo("[NeteaseFix] patched FacilityMusic.Setup for skip-default");
            }
            catch (Exception e) { Log.LogDebug("[NeteaseFix] patch FacilityMusic.Setup: " + e.Message); }
        }

        internal static void FacilitySetupPrefix()
        {
            try
            {
                LoadingOverlay.Report(100, "加载完成");
                LoadingOverlay.Hide();
                var mgrType = Type.GetType("ChillPatcher.UIFramework.Music.PlaybackStateManager, ChillPatcher");
                var instProp = mgrType == null ? null : mgrType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var inst = instProp == null ? null : instProp.GetValue(null, null);
                var getSaved = mgrType == null ? null : mgrType.GetMethod("GetSavedSongUUID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var saved = (inst == null || getSaved == null) ? null : getSaved.Invoke(inst, null) as string;
                if (string.IsNullOrEmpty(saved))
                {
                    if (!string.IsNullOrEmpty(_cachedSavedUuid)) saved = _cachedSavedUuid;
                }
                if (string.IsNullOrEmpty(saved)) return;
                var pq = Type.GetType("ChillPatcher.Patches.UIFramework.PlayQueuePatch, ChillPatcher");
                var f = pq == null ? null : pq.GetField("SkipStartupDefaultPlay", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null) { f.SetValue(null, true); Log.LogInfo("[NeteaseFix] skip startup default play"); }
            }
            catch { }
        }

        private static bool ResolverReady()
        {
            try
            {
                var salType = Type.GetType("ChillPatcher.UIFramework.Audio.StreamingAudioLoader, ChillPatcher");
                var getResolver = salType == null ? null : salType.GetMethod("GetStreamingResolver", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (getResolver == null) return false;
                return getResolver.Invoke(null, new object[] { "com.chillpatcher.netease" }) != null || getResolver.Invoke(null, new object[] { "com.chillpatcher.qqmusic" }) != null;
            }
            catch { return false; }
        }

        private static void TryPatchRestoreGuard()
        {
            if (_restorePatched || _harmony == null) return;
            try
            {
                var t = Type.GetType("ChillPatcher.UIFramework.Music.PlaybackStateManager, ChillPatcher");
                if (t == null) return;
                var m = t.GetMethod("TryRestoreQueueAndHistory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) return;
                var pre = typeof(NeteaseFixPlugin).GetMethod("RestoreGuardPrefix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _harmony.Patch(m, prefix: new HarmonyMethod(pre));
                _restorePatched = true;
                Log.LogInfo("[NeteaseFix] patched TryRestoreQueueAndHistory guard");
            }
            catch (Exception e) { Log.LogDebug("[NeteaseFix] patch restore guard: " + e.Message); }
        }

        internal static bool RestoreGuardPrefix(ref bool __result)
        {
            return true;
            return true;
        }

        private static void TryPatchPlaylistBuilder()
        {
            if (_playlistPatched || _harmony == null) return;
            try
            {
                var t = Type.GetType("ChillPatcher.UIFramework.Music.PlaylistBuilder, ChillPatcher");
                if (t == null) return;
                var m = t.GetMethod("BuildWithAlbumHeaders", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) return;
                var post = typeof(NeteaseFixPlugin).GetMethod("PlaylistBuildPostfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _harmony.Patch(m, postfix: new HarmonyMethod(post));
                _playlistPatched = true;
                Log.LogInfo("[NeteaseFix] patched PlaylistBuilder for early resume");
            }
            catch (Exception e) { Log.LogDebug("[NeteaseFix] patch PlaylistBuilder: " + e.Message); }
        }

        internal static void PlaylistBuildPostfix()
        {
            TrySavedSongResume();
        }

        private static void TryPatchPlaybackInit()
        {
            if (_initPatched || _harmony == null) return;
            try
            {
                var t = Type.GetType("ChillPatcher.UIFramework.Music.PlaybackStateManager, ChillPatcher");
                if (t == null) return;
                var m = t.GetMethod("Initialize", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) return;
                var post = typeof(NeteaseFixPlugin).GetMethod("PlaybackInitPostfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _harmony.Patch(m, postfix: new HarmonyMethod(post));
                _initPatched = true;
                Log.LogInfo("[NeteaseFix] patched PlaybackStateManager.Initialize for early resume");
            }
            catch (Exception e) { Log.LogDebug("[NeteaseFix] patch PlaybackStateManager.Initialize: " + e.Message); }
        }

        internal static void PlaybackInitPostfix()
        {
            TrySavedSongResume();
        }

        private static void TryPatchTagRegistry()
        {
            if (_tagPatched || _harmony == null) return;
            try
            {
                var t = Type.GetType("ChillPatcher.ModuleSystem.Registry.TagRegistry, ChillPatcher");
                if (t == null) return;
                var m = t.GetMethod("RegisterTag", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) return;
                var pre = typeof(NeteaseFixPlugin).GetMethod("TagRegisterPrefix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var post = typeof(NeteaseFixPlugin).GetMethod("TagRegisterPostfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _harmony.Patch(m, prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
                _tagPatched = true;
                Log.LogInfo("[NeteaseFix] patched TagRegistry.RegisterTag for stable tag bits");
            }
            catch (Exception e) { Log.LogDebug("[NeteaseFix] patch TagRegistry: " + e.Message); }
        }

        internal static void TagRegisterPrefix(object __instance, string tagId)
        {
            return;
            try
            {
                ulong saved;
                lock (_tagLock) { if (!_tagBits.TryGetValue(tagId, out saved)) return; if (_tagBits.Any(kv => kv.Key != tagId && kv.Value == saved)) return; }
                int idx = 0;
                while (idx < 63 && ((saved >> idx) & 1UL) == 0) idx++;
                var f = __instance.GetType().GetField("_nextBitIndex", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (f != null) f.SetValue(__instance, idx);
            }
            catch { }
        }

        internal static void TagRegisterPostfix(object __result, string tagId)
        {
            try
            {
                if (__result != null)
                {
                    var p = __result.GetType().GetProperty("BitValue");
                    if (p != null)
                    {
                        var val = (ulong)p.GetValue(__result, null);
                        lock (_tagLock) { if (!_tagBits.Any(kv => kv.Key != tagId && kv.Value == val)) _tagBits[tagId] = val; }
                        SaveTagBits();
                    }
                }
                LoadingOverlay.Report(20, "注册歌单标签");
                TrySavedSongResume();
                TryPatchLoadAllModules();
                TryPatchFacilityUpdate();
                TryPatchNextDebounce();
                TryPatchOverlay();
                TryPatchPomoLog();
                TryPatchQQUrlRetry();
                TrySubscribeModulesLoaded();
                if (!_diagLogged) { _diagLogged = true; try { var ml = Type.GetType("ChillPatcher.ModuleSystem.ModuleLoader, ChillPatcher"); Log.LogInfo("[NeteaseFix] diag ModuleLoader=" + (ml == null ? "NULL" : ml.FullName)); if (ml != null) { var names = ml.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Select(x => x.Name); Log.LogInfo("[NeteaseFix] diag nested: " + string.Join(",", names.ToArray())); Log.LogInfo("[NeteaseFix] diag OnAllModulesLoaded=" + (ml.GetEvent("OnAllModulesLoaded", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null)); } } catch (Exception de) { Log.LogWarning("[NeteaseFix] diag failed: " + de.Message); } }
            }
            catch { }
        }

        private static void TryPatchChillPatcher()
        {
            if (_uiPatched || _harmony == null) return;
            try
            {
                var t = Type.GetType("ChillPatcher.UIFramework.Music.MusicUIManager, ChillPatcher");
                if (t == null) return;
                var m = t.GetMethod("UpdateDisplayOrderFromItems", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) return;
                var post = typeof(NeteaseFixPlugin).GetMethod("UiPlaylistReadyPostfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _harmony.Patch(m, postfix: new HarmonyMethod(post));
                _uiPatched = true;
                Log.LogInfo("[NeteaseFix] patched MusicUIManager.UpdateDisplayOrderFromItems for early resume");
            }
            catch (Exception e) { Log.LogDebug("[NeteaseFix] patch MusicUIManager: " + e.Message); }
        }

        internal static void UiPlaylistReadyPostfix()
        {
            if (_inResume) return;
            if (Environment.TickCount - _lastUiLog > 5000) { _lastUiLog = Environment.TickCount; Log.LogInfo("[NeteaseFix] playlist-ready postfix fired"); }
            LoadingOverlay.Report(75, "构建播放列表");
            LoadingOverlay.Hide();
            _inResume = true;
            try { TrySavedSongResume(); } catch { }
            try { ForceUiRestore(); } catch { }
            finally { _inResume = false; }
        }

        private static void ForceUiRestore()
        {
            try
            {
                var mgrType = Type.GetType("ChillPatcher.UIFramework.Music.PlaybackStateManager, ChillPatcher");
                var instProp = mgrType == null ? null : mgrType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var inst = instProp == null ? null : instProp.GetValue(null, null);
                var getSaved = mgrType == null ? null : mgrType.GetMethod("GetSavedSongUUID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var saved = (inst == null || getSaved == null) ? null : getSaved.Invoke(inst, null) as string;
                if (string.IsNullOrEmpty(saved))
                {
                    if (!string.IsNullOrEmpty(_cachedSavedUuid)) saved = _cachedSavedUuid;
                }
                if (string.IsNullOrEmpty(saved)) return;
                var svcType = Type.GetType("ChillPatcher.Patches.UIFramework.MusicService_RemoveLimit_Patch, ChillPatcher");
                var curProp = svcType == null ? null : svcType.GetProperty("CurrentInstance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var svc = curProp == null ? null : curProp.GetValue(null, null);
                var listProp = svc == null ? null : svc.GetType().GetProperty("AllMusicList", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var list = listProp == null ? null : listProp.GetValue(svc, null) as System.Collections.ICollection;
                if (list == null || list.Count < 500) return;
                var tryRestore = mgrType.GetMethod("TryRestoreQueueAndHistory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (tryRestore == null) return;
                var ok = (bool)tryRestore.Invoke(inst, new object[] { list });
                Log.LogInfo("[NeteaseFix] UI force restore ok=" + ok + " allMusic=" + list.Count);
                int idx = -1; int pos = 0;
                foreach (var item in (System.Collections.IEnumerable)list)
                {
                    var uf = item.GetType().GetField("UUID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (uf != null && (uf.GetValue(item) as string) == saved) { idx = pos; break; }
                    pos++;
                }
                if (idx >= 0)
                {
                    var play = svc.GetType().GetMethod("PlayMusicInPlaylist", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (play != null) { var r = play.Invoke(svc, new object[] { idx }); Log.LogInfo("[NeteaseFix] UI force play idx=" + idx + " result=" + r); }
                }
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] UI force restore: " + e.Message); }
        }

        private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs e)
        {
            try
            {
                var n = e.LoadedAssembly.GetName().Name;
                if (n == "Assembly-CSharp") { TryPatchFacilitySetup(); TryPatchFacilityUpdate(); TryPatchNextDebounce(); }
                if (n == "ChillPatcher") { TryPatchOverlay(); TryPatchPomoLog(); TryPatchQQUrlRetry(); }
                if (n == "ChillPatcher.Module.Netease") TryPatchNeteaseLoginCleanup();
            }
            catch { }
        }

        private static void TryPatchMusicUpdate()
        {
            if (_musicPatched || _harmony == null) return;
            try
            {
                var t = Type.GetType("MusicService, Assembly-CSharp");
                if (t == null) return;
                var m = t.GetMethod("get_AllMusicList", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) return;
                var post = typeof(NeteaseFixPlugin).GetMethod("MusicUpdatePostfix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                _harmony.Patch(m, postfix: new HarmonyMethod(post));
                _musicPatched = true;
                Log.LogInfo("[NeteaseFix] patched MusicService.AllMusicList for resume timer");
            }
            catch (Exception e) { Log.LogDebug("[NeteaseFix] patch MusicService.Update: " + e.Message); }
        }

        internal static void MusicUpdatePostfix()
        {
            if (_inResume) return;
            try
            {
                if (Time.frameCount - _lastFrame < 60) return;
                _lastFrame = Time.frameCount;
                _inResume = true;
                TrySavedSongResume();
            }
            catch { }
            finally { _inResume = false; }
        }

        private static void TrySavedSongResume()
        {
            if (_queueRestored) return;
            if (_resumeTryLog++ < 6) Log.LogInfo("[NeteaseFix] resume attempt begin");
            try
            {
                var mgrType = Type.GetType("ChillPatcher.UIFramework.Music.PlaybackStateManager, ChillPatcher");
                if (mgrType == null) return;
                var instProp = mgrType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var inst = instProp == null ? null : instProp.GetValue(null, null);
                if (inst == null) { if (_resumeTryLog < 6) Log.LogInfo("[NeteaseFix] resume: manager null"); return; }
                var getSaved = mgrType.GetMethod("GetSavedSongUUID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var saved = getSaved == null ? null : getSaved.Invoke(inst, null) as string;
                if (string.IsNullOrEmpty(saved)) { if (_resumeTryLog < 6) Log.LogInfo("[NeteaseFix] resume: no saved song"); return; }
                var svcType = Type.GetType("ChillPatcher.Patches.UIFramework.MusicService_RemoveLimit_Patch, ChillPatcher");
                var curProp = svcType == null ? null : svcType.GetProperty("CurrentInstance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var svc = curProp == null ? null : curProp.GetValue(null, null);
                if (svc == null) { if (_resumeTryLog < 6) Log.LogInfo("[NeteaseFix] resume: service null"); return; }
                var listProp = svc.GetType().GetProperty("AllMusicList", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var list = listProp == null ? null : listProp.GetValue(svc, null) as System.Collections.ICollection;
                if (list == null) return;
                var salType = Type.GetType("ChillPatcher.UIFramework.Audio.StreamingAudioLoader, ChillPatcher");
                var getResolver = salType == null ? null : salType.GetMethod("GetStreamingResolver", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (getResolver != null)
                {
                    var ne = getResolver.Invoke(null, new object[] { "com.chillpatcher.netease" });
                    var qq = getResolver.Invoke(null, new object[] { "com.chillpatcher.qqmusic" });
                    if (ne == null && qq == null) { if (_resumeLogCount++ < 12) Log.LogInfo("[NeteaseFix] resume waiting: streaming resolver not ready"); return; }
                }
                if (_resumeLogCount++ < 12) Log.LogInfo("[NeteaseFix] resume check, saved=" + saved + " allMusic=" + (list == null ? -1 : list.Count));
                if (list.Count < 500) return;
                var tryRestore = mgrType.GetMethod("TryRestoreQueueAndHistory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (tryRestore == null) return;
                var ok = (bool)tryRestore.Invoke(inst, new object[] { list });
                var qmType = Type.GetType("ChillPatcher.UIFramework.Music.PlayQueueManager, ChillPatcher");
                var qmProp = qmType == null ? null : qmType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var qm = qmProp == null ? null : qmProp.GetValue(null, null);
                var qProp = qm == null ? null : qmType.GetProperty("Queue", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var q = qProp == null ? null : qProp.GetValue(qm, null) as System.Collections.ICollection;
                if (ok && q != null && q.Count > 0)
                {
                    _queueRestored = true;
                    Log.LogInfo("[NeteaseFix] queue resumed at " + DateTime.Now.ToString("HH:mm:ss") + ", items=" + q.Count);
                }
            }
            catch (Exception e) { Log.LogDebug("[NeteaseFix] resume timer: " + e.Message); }
        }

        private static void TryQueueRestore()
        {
            if (_queueRestored) return;
            try
            {
                var mgrType = Type.GetType("ChillPatcher.UIFramework.Music.PlaybackStateManager, ChillPatcher");
                if (mgrType == null) return;
                var instProp = mgrType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var inst = instProp == null ? null : instProp.GetValue(null, null);
                if (inst == null) { if (_resumeTryLog < 6) Log.LogInfo("[NeteaseFix] resume: manager null"); return; }
                var getSaved = mgrType.GetMethod("GetSavedSongUUID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var saved = getSaved == null ? null : getSaved.Invoke(inst, null) as string;
                if (string.IsNullOrEmpty(saved)) { if (_resumeTryLog < 6) Log.LogInfo("[NeteaseFix] resume: no saved song"); return; }
                var qmType = Type.GetType("ChillPatcher.UIFramework.Music.PlayQueueManager, ChillPatcher");
                var qmProp = qmType == null ? null : qmType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var qm = qmProp == null ? null : qmProp.GetValue(null, null);
                var qProp = qm == null ? null : qmType.GetProperty("Queue", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var q = qProp == null ? null : qProp.GetValue(qm, null) as System.Collections.ICollection;
                if (q != null && q.Count > 0) { _queueRestored = true; return; }
                var svcType = Type.GetType("ChillPatcher.Patches.UIFramework.MusicService_RemoveLimit_Patch, ChillPatcher");
                var curProp = svcType == null ? null : svcType.GetProperty("CurrentInstance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var svc = curProp == null ? null : curProp.GetValue(null, null);
                var listProp = svc == null ? null : svc.GetType().GetProperty("AllMusicList", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var list = listProp == null ? null : listProp.GetValue(svc, null);
                if (list == null) return;
                var tryPlay = mgrType.GetMethod("TryPlaySavedSong", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (tryPlay == null) return;
                var ok = (bool)tryPlay.Invoke(inst, new object[] { svc });
                if (ok)
                {
                    _queueRestored = true;
                    Log.LogInfo("[NeteaseFix] resumed saved song during module import");
                }
            }
            catch (Exception e) { Log.LogDebug("[NeteaseFix] queue restore attempt: " + e.Message); }
        }

        public static object GetLikeSongsFixed(object self, bool getAll)
        {
            TryQueueRestore();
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
                            var reg = t.GetMethod("RegisterCustomPlaylistAsync", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                            if (pls != null) foreach (var p in pls)
                            {
                                n++;
                                var pt = p.GetType();
                                Log.LogInfo("[NeteaseFix] user playlist " + pt.GetProperty("Id").GetValue(p, null) + " | " + pt.GetProperty("Name").GetValue(p, null) + " | songs=" + pt.GetProperty("SongCount").GetValue(p, null));
                                try { long pid = Convert.ToInt64(pt.GetProperty("Id").GetValue(p, null)); if (_autoImportPlaylists != null && _autoImportPlaylists.Value && _registeredPlaylistIds.Add(pid) && reg != null) reg.Invoke(self, new object[] { p }); } catch (Exception pe) { Log.LogWarning("[NeteaseFix] register playlist failed: " + pe.Message); }
                            }
                            Log.LogInfo("[NeteaseFix] user playlists count=" + n);
                        }
                    }
                }
                catch (Exception ue) { Log.LogWarning("[NeteaseFix] GetUserPlaylists failed: " + ue.Message); }
                var ids = GetLikeIds(self);
                Log.LogInfo("[NeteaseFix] GetLikeSongsFixed ids=" + ids.Count + " getAll=" + getAll);
                if (ids.Count > 0)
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
            TryQueueRestore();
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
            TryQueueRestore();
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
            TryQueueRestore();
            try
            {
                var jo = HttpGet("https://music.163.com/api/song/lyric?os=pc&id=" + songId + "&lv=-1&kv=-1&tv=-1");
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
                var byId = new Dictionary<long, JToken>();
                foreach (var s0 in songs) byId[(long)ToDouble(s0["id"])] = s0;
                foreach (var wantId in ids.Skip(start).Take(count))
                {
                    JToken s;
                    if (!byId.TryGetValue(wantId, out s)) continue;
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
            SortSongs(result, songInfoType);
            return result;
        }

        private static string SortKey(Type t, object o, string prop)
        {
            try
            {
                var p = t.GetProperty(prop);
                var v = p == null ? null : p.GetValue(o, null);
                if (v == null) return "";
                var list = v as System.Collections.IEnumerable;
                if (list != null && !(v is string))
                {
                    foreach (var i in list) return Convert.ToString(i);
                    return "";
                }
                return Convert.ToString(v);
            }
            catch { return ""; }
        }

        private static void SortSongs(IList result, Type songInfoType)
        {
            try
            {
                var mode = _sortOrder == null ? "manual" : (_sortOrder.Value ?? "manual").Trim().ToLowerInvariant();
                try
                {
                    var flag = Path.Combine(Path.GetDirectoryName(typeof(NeteaseFixPlugin).Assembly.Location), "..", "ChillPatcher", "window-states", "netease-sort.txt");
                    if (File.Exists(flag)) mode = File.ReadAllText(flag).Trim().ToLowerInvariant();
                }
                catch { }
                if (mode == "manual") { if (result != null) Log.LogInfo("[NeteaseFix] kept manual order count=" + result.Count); return; }
                if (result == null || result.Count < 2) return;
                var prop = mode == "title" ? "Name" : (mode == "album" ? "Album" : "Artists");
                var items = new List<object>();
                foreach (var x in result) items.Add(x);
                items.Sort(delegate(object a, object b)
                {
                    return string.Compare(SortKey(songInfoType, a, prop), SortKey(songInfoType, b, prop), StringComparison.OrdinalIgnoreCase);
                });
                result.Clear();
                foreach (var x in items) result.Add(x);
                Log.LogInfo("[NeteaseFix] sorted songs by " + mode + " count=" + result.Count);
            }
            catch (Exception e) { Log.LogWarning("[NeteaseFix] sort songs failed: " + e.Message); }
        }

        private static DateTime _lastNetEaseApiCall = DateTime.MinValue;
        private static void ThrottleNetEase(int minIntervalMs)
        {
            try
            {
                var wait = minIntervalMs - (int)(DateTime.UtcNow - _lastNetEaseApiCall).TotalMilliseconds;
                if (wait > 0) Thread.Sleep(wait);
                _lastNetEaseApiCall = DateTime.UtcNow;
            }
            catch { }
        }

        private static JObject HttpGet(string url)
        {
            ThrottleNetEase(350);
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
            ThrottleNetEase(350);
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

            var svcType = Type.GetType("ChillPatcher.Patches.UIFramework.MusicService_RemoveLimit_Patch, ChillPatcher");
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


















































































