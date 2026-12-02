using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SkinSyncMod
{
    /// <summary>解析并缓存皮肤目录下的 Menu/menu.json 主界面立绘与选角档案配置。</summary>
    internal static class MenuPortraitConfigLoader
    {
        internal const string MenuDirName = "Menu";
        internal const string ConfigFileName = "menu.json";

        internal sealed class LocaleTextOverride
        {
            public string SelectName;
            public string SelectDesc;
            public string SelectQuirks;
        }

        internal sealed class SectionOverride
        {
            public bool? HideOriginalOutline;
            public bool? HideOriginalShine;
            public bool? HideOriginalSelectFrame;
            public bool? PreserveAspect;
            public bool? SelectPreserveAspect;
            public bool? PointFilter;
            public float? PortraitOffsetX;
            public float? PortraitOffsetY;
            public float? PortraitScale;
            public float? SelectOffsetX;
            public float? SelectOffsetY;
            public float? SelectScale;
            public float? TitleOffsetX;
            public float? TitleOffsetY;
            public string SelectName;
            public string SelectDesc;
            public string SelectQuirks;
            public Dictionary<string, LocaleTextOverride> Locales;
        }

        internal sealed class Config
        {
            public int Version = 1;
            public SectionOverride Root = new SectionOverride();
            public Dictionary<int, SectionOverride> ByCharacter = new Dictionary<int, SectionOverride>();
        }

        internal sealed class ResolvedSettings
        {
            public bool HideOriginalOutline = true;
            public bool HideOriginalShine = true;
            public bool HideOriginalSelectFrame = true;
            public bool PreserveAspect = true;
            public bool SelectPreserveAspect = true;
            public bool? PointFilter;
            public float PortraitOffsetX;
            public float PortraitOffsetY;
            public float PortraitScale = 1f;
            public float SelectOffsetX;
            public float SelectOffsetY;
            public float SelectScale = 1f;
            public float TitleOffsetX;
            public float TitleOffsetY;
            public string SelectName;
            public string SelectDesc;
            public string SelectQuirks;
        }

        private static readonly Dictionary<string, Config> _cache
            = new Dictionary<string, Config>(StringComparer.Ordinal);
        private static readonly HashSet<string> _missing
            = new HashSet<string>(StringComparer.Ordinal);

        internal static void Invalidate(string skinId = null)
        {
            if (string.IsNullOrEmpty(skinId))
            {
                _cache.Clear();
                _missing.Clear();
                return;
            }
            _cache.Remove(skinId);
            _missing.Remove(skinId);
        }

        internal static string GetMenuDir(string skinId)
        {
            string skinDir = SkinPathResolver.GetSkinDir(skinId);
            if (string.IsNullOrEmpty(skinDir)) return "";
            string menuDir = Path.Combine(skinDir, MenuDirName);
            return Directory.Exists(menuDir) ? menuDir : "";
        }

        internal static bool IsMenuRelPath(string relPath)
        {
            if (string.IsNullOrEmpty(relPath)) return false;
            string norm = relPath.Replace('\\', '/').TrimStart('/');
            return norm.Equals(MenuDirName, StringComparison.OrdinalIgnoreCase)
                || norm.StartsWith(MenuDirName + "/", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsInsideMenuSubdir(string skinRoot, string filePath)
        {
            if (string.IsNullOrEmpty(skinRoot) || string.IsNullOrEmpty(filePath)) return false;
            try
            {
                string root = Path.GetFullPath(skinRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string full = Path.GetFullPath(filePath);
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
                if (full.Length <= root.Length) return false;
                string rel = full.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return IsMenuRelPath(rel);
            }
            catch
            {
                return false;
            }
        }

        internal static bool HasMenuAssets(string skinId)
        {
            string menuDir = GetMenuDir(skinId);
            if (string.IsNullOrEmpty(menuDir)) return false;
            try
            {
                foreach (string fp in Directory.EnumerateFiles(menuDir, "*", SearchOption.AllDirectories))
                {
                    if (fp.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                        || fp.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        internal static Config Load(string skinId)
        {
            if (string.IsNullOrEmpty(skinId)) return null;
            if (_cache.TryGetValue(skinId, out var cached)) return cached;
            if (_missing.Contains(skinId)) return null;

            string menuDir = GetMenuDir(skinId);
            if (string.IsNullOrEmpty(menuDir))
            {
                _missing.Add(skinId);
                return null;
            }

            string cfgPath = Path.Combine(menuDir, ConfigFileName);
            if (!File.Exists(cfgPath))
            {
                _missing.Add(skinId);
                return null;
            }

            try
            {
                var parsed = Parse(File.ReadAllText(cfgPath));
                if (parsed != null) _cache[skinId] = parsed;
                else _missing.Add(skinId);
                return parsed;
            }
            catch (Exception ex)
            {
                ModLog.Warning($"读取 Menu/{ConfigFileName} 失败 ({skinId})：{ex.Message}");
                _missing.Add(skinId);
                return null;
            }
        }

        internal static Config Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var rootObj = JObject.Parse(json);
                var cfg = new Config
                {
                    Version = ReadInt(rootObj, "version") ?? 1,
                    Root = ParseSection(rootObj),
                };

                if (rootObj["byCharacter"] is JObject byCharObj)
                {
                    foreach (var prop in byCharObj.Properties())
                    {
                        if (TryParseCharType(prop.Name, out int ct) && prop.Value is JObject secObj)
                        {
                            cfg.ByCharacter[ct] = ParseSection(secObj);
                        }
                    }
                }
                return cfg;
            }
            catch (Exception ex)
            {
                ModLog.Warning($"解析 Menu/{ConfigFileName} 失败：{ex.Message}");
                return null;
            }
        }

        internal static ResolvedSettings Resolve(Config cfg, int charType, string langName)
        {
            var result = new ResolvedSettings();
            if (cfg == null) return result;

            ApplySection(result, cfg.Root, langName);
            if (cfg.ByCharacter != null && cfg.ByCharacter.TryGetValue(charType, out var charSec))
            {
                ApplySection(result, charSec, langName);
            }
            return result;
        }

        /// <summary>在皮肤 Menu/ 目录下按「物种目录优先、根目录兜底」解析贴图路径，兼容别名与大小写。</summary>
        internal static string FindTextureFile(string menuDir, int charType, params string[] candidateFileNames)
        {
            if (string.IsNullOrEmpty(menuDir) || !Directory.Exists(menuDir) || candidateFileNames == null)
                return null;

            string speciesDir = FindSubDirCaseInsensitive(menuDir, GetSpeciesFolderName(charType));
            if (!string.IsNullOrEmpty(speciesDir))
            {
                string hit = FindFileCaseInsensitive(speciesDir, candidateFileNames);
                if (!string.IsNullOrEmpty(hit)) return hit;
            }

            return FindFileCaseInsensitive(menuDir, candidateFileNames);
        }

        /// <summary>仅在指定物种的 Menu/&lt;Species&gt;/ 目录中查找贴图，不回退到根目录。</summary>
        internal static string FindSpeciesOnlyTextureFile(string menuDir, int charType, params string[] candidateFileNames)
        {
            if (string.IsNullOrEmpty(menuDir) || !Directory.Exists(menuDir) || candidateFileNames == null)
                return null;
            string speciesDir = FindSubDirCaseInsensitive(menuDir, GetSpeciesFolderName(charType));
            return string.IsNullOrEmpty(speciesDir) ? null : FindFileCaseInsensitive(speciesDir, candidateFileNames);
        }

        internal static string FindRootOnlyTextureFile(string menuDir, params string[] candidateFileNames)
        {
            if (string.IsNullOrEmpty(menuDir) || !Directory.Exists(menuDir) || candidateFileNames == null)
                return null;
            return FindFileCaseInsensitive(menuDir, candidateFileNames);
        }

        internal static string GetSpeciesFolderName(int charType)
        {
            switch (charType)
            {
                case 1: return "Milky";
                case 2: return "Dune";
                default: return "Experiment";
            }
        }

        internal static bool TryParseCharType(string key, out int charType)
        {
            charType = 0;
            if (string.IsNullOrWhiteSpace(key)) return false;
            string k = key.Trim();
            if (k == "0" || k.Equals("Experiment", StringComparison.OrdinalIgnoreCase) || k.Equals("Exp", StringComparison.OrdinalIgnoreCase))
            {
                charType = 0;
                return true;
            }
            if (k == "1" || k.Equals("Milky", StringComparison.OrdinalIgnoreCase))
            {
                charType = 1;
                return true;
            }
            if (k == "2" || k.Equals("Dune", StringComparison.OrdinalIgnoreCase))
            {
                charType = 2;
                return true;
            }
            return false;
        }

        internal static bool TryMatchLocale<T>(Dictionary<string, T> map, string langName, out T value)
        {
            value = default;
            if (map == null || map.Count == 0 || string.IsNullOrWhiteSpace(langName)) return false;
            if (map.TryGetValue(langName, out value)) return true;

            string norm = langName.Trim();
            foreach (var kv in map)
            {
                if (string.Equals(kv.Key, norm, StringComparison.OrdinalIgnoreCase))
                {
                    value = kv.Value;
                    return true;
                }
            }

            // 兼容游戏社区中文包（如 wiki-translations-official-*）及简写语言码 zh/en
            bool isChinese = norm.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                || norm.IndexOf("chinese", StringComparison.OrdinalIgnoreCase) >= 0
                || norm.IndexOf("wiki-translations", StringComparison.OrdinalIgnoreCase) >= 0;
            string prefix = isChinese ? "zh" : (norm.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en" : null);
            if (prefix != null)
            {
                foreach (var kv in map)
                {
                    if (kv.Key.Equals(prefix, StringComparison.OrdinalIgnoreCase)
                        || kv.Key.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase)
                        || kv.Key.StartsWith(prefix + "_", StringComparison.OrdinalIgnoreCase))
                    {
                        value = kv.Value;
                        return true;
                    }
                }
            }

            return false;
        }

        private static SectionOverride ParseSection(JObject obj)
        {
            var sec = new SectionOverride
            {
                HideOriginalOutline = ReadBool(obj, "hideOriginalOutline"),
                HideOriginalShine = ReadBool(obj, "hideOriginalShine"),
                HideOriginalSelectFrame = ReadBool(obj, "hideOriginalSelectFrame"),
                PreserveAspect = ReadBool(obj, "preserveAspect"),
                SelectPreserveAspect = ReadBool(obj, "selectPreserveAspect"),
                PointFilter = ReadBool(obj, "pointFilter"),
                PortraitOffsetX = ClampFinite(ReadFloat(obj, "portraitOffsetX"), -4000f, 4000f),
                PortraitOffsetY = ClampFinite(ReadFloat(obj, "portraitOffsetY"), -4000f, 4000f),
                PortraitScale = ClampFinite(ReadFloat(obj, "portraitScale"), 0.1f, 5f),
                SelectOffsetX = ClampFinite(ReadFloat(obj, "selectOffsetX"), -4000f, 4000f),
                SelectOffsetY = ClampFinite(ReadFloat(obj, "selectOffsetY"), -4000f, 4000f),
                SelectScale = ClampFinite(ReadFloat(obj, "selectScale"), 0.1f, 5f),
                TitleOffsetX = ClampFinite(ReadFloat(obj, "titleOffsetX"), -4000f, 4000f),
                TitleOffsetY = ClampFinite(ReadFloat(obj, "titleOffsetY"), -4000f, 4000f),
                SelectName = ReadString(obj, "selectName"),
                SelectDesc = ReadString(obj, "selectDesc"),
                SelectQuirks = ReadString(obj, "selectQuirks"),
            };

            if (obj["locales"] is JObject locObj)
            {
                var locales = new Dictionary<string, LocaleTextOverride>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in locObj.Properties())
                {
                    if (prop.Value is JObject entry)
                    {
                        locales[prop.Name] = new LocaleTextOverride
                        {
                            SelectName = ReadString(entry, "selectName"),
                            SelectDesc = ReadString(entry, "selectDesc"),
                            SelectQuirks = ReadString(entry, "selectQuirks"),
                        };
                    }
                }
                if (locales.Count > 0) sec.Locales = locales;
            }
            return sec;
        }

        private static void ApplySection(ResolvedSettings dst, SectionOverride src, string langName)
        {
            if (src == null) return;
            if (src.HideOriginalOutline.HasValue) dst.HideOriginalOutline = src.HideOriginalOutline.Value;
            if (src.HideOriginalShine.HasValue) dst.HideOriginalShine = src.HideOriginalShine.Value;
            if (src.HideOriginalSelectFrame.HasValue) dst.HideOriginalSelectFrame = src.HideOriginalSelectFrame.Value;
            if (src.PreserveAspect.HasValue) dst.PreserveAspect = src.PreserveAspect.Value;
            if (src.SelectPreserveAspect.HasValue) dst.SelectPreserveAspect = src.SelectPreserveAspect.Value;
            if (src.PointFilter.HasValue) dst.PointFilter = src.PointFilter.Value;
            if (src.PortraitOffsetX.HasValue) dst.PortraitOffsetX = src.PortraitOffsetX.Value;
            if (src.PortraitOffsetY.HasValue) dst.PortraitOffsetY = src.PortraitOffsetY.Value;
            if (src.PortraitScale.HasValue) dst.PortraitScale = src.PortraitScale.Value;
            if (src.SelectOffsetX.HasValue) dst.SelectOffsetX = src.SelectOffsetX.Value;
            if (src.SelectOffsetY.HasValue) dst.SelectOffsetY = src.SelectOffsetY.Value;
            if (src.SelectScale.HasValue) dst.SelectScale = src.SelectScale.Value;
            if (src.TitleOffsetX.HasValue) dst.TitleOffsetX = src.TitleOffsetX.Value;
            if (src.TitleOffsetY.HasValue) dst.TitleOffsetY = src.TitleOffsetY.Value;
            if (!string.IsNullOrEmpty(src.SelectName)) dst.SelectName = src.SelectName;
            if (!string.IsNullOrEmpty(src.SelectDesc)) dst.SelectDesc = src.SelectDesc;
            if (!string.IsNullOrEmpty(src.SelectQuirks)) dst.SelectQuirks = src.SelectQuirks;

            if (TryMatchLocale(src.Locales, langName, out var loc) && loc != null)
            {
                if (!string.IsNullOrEmpty(loc.SelectName)) dst.SelectName = loc.SelectName;
                if (!string.IsNullOrEmpty(loc.SelectDesc)) dst.SelectDesc = loc.SelectDesc;
                if (!string.IsNullOrEmpty(loc.SelectQuirks)) dst.SelectQuirks = loc.SelectQuirks;
            }
        }

        private static string FindSubDirCaseInsensitive(string parentDir, string dirName)
        {
            if (string.IsNullOrEmpty(parentDir) || string.IsNullOrEmpty(dirName)) return null;
            string direct = Path.Combine(parentDir, dirName);
            if (Directory.Exists(direct)) return direct;
            try
            {
                foreach (string sub in Directory.GetDirectories(parentDir))
                {
                    if (string.Equals(Path.GetFileName(sub), dirName, StringComparison.OrdinalIgnoreCase))
                        return sub;
                }
            }
            catch { }
            return null;
        }

        private static string FindFileCaseInsensitive(string dir, string[] candidateNames)
        {
            for (int i = 0; i < candidateNames.Length; i++)
            {
                string direct = Path.Combine(dir, candidateNames[i]);
                if (File.Exists(direct)) return direct;
            }
            try
            {
                string[] all = Directory.GetFiles(dir, "*.png", SearchOption.TopDirectoryOnly);
                for (int c = 0; c < candidateNames.Length; c++)
                {
                    string want = candidateNames[c];
                    for (int i = 0; i < all.Length; i++)
                    {
                        if (string.Equals(Path.GetFileName(all[i]), want, StringComparison.OrdinalIgnoreCase))
                            return all[i];
                    }
                }
            }
            catch { }
            return null;
        }

        private static bool? ReadBool(JObject obj, string key)
        {
            var tok = obj[key];
            if (tok == null || tok.Type == JTokenType.Null) return null;
            if (tok.Type == JTokenType.Boolean) return tok.Value<bool>();
            return null;
        }

        private static int? ReadInt(JObject obj, string key)
        {
            var tok = obj[key];
            if (tok == null || tok.Type == JTokenType.Null) return null;
            if (tok.Type == JTokenType.Integer) return tok.Value<int>();
            return null;
        }

        private static float? ReadFloat(JObject obj, string key)
        {
            var tok = obj[key];
            if (tok == null || tok.Type == JTokenType.Null) return null;
            if (tok.Type == JTokenType.Float || tok.Type == JTokenType.Integer) return tok.Value<float>();
            return null;
        }

        private static string ReadString(JObject obj, string key)
        {
            var tok = obj[key];
            if (tok == null || tok.Type != JTokenType.String) return null;
            return tok.Value<string>();
        }

        private static float? ClampFinite(float? v, float min, float max)
        {
            if (!v.HasValue || float.IsNaN(v.Value) || float.IsInfinity(v.Value)) return null;
            return Mathf.Clamp(v.Value, min, max);
        }
    }
}
