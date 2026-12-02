using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace SkinSyncMod
{
    internal static partial class WoundViewThemeApplier
    {
        /// <summary>仅重映射原版终端绿色像素（暗绿 CRT 屏底 -> bg，亮绿图标/条 -> accent），保留金属灰外框、橙色警戒条与红色危急警示。</summary>
        internal static bool RemapTerminalGreenPixels(Color32[] pixels, Color32 bg, Color32 accent)
        {
            if (pixels == null) return false;
            bool modified = false;

            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 p = pixels[i];
                if (p.a < 8) continue;

                // 排除中性灰外框（|r-g|<=5 && |g-b|<=5）及红/橙色像素
                int gr = p.g - p.r;
                int gb = p.g - p.b;
                if (gr <= 4 || gb <= 2) continue;

                if (p.g >= 115 && gr >= 22 && gb >= 12)
                {
                    // 霓虹绿图标/进度条/发光边（原版 #2FE081 / #20E080）
                    float k = Mathf.Clamp(p.g / 224f, 0.35f, 1.12f);
                    pixels[i] = new Color32(
                        ClampByte(accent.r * k),
                        ClampByte(accent.g * k),
                        ClampByte(accent.b * k),
                        p.a);
                    modified = true;
                }
                else if (p.g < 145)
                {
                    // CRT 暗绿玻璃背景与暗绿网格线（原版主屏 ~#3D4E3C 亮度约 0.285）
                    float lum = (0.299f * p.r + 0.587f * p.g + 0.114f * p.b) / 255f;
                    float scale = Mathf.Clamp(lum / 0.285f, 0.38f, 1.32f);
                    pixels[i] = new Color32(
                        ClampByte(bg.r * scale),
                        ClampByte(bg.g * scale),
                        ClampByte(bg.b * scale),
                        p.a);
                    modified = true;
                }
            }
            return modified;
        }

        private static bool SpriteContainsTerminalGreen(Sprite sp)
        {
            if (sp == null || sp.texture == null) return false;
            Texture2D readable = SkinPaletteExtractor.CopyTextureReadable(sp.texture);
            if (readable == null) return false;
            try
            {
                Color32[] px = readable.GetPixels32();
                int step = Math.Max(1, px.Length / 10000);
                int hits = 0;
                for (int i = 0; i < px.Length; i += step)
                {
                    Color32 p = px[i];
                    if (p.a < 8) continue;
                    if (p.g - p.r > 4 && p.g - p.b > 2)
                    {
                        hits++;
                        if (hits >= 3) return true;
                    }
                }
                return false;
            }
            finally
            {
                UnityEngine.Object.Destroy(readable);
            }
        }

        private static bool IsExcludedFromTerminalRecolor(WoundView view, Image img)
        {
            if (img == null) return true;
            if (img.gameObject.name == "icon") return true;
            if (view.criticalPanel != null && img.transform.IsChildOf(view.criticalPanel.transform)) return true;

            if (view.limbImages != null)
            {
                for (int i = 0; i < view.limbImages.Length; i++)
                {
                    if (view.limbImages[i] != null && img.transform.IsChildOf(view.limbImages[i].transform))
                        return true;
                }
            }

            Transform cur = img.transform;
            while (cur != null && cur != view.transform)
            {
                string n = cur.name ?? "";
                if (n.Equals("Limbs", StringComparison.OrdinalIgnoreCase)
                    || n.Equals("Fade", StringComparison.OrdinalIgnoreCase)
                    || n.Equals("PanelCritical", StringComparison.OrdinalIgnoreCase)
                    || n.StartsWith("WoundItem", StringComparison.OrdinalIgnoreCase)
                    || n.Equals("NapButton", StringComparison.OrdinalIgnoreCase)
                    || n.Equals("WorkoutButton", StringComparison.OrdinalIgnoreCase)
                    || n.Equals("HandButton", StringComparison.OrdinalIgnoreCase)
                    || n.Equals("SpecialActionButton", StringComparison.OrdinalIgnoreCase)
                    || n.Equals("WorkoutsList", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                cur = cur.parent;
            }
            return false;
        }

        private static bool IsExcludedTextFromTerminalRecolor(WoundView view, Transform t)
        {
            if (t == null) return true;
            if (view.criticalPanel != null && t.IsChildOf(view.criticalPanel.transform)) return true;
            Transform cur = t;
            while (cur != null && cur != view.transform)
            {
                string n = cur.name ?? "";
                if (n.Equals("PanelCritical", StringComparison.OrdinalIgnoreCase)
                    || n.Equals("MiseryText", StringComparison.OrdinalIgnoreCase)
                    || n.Equals("WorkoutsList", StringComparison.OrdinalIgnoreCase)
                    || n.Equals("SpecialActionButton", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                cur = cur.parent;
            }
            return false;
        }

        private static bool IsGreenColor(Color c)
            => c.a > 0.05f && c.g > c.r + 0.12f && c.g > c.b + 0.10f;

        private static byte ClampByte(float v)
        {
            if (v <= 0f) return 0;
            if (v >= 255f) return 255;
            return (byte)Mathf.RoundToInt(v);
        }

        private static void DestroyViewOwnedAssets(ViewBaseline b)
        {
            if (b == null) return;
            for (int i = 0; i < b.OwnedSprites.Count; i++)
            {
                if (b.OwnedSprites[i] != null) UnityEngine.Object.Destroy(b.OwnedSprites[i]);
            }
            b.OwnedSprites.Clear();
            for (int i = 0; i < b.OwnedTextures.Count; i++)
            {
                if (b.OwnedTextures[i] != null) UnityEngine.Object.Destroy(b.OwnedTextures[i]);
            }
            b.OwnedTextures.Clear();
        }

        internal static string DetectLimbSideSuffix(Image outer)
        {
            if (outer == null) return "";
            string n = outer.gameObject.name ?? "";
            if (n.EndsWith("L", StringComparison.Ordinal) || n.IndexOf("Left", StringComparison.OrdinalIgnoreCase) >= 0)
                return "L";
            if (n.EndsWith("R", StringComparison.Ordinal) || n.IndexOf("Right", StringComparison.OrdinalIgnoreCase) >= 0)
                return "R";
            float x = outer.rectTransform.anchoredPosition.x;
            if (Mathf.Abs(x) > 8f) return x < 0f ? "L" : "R";
            return "";
        }

        internal static string MakeRelativePath(string baseDir, string fullPath)
        {
            if (string.IsNullOrEmpty(baseDir) || string.IsNullOrEmpty(fullPath)) return string.Empty;
            if (fullPath.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase) && fullPath.Length > baseDir.Length)
                return fullPath.Substring(baseDir.Length).TrimStart('/', '\\').Replace('\\', '/');
            try
            {
                string normBase = Path.GetFullPath(baseDir).TrimEnd('/', '\\');
                string normFull = Path.GetFullPath(fullPath);
                if (normFull.StartsWith(normBase, StringComparison.OrdinalIgnoreCase) && normFull.Length > normBase.Length)
                    return normFull.Substring(normBase.Length).TrimStart('/', '\\').Replace('\\', '/');
            }
            catch { }
            return string.Empty;
        }

        internal static int DetectSpeciesSubdir(string relPath)
        {
            if (string.IsNullOrEmpty(relPath)) return -1;
            string[] segs = relPath.Replace('\\', '/').Split('/');
            for (int i = 0; i < segs.Length - 1; i++)
            {
                if (MenuPortraitConfigLoader.TryParseCharType(segs[i], out int ct)) return ct;
            }
            return -1;
        }

        private static string GetVanillaSpeciesLabel(int charType)
        {
            try
            {
                switch (charType)
                {
                    case 1: return Locale.GetOther("milky").ToUpper();
                    case 2: return Locale.GetOther("dune").ToUpper();
                    default: return Locale.GetOther("experiment").ToUpper();
                }
            }
            catch
            {
                return charType == 1 ? "MILKY" : (charType == 2 ? "DUNE" : "EXPERIMENT");
            }
        }

        private static void EnsureTmpProps(object tmpObj)
        {
            if (_tmpPropsResolved || tmpObj == null) return;
            _tmpPropsResolved = true;
            var t = tmpObj.GetType();
            _tmpTextProp = t.GetProperty("text", BindingFlags.Public | BindingFlags.Instance);
            _tmpColorProp = t.GetProperty("color", BindingFlags.Public | BindingFlags.Instance);
        }

        private static string TryGetTmpText(object tmpObj)
        {
            if (tmpObj == null) return null;
            EnsureTmpProps(tmpObj);
            if (_tmpTextProp == null || !_tmpTextProp.CanRead) return null;
            try { return _tmpTextProp.GetValue(tmpObj, null) as string; }
            catch { return null; }
        }

        private static void TrySetTmpText(object tmpObj, string value)
        {
            if (tmpObj == null) return;
            EnsureTmpProps(tmpObj);
            if (_tmpTextProp == null || !_tmpTextProp.CanWrite) return;
            try { _tmpTextProp.SetValue(tmpObj, value, null); }
            catch { }
        }

        private static Color TryGetTmpColor(object tmpObj)
        {
            if (tmpObj == null) return Color.white;
            EnsureTmpProps(tmpObj);
            if (_tmpColorProp == null || !_tmpColorProp.CanRead) return Color.white;
            try
            {
                object v = _tmpColorProp.GetValue(tmpObj, null);
                if (v is Color c) return c;
            }
            catch { }
            return Color.white;
        }

        private static void TrySetTmpColor(object tmpObj, Color c)
        {
            if (tmpObj == null) return;
            EnsureTmpProps(tmpObj);
            if (_tmpColorProp == null || !_tmpColorProp.CanWrite) return;
            try { _tmpColorProp.SetValue(tmpObj, c, null); }
            catch { }
        }
    }
}
