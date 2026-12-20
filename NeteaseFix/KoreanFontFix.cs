using System;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.TextCore.Text;

namespace ChillPatcher.NeteaseFix
{
    internal static class KoreanFontFix
    {
        private static bool _tried;
        private static FontAsset _fontAsset;

        public static void Apply()
        {
            try
            {
                if (_fontAsset == null) _fontAsset = BuildFontAsset();
                if (_fontAsset == null) return;
                var docs = UnityEngine.Object.FindObjectsOfType<UIDocument>();
                foreach (var doc in docs)
                {
                    try
                    {
                        var root = doc.rootVisualElement;
                        if (root == null) continue;
                        root.style.unityFontDefinition = new StyleFontDefinition(_fontAsset);
                    }
                    catch { }
                }
                _tried = true;
            }
            catch { }
        }

        private static FontAsset BuildFontAsset()
        {
            try
            {
                Font osFont = null;
                foreach (var name in new[] { "Malgun Gothic", "Noto Sans KR", "Noto Sans CJK KR" })
                {
                    try { osFont = Font.CreateDynamicFontFromOSFont(name, 32); } catch { }
                    if (osFont != null) break;
                }
                if (osFont == null) return null;
                return FontAsset.CreateFontAsset(osFont);
            }
            catch { return null; }
        }
    }
}
