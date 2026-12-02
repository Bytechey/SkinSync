using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SkinSyncMod
{
    /// <summary>解析、缓存与导出皮肤目录下的 dialogue.json 角色语音字幕及暂停语录配置。</summary>
    internal static class DialogueConfigLoader
    {
        internal const string ConfigFileName = "dialogue.json";
        internal const string TemplateFileName = "dialogue.template.json";

        internal enum MergeMode
        {
            Replace,
            Append,
        }

        internal enum DialogueEntryScope
        {
            RootLines,
            RootLocale,
            ByCharLines,
            ByCharLocale,
            PauseQuotes,
            PauseQuotesLocale,
        }

        internal sealed class LineSection
        {
            public MergeMode? Mode;
            public Dictionary<string, List<string>> Lines
                = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, Dictionary<string, List<string>>> Locales
                = new Dictionary<string, Dictionary<string, List<string>>>(StringComparer.OrdinalIgnoreCase);
        }

        internal sealed class Config
        {
            public int Version = 1;
            public MergeMode Mode = MergeMode.Replace;
            public Color? TextColor;
            public char[] FullMouthChars;
            public char[] UnderwaterChars;
            public LineSection Root = new LineSection();
            public Dictionary<int, LineSection> ByCharacter = new Dictionary<int, LineSection>();
            public Dictionary<string, List<string>> PauseQuotes
                = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, Dictionary<string, List<string>>> PauseQuotesLocales
                = new Dictionary<string, Dictionary<string, List<string>>>(StringComparer.OrdinalIgnoreCase);

            internal int CountConfiguredLineKeys()
            {
                var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                CollectKeys(Root, keys);
                foreach (var sec in ByCharacter.Values) CollectKeys(sec, keys);
                return keys.Count;
            }

            private static void CollectKeys(LineSection sec, HashSet<string> keys)
            {
                if (sec == null) return;
                foreach (var k in sec.Lines.Keys) keys.Add(k);
                foreach (var loc in sec.Locales.Values)
                {
                    foreach (var k in loc.Keys) keys.Add(k);
                }
            }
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

        internal static Config Load(string skinId)
        {
            if (string.IsNullOrEmpty(skinId)) return null;
            if (_cache.TryGetValue(skinId, out var cached)) return cached;
            if (_missing.Contains(skinId)) return null;

            Config parsed = null;
            string skinDir = SkinPathResolver.GetSkinDir(skinId);
            if (!string.IsNullOrEmpty(skinDir) && Directory.Exists(skinDir))
            {
                string path = Path.Combine(skinDir, ConfigFileName);
                if (File.Exists(path))
                {
                    try { parsed = Parse(File.ReadAllText(path, Encoding.UTF8)); }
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
                        if (!kv.Key.Equals(ConfigFileName, StringComparison.OrdinalIgnoreCase)
                            || kv.Value == null || kv.Value.Length == 0)
                        {
                            continue;
                        }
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
                    Mode = ParseMergeMode(ReadString(rootObj, "mode")) ?? MergeMode.Replace,
                    TextColor = ParseHexColor(ReadString(rootObj, "textColor")),
                    FullMouthChars = ParseCharPool(ReadString(rootObj, "fullMouthChars")),
                    UnderwaterChars = ParseCharPool(ReadString(rootObj, "underwaterChars")),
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

                if (rootObj["pauseQuotes"] is JObject pqObj)
                {
                    ParseLineMapInto(pqObj, cfg.PauseQuotes);
                }
                if (rootObj["pauseQuotesLocales"] is JObject pqlObj)
                {
                    foreach (var prop in pqlObj.Properties())
                    {
                        if (prop.Value is JObject mapObj)
                        {
                            var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                            ParseLineMapInto(mapObj, map);
                            if (map.Count > 0) cfg.PauseQuotesLocales[prop.Name] = map;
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

        /// <summary>按「物种分表 > 当前语言 > 顶层 lines」解析指定台词 key，未命中返回 null 以沿用原版。</summary>
        internal static List<string> ResolveLines(
            Config cfg,
            string key,
            int charType,
            string langName,
            List<string> vanillaLines)
        {
            if (cfg == null || string.IsNullOrEmpty(key)) return null;

            List<string> custom = null;
            MergeMode mode = cfg.Mode;

            if (cfg.ByCharacter != null && cfg.ByCharacter.TryGetValue(charType, out var charSec))
            {
                custom = LookupInSection(charSec, key, langName);
                if (custom != null && charSec.Mode.HasValue) mode = charSec.Mode.Value;
            }

            if (custom == null)
            {
                custom = LookupInSection(cfg.Root, key, langName);
                if (custom != null && cfg.Root.Mode.HasValue) mode = cfg.Root.Mode.Value;
            }

            if (custom == null || custom.Count == 0) return null;

            if (mode == MergeMode.Append && vanillaLines != null && vanillaLines.Count > 0)
            {
                var merged = new List<string>(vanillaLines.Count + custom.Count);
                merged.AddRange(vanillaLines);
                merged.AddRange(custom);
                return merged;
            }

            return new List<string>(custom);
        }

        /// <summary>按「pauseQuotesLocales[当前语言] > pauseQuotes」解析暂停界面语录候选列表。</summary>
        internal static List<string> ResolvePauseQuotes(Config cfg, string type, string langName)
        {
            if (cfg == null || string.IsNullOrEmpty(type)) return null;

            if (MenuPortraitConfigLoader.TryMatchLocale(cfg.PauseQuotesLocales, langName, out var locMap)
                && locMap != null && locMap.TryGetValue(type, out var locList) && locList.Count > 0)
            {
                return locList;
            }

            if (cfg.PauseQuotes != null && cfg.PauseQuotes.TryGetValue(type, out var list) && list.Count > 0)
            {
                return list;
            }
            return null;
        }

        /// <summary>判断是否为游戏内商人 NPC 独占台词 key，用于导出玩家台词模板时过滤噪声条目。</summary>
        internal static bool IsTraderOnlyKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return true;
            if (key.StartsWith("trader", StringComparison.OrdinalIgnoreCase)) return true;
            if (key.EndsWith("response", StringComparison.OrdinalIgnoreCase)
                && !key.Equals("swingresponse", StringComparison.OrdinalIgnoreCase)
                && !key.Equals("labresponse", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        /// <summary>基于当前游戏已加载的语言包，为指定皮肤导出 dialogue.template.json 玩家台词模板。</summary>
        internal static bool ExportTemplateForSkin(string skinId, out string outputPath, out string error)
        {
            outputPath = "";
            error = "";
            if (string.IsNullOrEmpty(skinId))
            {
                error = "未选择皮肤";
                return false;
            }

            string skinDir = SkinPathResolver.GetSkinDir(skinId);
            if (string.IsNullOrEmpty(skinDir) || !Directory.Exists(skinDir))
            {
                error = "皮肤目录不存在";
                return false;
            }

            try
            {
                if (Locale.currentLang == null) Locale.LoadLanguage();
            }
            catch (Exception ex)
            {
                error = "读取游戏语言包失败：" + ex.Message;
                return false;
            }

            var lang = Locale.currentLang;
            if (lang == null || lang.character == null || lang.character.Length == 0)
            {
                error = "游戏语言包尚未就绪";
                return false;
            }

            string langName = string.IsNullOrEmpty(Locale.currentLangName) ? "EN" : Locale.currentLangName;
            string json = BuildTemplateJson(lang, langName);
            outputPath = Path.Combine(skinDir, TemplateFileName);
            try
            {
                File.WriteAllText(outputPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        internal static string BuildTemplateJson(Language lang, string langName)
        {
            var root = new JObject
            {
                ["version"] = 1,
                ["mode"] = "replace",
                ["textColor"] = "",
                ["fullMouthChars"] = "",
                ["underwaterChars"] = "",
            };

            var linesObj = new JObject();
            if (lang?.character != null && lang.character.Length > 0 && lang.character[0] != null)
            {
                var keys = new List<string>();
                foreach (var k in lang.character[0].Keys)
                {
                    if (!IsTraderOnlyKey(k)) keys.Add(k);
                }
                keys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < keys.Count; i++)
                {
                    string k = keys[i];
                    var arr = new JArray();
                    if (lang.character[0].TryGetValue(k, out var src) && src != null)
                    {
                        for (int j = 0; j < src.Count; j++) arr.Add(src[j]);
                    }
                    linesObj[k] = arr;
                }
            }
            root["lines"] = linesObj;

            var localesObj = new JObject
            {
                [string.IsNullOrEmpty(langName) ? "zh-CN" : langName] = new JObject(),
            };
            root["locales"] = localesObj;

            root["byCharacter"] = new JObject
            {
                ["Experiment"] = new JObject { ["lines"] = new JObject() },
                ["Milky"] = new JObject { ["lines"] = new JObject() },
                ["Dune"] = new JObject { ["lines"] = new JObject() },
            };

            var pauseObj = new JObject();
            if (lang?.pauseQuotes != null)
            {
                var pKeys = new List<string>(lang.pauseQuotes.Keys);
                pKeys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < pKeys.Count; i++)
                {
                    string pk = pKeys[i];
                    var arr = new JArray();
                    if (lang.pauseQuotes.TryGetValue(pk, out var src) && src != null)
                    {
                        for (int j = 0; j < src.Count; j++) arr.Add(src[j]);
                    }
                    pauseObj[pk] = arr;
                }
            }
            root["pauseQuotes"] = pauseObj;

            return root.ToString(Formatting.Indented);
        }

        /// <summary>无损更新皮肤 dialogue.json 中的单条台词或暂停语录；传空列表则移除该自定义项恢复原版。</summary>
        internal static bool SaveEntryLines(
            string skinId,
            DialogueEntryScope scope,
            int charType,
            string locale,
            string key,
            IReadOnlyList<string> lines,
            out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(skinId) || string.IsNullOrWhiteSpace(key))
            {
                error = "无效的皮肤或台词键名";
                return false;
            }
            if (!TryLoadOrCreateRootObject(skinId, out string path, out JObject root, out error))
            {
                return false;
            }

            bool hasLines = lines != null && lines.Count > 0;
            JObject mapObj = ResolveTargetLineMap(root, scope, charType, locale, createIfMissing: hasLines);
            if (mapObj != null)
            {
                if (hasLines)
                {
                    var arr = new JArray();
                    for (int i = 0; i < lines.Count; i++)
                    {
                        if (!string.IsNullOrWhiteSpace(lines[i])) arr.Add(lines[i]);
                    }
                    if (arr.Count > 0) mapObj[key] = arr;
                    else mapObj.Remove(key);
                }
                else
                {
                    mapObj.Remove(key);
                }
            }

            return WriteRootObject(skinId, path, root, out error);
        }

        /// <summary>无损更新皮肤 dialogue.json 顶层合并模式、字幕颜色与口齿扭曲字符。</summary>
        internal static bool SaveHeaderSettings(
            string skinId,
            MergeMode mode,
            string textColorHex,
            string fullMouthChars,
            string underwaterChars,
            out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(skinId))
            {
                error = "未选择皮肤";
                return false;
            }
            if (!TryLoadOrCreateRootObject(skinId, out string path, out JObject root, out error))
            {
                return false;
            }

            root["mode"] = mode == MergeMode.Append ? "append" : "replace";
            root["textColor"] = string.IsNullOrWhiteSpace(textColorHex) ? "" : textColorHex.Trim();
            root["fullMouthChars"] = fullMouthChars ?? "";
            root["underwaterChars"] = underwaterChars ?? "";
            return WriteRootObject(skinId, path, root, out error);
        }

        private static bool TryLoadOrCreateRootObject(string skinId, out string path, out JObject root, out string error)
        {
            path = "";
            root = null;
            error = "";
            string skinDir = SkinPathResolver.GetSkinDir(skinId);
            if (string.IsNullOrEmpty(skinDir) || !Directory.Exists(skinDir))
            {
                error = "皮肤目录不存在";
                return false;
            }

            path = Path.Combine(skinDir, ConfigFileName);
            if (File.Exists(path))
            {
                try
                {
                    root = JObject.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (root["version"] == null) root["version"] = 1;
                    return true;
                }
                catch (Exception ex)
                {
                    error = "现有 dialogue.json 解析失败：" + ex.Message;
                    return false;
                }
            }

            root = new JObject
            {
                ["version"] = 1,
                ["mode"] = "replace",
                ["textColor"] = "",
                ["fullMouthChars"] = "",
                ["underwaterChars"] = "",
                ["lines"] = new JObject(),
            };
            return true;
        }

        private static bool WriteRootObject(string skinId, string path, JObject root, out string error)
        {
            error = "";
            try
            {
                string json = root.ToString(Formatting.Indented);
                File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                Invalidate(skinId);
                SkinPackCodec.InvalidatePackCache(skinId);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static JObject ResolveTargetLineMap(
            JObject root, DialogueEntryScope scope, int charType, string locale, bool createIfMissing)
        {
            switch (scope)
            {
                case DialogueEntryScope.RootLines:
                    return GetOrCreateChildObject(root, "lines", createIfMissing);
                case DialogueEntryScope.RootLocale:
                {
                    var locales = GetOrCreateChildObject(root, "locales", createIfMissing);
                    return locales != null && !string.IsNullOrEmpty(locale)
                        ? GetOrCreateChildObject(locales, locale, createIfMissing)
                        : null;
                }
                case DialogueEntryScope.ByCharLines:
                {
                    var byChar = GetOrCreateChildObject(root, "byCharacter", createIfMissing);
                    var sec = byChar != null ? GetOrCreateCharSectionObject(byChar, charType, createIfMissing) : null;
                    return sec != null ? GetOrCreateChildObject(sec, "lines", createIfMissing) : null;
                }
                case DialogueEntryScope.ByCharLocale:
                {
                    var byChar = GetOrCreateChildObject(root, "byCharacter", createIfMissing);
                    var sec = byChar != null ? GetOrCreateCharSectionObject(byChar, charType, createIfMissing) : null;
                    var locales = sec != null ? GetOrCreateChildObject(sec, "locales", createIfMissing) : null;
                    return locales != null && !string.IsNullOrEmpty(locale)
                        ? GetOrCreateChildObject(locales, locale, createIfMissing)
                        : null;
                }
                case DialogueEntryScope.PauseQuotes:
                    return GetOrCreateChildObject(root, "pauseQuotes", createIfMissing);
                case DialogueEntryScope.PauseQuotesLocale:
                {
                    var locales = GetOrCreateChildObject(root, "pauseQuotesLocales", createIfMissing);
                    return locales != null && !string.IsNullOrEmpty(locale)
                        ? GetOrCreateChildObject(locales, locale, createIfMissing)
                        : null;
                }
                default:
                    return null;
            }
        }

        private static JObject GetOrCreateChildObject(JObject parent, string name, bool createIfMissing)
        {
            if (parent == null || string.IsNullOrEmpty(name)) return null;
            if (parent[name] is JObject existing) return existing;
            if (!createIfMissing) return null;
            var created = new JObject();
            parent[name] = created;
            return created;
        }

        private static JObject GetOrCreateCharSectionObject(JObject byChar, int charType, bool createIfMissing)
        {
            // 优先复用已有键名（兼容 "0"/"Experiment"/"Exp" 等写法）
            foreach (var prop in byChar.Properties())
            {
                if (MenuPortraitConfigLoader.TryParseCharType(prop.Name, out int parsed)
                    && parsed == charType
                    && prop.Value is JObject existing)
                {
                    return existing;
                }
            }
            if (!createIfMissing) return null;
            string canonical = MenuPortraitConfigLoader.GetSpeciesFolderName(charType);
            var created = new JObject();
            byChar[canonical] = created;
            return created;
        }

        private static List<string> LookupInSection(LineSection sec, string key, string langName)
        {
            if (sec == null) return null;
            if (MenuPortraitConfigLoader.TryMatchLocale(sec.Locales, langName, out var locMap)
                && locMap != null && locMap.TryGetValue(key, out var locLines) && locLines.Count > 0)
            {
                return locLines;
            }
            if (sec.Lines != null && sec.Lines.TryGetValue(key, out var lines) && lines.Count > 0)
            {
                return lines;
            }
            return null;
        }

        private static LineSection ParseSection(JObject obj)
        {
            var sec = new LineSection
            {
                Mode = ParseMergeMode(ReadString(obj, "mode")),
            };

            if (obj["lines"] is JObject linesObj)
            {
                ParseLineMapInto(linesObj, sec.Lines);
            }

            if (obj["locales"] is JObject locObj)
            {
                foreach (var prop in locObj.Properties())
                {
                    if (prop.Value is JObject mapObj)
                    {
                        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                        ParseLineMapInto(mapObj, map);
                        if (map.Count > 0) sec.Locales[prop.Name] = map;
                    }
                }
            }

            return sec;
        }

        private static void ParseLineMapInto(JObject mapObj, Dictionary<string, List<string>> dst)
        {
            foreach (var prop in mapObj.Properties())
            {
                var list = ParseStringList(prop.Value);
                if (list != null && list.Count > 0)
                {
                    dst[prop.Name] = list;
                }
            }
        }

        private static List<string> ParseStringList(JToken tok)
        {
            if (tok == null || tok.Type == JTokenType.Null) return null;
            if (tok.Type == JTokenType.String)
            {
                string s = tok.Value<string>();
                return string.IsNullOrEmpty(s) ? null : new List<string> { s };
            }
            if (tok is JArray arr)
            {
                var list = new List<string>(arr.Count);
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i] != null && arr[i].Type == JTokenType.String)
                    {
                        string s = arr[i].Value<string>();
                        if (!string.IsNullOrEmpty(s)) list.Add(s);
                    }
                }
                return list.Count > 0 ? list : null;
            }
            return null;
        }

        private static MergeMode? ParseMergeMode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string s = raw.Trim();
            if (s.Equals("append", StringComparison.OrdinalIgnoreCase)) return MergeMode.Append;
            if (s.Equals("replace", StringComparison.OrdinalIgnoreCase)) return MergeMode.Replace;
            return null;
        }

        private static char[] ParseCharPool(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var chars = new List<char>(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                if (!char.IsControl(raw[i])) chars.Add(raw[i]);
            }
            return chars.Count > 0 ? chars.ToArray() : null;
        }

        internal static Color? ParseHexColor(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string hex = raw.Trim();
            if (hex.StartsWith("#", StringComparison.Ordinal)) hex = hex.Substring(1);
            if (hex.Length != 6 && hex.Length != 8) return null;

            if (!byte.TryParse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r)) return null;
            if (!byte.TryParse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g)) return null;
            if (!byte.TryParse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b)) return null;
            byte a = 255;
            if (hex.Length == 8
                && !byte.TryParse(hex.Substring(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a))
            {
                return null;
            }
            return new Color32(r, g, b, a);
        }

        private static int? ReadInt(JObject obj, string key)
        {
            var tok = obj[key];
            if (tok == null || tok.Type != JTokenType.Integer) return null;
            return tok.Value<int>();
        }

        private static string ReadString(JObject obj, string key)
        {
            var tok = obj[key];
            if (tok == null || tok.Type != JTokenType.String) return null;
            return tok.Value<string>();
        }
    }
}
