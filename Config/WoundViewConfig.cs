using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SkinSyncMod
{
    /// <summary>解析并缓存皮肤目录下的 WoundView/woundview.json（或根目录 woundview.json）医疗终端配色与物种名配置。</summary>
    internal static class WoundViewConfigLoader
    {
        internal const string ConfigFileName = "woundview.json";

        internal sealed class SectionOverride
        {
            public Color? PanelBgColor;
            public Color? PanelAccentColor;
            public Color? PanelTextColor;
            public Color? PanelCritTextColor;
            public bool? ColoredMuscleDamageTint;
            public string SpeciesLabel;
            public Dictionary<string, string> SpeciesLocales;
        }

        internal sealed class Config
        {
            public int Version = 1;
            public SectionOverride Root = new SectionOverride();
            public Dictionary<int, SectionOverride> ByCharacter = new Dictionary<int, SectionOverride>();
        }

        internal sealed class ResolvedTheme
        {
            public Color? PanelBgColor;
            public Color? PanelAccentColor;
            public Color? PanelTextColor;
            public Color? PanelCritTextColor;
            public bool ColoredMuscleDamageTint = true;
            public string SpeciesLabel;

            internal bool HasPanelColors
                => PanelBgColor.HasValue
                || PanelAccentColor.HasValue
                || PanelTextColor.HasValue
                || PanelCritTextColor.HasValue;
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

        internal static bool IsWoundViewConfigRelPath(string relPath)
        {
            if (string.IsNullOrEmpty(relPath)) return false;
            string norm = relPath.Replace('\\', '/').TrimStart('/');
            return norm.Equals(ConfigFileName, StringComparison.OrdinalIgnoreCase)
                || norm.Equals("WoundView/" + ConfigFileName, StringComparison.OrdinalIgnoreCase);
        }

        internal static Config Load(string skinId)
        {
            if (string.IsNullOrEmpty(skinId)) return null;
            if (_cache.TryGetValue(skinId, out var cached)) return cached;
            if (_missing.Contains(skinId)) return null;

            Config parsed = null;
            string skinDir = SkinPathResolver.GetSkinDir(skinId);
            if (!string.IsNullOrEmpty(skinDir) && Directory.Exists(skinDir))
            {
                string nested = Path.Combine(skinDir, "WoundView", ConfigFileName);
                string direct = Path.Combine(skinDir, ConfigFileName);
                string hit = File.Exists(nested) ? nested : (File.Exists(direct) ? direct : null);
                if (!string.IsNullOrEmpty(hit))
                {
                    try { parsed = Parse(File.ReadAllText(hit, Encoding.UTF8)); }
                    catch (Exception ex) { ModLog.Warning($"读取 {ConfigFileName} 失败 ({skinId})：{ex.Message}"); }
                }
            }

            if (parsed == null)
            {
                var pack = SkinPackCodec.GetInMemory(skinId);
                if (pack != null)
                {
                    foreach (var kv in pack)
                    {
                        if (!IsWoundViewConfigRelPath(kv.Key) || kv.Value == null || kv.Value.Length == 0) continue;
                        parsed = Parse(Encoding.UTF8.GetString(kv.Value));
                        if (parsed != null) break;
                    }
                }
            }

            if (parsed != null) _cache[skinId] = parsed;
            else _missing.Add(skinId);
            return parsed;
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
                        if (MenuPortraitConfigLoader.TryParseCharType(prop.Name, out int ct)
                            && prop.Value is JObject secObj)
                        {
                            cfg.ByCharacter[ct] = ParseSection(secObj);
                        }
                    }
                }
                return cfg;
            }
            catch (Exception ex)
            {
                ModLog.Warning($"解析 {ConfigFileName} 失败：{ex.Message}");
                return null;
            }
        }

        internal static ResolvedTheme Resolve(Config cfg, int charType, string langName)
        {
            if (cfg == null) return null;
            var dst = new ResolvedTheme();
            ApplySection(dst, cfg.Root, langName);
            if (cfg.ByCharacter != null && cfg.ByCharacter.TryGetValue(charType, out var charSec))
            {
                ApplySection(dst, charSec, langName);
            }
            return dst;
        }

        private static SectionOverride ParseSection(JObject obj)
        {
            var sec = new SectionOverride
            {
                PanelBgColor = DialogueConfigLoader.ParseHexColor(
                    ReadString(obj, "panelColor") ?? ReadString(obj, "panelBgColor")),
                PanelAccentColor = DialogueConfigLoader.ParseHexColor(
                    ReadString(obj, "panelAccentColor") ?? ReadString(obj, "accentColor")),
                PanelTextColor = DialogueConfigLoader.ParseHexColor(
                    ReadString(obj, "panelTextColor") ?? ReadString(obj, "normalTextColor")),
                PanelCritTextColor = DialogueConfigLoader.ParseHexColor(
                    ReadString(obj, "panelCritTextColor") ?? ReadString(obj, "critTextColor")),
                ColoredMuscleDamageTint = ReadBool(obj, "coloredMuscleDamageTint"),
                SpeciesLabel = ReadString(obj, "speciesLabel"),
            };

            if (obj["locales"] is JObject locObj)
            {
                var locs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in locObj.Properties())
                {
                    if (prop.Value is JObject entry)
                    {
                        string lbl = ReadString(entry, "speciesLabel");
                        if (!string.IsNullOrEmpty(lbl)) locs[prop.Name] = lbl;
                    }
                    else if (prop.Value != null && prop.Value.Type == JTokenType.String)
                    {
                        string lbl = prop.Value.Value<string>();
                        if (!string.IsNullOrEmpty(lbl)) locs[prop.Name] = lbl;
                    }
                }
                if (locs.Count > 0) sec.SpeciesLocales = locs;
            }

            return sec;
        }

        private static void ApplySection(ResolvedTheme dst, SectionOverride src, string langName)
        {
            if (src == null) return;
            if (src.PanelBgColor.HasValue) dst.PanelBgColor = src.PanelBgColor;
            if (src.PanelAccentColor.HasValue) dst.PanelAccentColor = src.PanelAccentColor;
            if (src.PanelTextColor.HasValue) dst.PanelTextColor = src.PanelTextColor;
            if (src.PanelCritTextColor.HasValue) dst.PanelCritTextColor = src.PanelCritTextColor;
            if (src.ColoredMuscleDamageTint.HasValue) dst.ColoredMuscleDamageTint = src.ColoredMuscleDamageTint.Value;
            if (!string.IsNullOrEmpty(src.SpeciesLabel)) dst.SpeciesLabel = src.SpeciesLabel;

            if (src.SpeciesLocales != null && src.SpeciesLocales.Count > 0
                && MenuPortraitConfigLoader.TryMatchLocale(src.SpeciesLocales, langName, out string localized)
                && !string.IsNullOrEmpty(localized))
            {
                dst.SpeciesLabel = localized;
            }
        }

        private static string ReadString(JObject obj, string key)
        {
            var tok = obj[key];
            if (tok == null || tok.Type != JTokenType.String) return null;
            string s = tok.Value<string>();
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }

        private static int? ReadInt(JObject obj, string key)
        {
            var tok = obj[key];
            if (tok == null) return null;
            if (tok.Type == JTokenType.Integer) return tok.Value<int>();
            return null;
        }

        private static bool? ReadBool(JObject obj, string key)
        {
            var tok = obj[key];
            if (tok == null || tok.Type != JTokenType.Boolean) return null;
            return tok.Value<bool>();
        }
    }
}
