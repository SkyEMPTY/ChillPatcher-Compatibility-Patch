using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace ChillPatcher.NeteaseFix
{
    internal static class NeteaseLogoutDialog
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
                    if (!TopConfirm.Ask("退出网易云账号", "将退出网易云账号，并清除本地 Cookie 与缓存数据库，然后重启游戏。\r\n\r\n云端歌单不会删除，重新扫码登录后会重新拉取。\r\n\r\n继续吗？")) return;

                    try
                    {
                        var bt = Type.GetType("ChillPatcher.Module.Netease.NeteaseBridge, ChillPatcher.Module.Netease");
                        var sc = bt == null ? null : bt.GetMethod("NeteaseSetCookie", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                        if (sc != null) sc.Invoke(null, new object[] { "" });
                        var cc = bt == null ? null : bt.GetMethod("NeteaseQRCancelLogin", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                        if (cc != null) cc.Invoke(null, null);
                    }
                    catch { }

                    try
                    {
                        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "go-musicfox");
                        var cookie = Path.Combine(dir, "cookie");
                        if (File.Exists(cookie)) File.Delete(cookie);
                        var db = Path.Combine(dir, "db", "musicfox.db");
                        if (File.Exists(db)) File.Delete(db);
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




