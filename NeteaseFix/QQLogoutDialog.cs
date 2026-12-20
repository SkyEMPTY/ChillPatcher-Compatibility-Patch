using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace ChillPatcher.NeteaseFix
{
    internal static class QQLogoutDialog
    {
        private static bool _showing;

        public static void Show()
        {
            if (_showing) return;
            _showing = true;
            var t = new Thread(() =>
            {
                try
                {
                    if (!TopConfirm.Ask("退出 QQ 音乐账号", "将退出 QQ 音乐账号，删除本地登录 Cookie，然后重启游戏。\r\n\r\n云端收藏/歌单不会删除，重新扫码后会重新拉取。\r\n\r\n继续吗？")) return;

                    try
                    {
                        var bt = Type.GetType("ChillPatcher.Module.QQMusic.QQMusicBridge, ChillPatcher.Module.QQMusic");
                        var lm = bt == null ? null : bt.GetMethod("QQMusicLogout", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                        if (lm != null) lm.Invoke(null, null);
                    }
                    catch { }

                    try
                    {
                        var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "BepInEx", "plugins", "ChillPatcher", "Modules", "com.chillpatcher.qqmusic", "data");
                        var f = Path.Combine(dir, "qqmusic_cookie.json");
                        if (File.Exists(f)) File.Delete(f);
                    }
                    catch { }


                    TopInfo.Show("已退出账号", "已清除本地登录信息。\r\n\r\n请完全退出游戏，然后从 Steam 重新启动，再扫码登录。");
                }
                catch { }
                finally { _showing = false; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }
    }
}




