using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SkinSyncMod
{
    internal sealed partial class SkinSyncWindow
    {
        // 配件大折叠搜索与筛选状态（仅在 Layout 阶段同步 Applied 快照，杜绝输入/点击引发同帧布局错位）
        private string _accSearchQuery = "";
        private string _accAppliedQuery = "";
        private bool _accOnlyEnabled;
        private bool _accAppliedOnlyEnabled;

        private void DrawAccessoriesMasterGroup(IReadOnlyList<AccessoryRow> rows)
        {
            const string rootKey = "accessories_root";
            if (!_currentExpanded.ContainsKey(rootKey)) _currentExpanded[rootKey] = false;
            bool expanded = _currentExpanded[rootKey];

            int total = rows != null ? rows.Count : 0;
            int enabledCount = 0;
            for (int i = 0; i < total; i++)
            {
                if (rows[i].Enabled) enabledCount++;
            }

            string badge = total == 0
                ? SkinSyncI18n.T("lbl.acc_empty_badge")
                : SkinSyncI18n.F("fmt.acc_summary_badge", enabledCount, total);
            string headerLabel = (expanded ? "▼  " : "▶  ") + SkinSyncI18n.T("sec.accessories") + "    " + badge;

            if (GUILayout.Button(headerLabel, BlackWhiteSkin.HeaderButtonStyle,
                GUILayout.ExpandWidth(true), GUILayout.Height(50f)))
            {
                ClearTextFocus();
                _currentExpanded[rootKey] = !expanded;
                _hasLayoutSnapshot = false;
                GUIUtility.ExitGUI();
            }
            if (!expanded) return;

            if (Event.current == null || Event.current.type == EventType.Layout)
            {
                _accAppliedQuery = _accSearchQuery ?? "";
                _accAppliedOnlyEnabled = _accOnlyEnabled;
            }

            GUILayout.BeginVertical(BlackWhiteSkin.CardStyle);
            if (total == 0)
            {
                GUILayout.Label(SkinSyncI18n.T("msg.no_accessories"),
                    BlackWhiteSkin.BodyTextStyle, GUILayout.MinWidth(60f), GUILayout.ExpandWidth(true), GUILayout.MinHeight(38f));
                GUILayout.EndVertical();
                return;
            }

            float cardInnerW = Mathf.Max(220f, GetScrollContentWidth() - 48f);
            DrawAccessoriesToolbar(cardInnerW);

            string[] tokens = SplitSearchTokens(_accAppliedQuery);
            var matched = new List<AccessoryRow>(total);
            for (int i = 0; i < total; i++)
            {
                var row = rows[i];
                if (_accAppliedOnlyEnabled && !row.Enabled) continue;
                if (tokens.Length > 0 && !MatchesAccessorySearch(row, tokens)) continue;
                matched.Add(row);
            }

            GUILayout.Space(6f);
            DrawAccessoryMatchStatusRow(matched.Count, total);
            GUILayout.Space(6f);

            if (matched.Count == 0)
            {
                GUILayout.Label(SkinSyncI18n.T("msg.no_matching_accessories"),
                    BlackWhiteSkin.MutedWrapStyle, GUILayout.MinWidth(60f), GUILayout.ExpandWidth(true));
            }
            else
            {
                for (int i = 0; i < matched.Count; i++)
                {
                    DrawAccessoryGroup(matched[i]);
                    if (i + 1 < matched.Count) GUILayout.Space(RowGap);
                }
            }

            GUILayout.EndVertical();
        }

        private void DrawAccessoriesToolbar(float cardInnerW)
        {
            string searchLbl = SkinSyncI18n.T("lbl.search");
            float lblW = CalcButtonWidth(BlackWhiteSkin.RowLabelStyle, searchLbl, 56f, 8f);
            string clearLbl = SkinSyncI18n.T("btn.clear");
            float clearW = CalcButtonWidth(BlackWhiteSkin.ControlBtnStyle, clearLbl, 72f, 14f);
            string filterLbl = SkinSyncI18n.T("btn.filter_enabled_only");
            GUIStyle filterStyle = _accOnlyEnabled ? BlackWhiteSkin.ControlBtnActiveStyle : BlackWhiteSkin.ControlBtnStyle;
            float filterW = CalcButtonWidth(filterStyle, filterLbl, 106f, 16f);

            bool hasQuery = !string.IsNullOrEmpty(_accAppliedQuery);
            bool splitFilter = cardInnerW < lblW + 170f + (hasQuery ? clearW + 8f : 0f) + filterW + 16f;

            GUILayout.BeginHorizontal();
            GUILayout.Label(searchLbl, BlackWhiteSkin.RowLabelStyle, GUILayout.Width(lblW), GUILayout.Height(ControlHeight));
            GUILayout.Space(6f);
            _accSearchQuery = GUILayout.TextField(
                _accSearchQuery ?? "",
                GUI.skin.textField,
                GUILayout.MinWidth(120f),
                GUILayout.ExpandWidth(true),
                GUILayout.Height(ControlHeight));
            if (hasQuery)
            {
                GUILayout.Space(6f);
                if (GUILayout.Button(clearLbl, BlackWhiteSkin.ControlBtnStyle, GUILayout.Width(clearW), GUILayout.Height(ControlHeight)))
                {
                    ClearTextFocus();
                    _accSearchQuery = "";
                }
            }
            if (!splitFilter)
            {
                GUILayout.Space(8f);
                if (GUILayout.Button(filterLbl, filterStyle, GUILayout.Width(filterW), GUILayout.Height(ControlHeight)))
                {
                    ClearTextFocus();
                    _accOnlyEnabled = !_accOnlyEnabled;
                }
            }
            GUILayout.EndHorizontal();

            if (splitFilter)
            {
                GUILayout.Space(6f);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(filterLbl, filterStyle, GUILayout.Width(Mathf.Min(filterW, cardInnerW)), GUILayout.Height(ControlHeight)))
                {
                    ClearTextFocus();
                    _accOnlyEnabled = !_accOnlyEnabled;
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }
        }

        private void DrawAccessoryMatchStatusRow(int matchedCount, int totalCount)
        {
            string collapseLbl = SkinSyncI18n.T("btn.collapse_all_items");
            float collapseW = CalcButtonWidth(BlackWhiteSkin.ControlBtnStyle, collapseLbl, 96f, 16f);

            GUILayout.BeginHorizontal();
            GUILayout.Label(
                SkinSyncI18n.F("fmt.search_match_count", matchedCount, totalCount),
                BlackWhiteSkin.MutedLabelStyle,
                GUILayout.MinWidth(60f),
                GUILayout.ExpandWidth(true),
                GUILayout.Height(34f));
            GUILayout.Space(8f);
            if (GUILayout.Button(collapseLbl, BlackWhiteSkin.ControlBtnStyle, GUILayout.Width(collapseW), GUILayout.Height(34f)))
            {
                ClearTextFocus();
                CollapseExpandedByPrefix("acc:");
                GUIUtility.ExitGUI();
            }
            GUILayout.EndHorizontal();
        }

        private void CollapseExpandedByPrefix(string prefix)
        {
            var keys = new List<string>(_currentExpanded.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                if (keys[i].StartsWith(prefix, StringComparison.Ordinal))
                {
                    _currentExpanded[keys[i]] = false;
                }
            }
        }

        private static bool MatchesAccessorySearch(AccessoryRow row, string[] tokens)
        {
            string displayName = row.Id ?? "";
            try
            {
                string loc = Locale.GetItem(row.Id);
                if (!string.IsNullOrEmpty(loc)) displayName = loc;
            }
            catch { }

            string slotLoc = string.IsNullOrEmpty(row.RequireSlot)
                ? ""
                : SkinSyncI18n.LocalizeWearSlot(row.RequireSlot);
            string blob = displayName + " " + (row.Id ?? "") + " " + (row.RequireSlot ?? "") + " " + slotLoc;
            return MatchesTokens(blob, tokens);
        }

        private static bool MatchesTokens(string haystack, string[] tokens)
        {
            if (tokens == null || tokens.Length == 0) return true;
            if (string.IsNullOrEmpty(haystack)) return false;
            for (int i = 0; i < tokens.Length; i++)
            {
                if (haystack.IndexOf(tokens[i], StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static string[] SplitSearchTokens(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<string>();
            return raw.Trim().Split(new[] { ' ', '\t', '\u3000' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private void SaveDialogueHeader(string currentSkin)
        {
            if (DialogueConfigLoader.SaveHeaderSettings(
                currentSkin, _dlgMode, _dlgColorHexBuf, _dlgFullMouthBuf, _dlgUnderwaterBuf, out string err))
            {
                DialogueResolver.InvalidateAndRefresh(clearConfigCache: false);
                SkinSync.BroadcastLocalSkinContentUpdated(currentSkin);
                _dlgCacheRev++;
                SetDialogueLocalTip(SkinSyncI18n.T("msg.dlg_saved_header"));
            }
            else
            {
                SetDialogueLocalTip(SkinSyncI18n.F("msg.dlg_save_failed", err));
            }
        }

        private void SaveDialogueEntry(string currentSkin, DialogueViewEntry entry, string rawText)
        {
            var parsedLines = ParseMultilineDialogueInput(rawText);
            if (DialogueConfigLoader.SaveEntryLines(
                currentSkin, entry.Scope, entry.CharType, entry.LocaleCode, entry.Key, parsedLines, out string err))
            {
                DialogueResolver.InvalidateAndRefresh(clearConfigCache: false);
                SkinSync.BroadcastLocalSkinContentUpdated(currentSkin);
                _dlgEditBuffers.Remove(entry.UniqueId);
                _dlgCacheRev++;
                SetDialogueLocalTip(parsedLines.Count > 0
                    ? SkinSyncI18n.F("msg.dlg_saved_entry", entry.Key)
                    : SkinSyncI18n.F("msg.dlg_restored_entry", entry.Key));
            }
            else
            {
                SetDialogueLocalTip(SkinSyncI18n.F("msg.dlg_save_failed", err));
            }
        }

        private void SetDialogueLocalTip(string msg)
        {
            _dlgLocalTip = msg ?? "";
            _dlgLocalTipUntil = Time.unscaledTime + DialogueLocalTipDurationSec;
        }

        private void EnsureDialogueEntriesCache(string skinId)
        {
            string gameLang = "";
            try { gameLang = Locale.currentLangName ?? ""; } catch { }
            string rootScopeLabel = SkinSyncI18n.T("scope.dlg_root");
            string langKey = gameLang + "|" + rootScopeLabel;
            if (string.Equals(_dlgCachedSkin, skinId ?? "", StringComparison.Ordinal)
                && string.Equals(_dlgCachedLang, langKey, StringComparison.Ordinal)
                && _dlgCachedRev == _dlgCacheRev)
            {
                return;
            }

            _dlgCachedSkin = skinId ?? "";
            _dlgCachedLang = langKey;
            _dlgCachedRev = _dlgCacheRev;
            _dlgEntries.Clear();
            _dlgCustomCount = 0;

            var cfg = DialogueConfigLoader.Load(skinId);
            _dlgMode = cfg != null ? cfg.Mode : DialogueConfigLoader.MergeMode.Replace;
            _dlgColorHexBuf = cfg != null && cfg.TextColor.HasValue ? ToHex(cfg.TextColor.Value) : "";
            _dlgFullMouthBuf = cfg?.FullMouthChars != null ? new string(cfg.FullMouthChars) : "";
            _dlgUnderwaterBuf = cfg?.UnderwaterChars != null ? new string(cfg.UnderwaterChars) : "";

            Language lang = null;
            try
            {
                if (Locale.currentLang == null) Locale.LoadLanguage();
                lang = Locale.currentLang;
            }
            catch { }

            string pauseScopeLabel = SkinSyncI18n.T("scope.dlg_pause");
            var customRootKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var customPauseKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (cfg != null)
            {
                AddDialogueMapEntries(lang, cfg.Root?.Lines, DialogueConfigLoader.DialogueEntryScope.RootLines,
                    0, null, rootScopeLabel, isCustom: true, isPause: false, customRootKeys);
                if (cfg.Root?.Locales != null)
                {
                    foreach (var kv in cfg.Root.Locales)
                    {
                        AddDialogueMapEntries(lang, kv.Value, DialogueConfigLoader.DialogueEntryScope.RootLocale,
                            0, kv.Key, rootScopeLabel + " · " + kv.Key, isCustom: true, isPause: false, null);
                    }
                }
                if (cfg.ByCharacter != null)
                {
                    foreach (var kv in cfg.ByCharacter)
                    {
                        string spName = MenuPortraitConfigLoader.GetSpeciesFolderName(kv.Key);
                        AddDialogueMapEntries(lang, kv.Value?.Lines, DialogueConfigLoader.DialogueEntryScope.ByCharLines,
                            kv.Key, null, spName, isCustom: true, isPause: false, null);
                        if (kv.Value?.Locales != null)
                        {
                            foreach (var lkv in kv.Value.Locales)
                            {
                                AddDialogueMapEntries(lang, lkv.Value, DialogueConfigLoader.DialogueEntryScope.ByCharLocale,
                                    kv.Key, lkv.Key, spName + " · " + lkv.Key, isCustom: true, isPause: false, null);
                            }
                        }
                    }
                }
                AddDialogueMapEntries(lang, cfg.PauseQuotes, DialogueConfigLoader.DialogueEntryScope.PauseQuotes,
                    0, null, pauseScopeLabel, isCustom: true, isPause: true, customPauseKeys);
                if (cfg.PauseQuotesLocales != null)
                {
                    foreach (var kv in cfg.PauseQuotesLocales)
                    {
                        AddDialogueMapEntries(lang, kv.Value, DialogueConfigLoader.DialogueEntryScope.PauseQuotesLocale,
                            0, kv.Key, pauseScopeLabel + " · " + kv.Key, isCustom: true, isPause: true, null);
                    }
                }
            }

            _dlgCustomCount = _dlgEntries.Count;
            AppendVanillaDialogueEntries(lang, rootScopeLabel, pauseScopeLabel, customRootKeys, customPauseKeys);
        }

        private void AppendVanillaDialogueEntries(
            Language lang,
            string rootScopeLabel,
            string pauseScopeLabel,
            HashSet<string> customRootKeys,
            HashSet<string> customPauseKeys)
        {
            if (lang?.character != null && lang.character.Length > 0 && lang.character[0] != null)
            {
                var vanillaKeys = new List<string>();
                foreach (var k in lang.character[0].Keys)
                {
                    if (!DialogueConfigLoader.IsTraderOnlyKey(k) && !customRootKeys.Contains(k))
                    {
                        vanillaKeys.Add(k);
                    }
                }
                vanillaKeys.Sort(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < vanillaKeys.Count; i++)
                {
                    string k = vanillaKeys[i];
                    if (lang.character[0].TryGetValue(k, out var lines) && lines != null && lines.Count > 0)
                    {
                        _dlgEntries.Add(BuildDialogueViewEntry(
                            DialogueConfigLoader.DialogueEntryScope.RootLines,
                            0, null, k, rootScopeLabel, isCustom: false, isPause: false, lines, lines));
                    }
                }
            }

            if (lang?.pauseQuotes != null)
            {
                var pauseKeys = new List<string>();
                foreach (var k in lang.pauseQuotes.Keys)
                {
                    if (!customPauseKeys.Contains(k)) pauseKeys.Add(k);
                }
                pauseKeys.Sort(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < pauseKeys.Count; i++)
                {
                    string k = pauseKeys[i];
                    if (lang.pauseQuotes.TryGetValue(k, out var lines) && lines != null && lines.Count > 0)
                    {
                        _dlgEntries.Add(BuildDialogueViewEntry(
                            DialogueConfigLoader.DialogueEntryScope.PauseQuotes,
                            0, null, k, pauseScopeLabel, isCustom: false, isPause: true, lines, lines));
                    }
                }
            }
        }

        private void AddDialogueMapEntries(
            Language lang,
            Dictionary<string, List<string>> map,
            DialogueConfigLoader.DialogueEntryScope scope,
            int charType,
            string localeCode,
            string scopeBadge,
            bool isCustom,
            bool isPause,
            HashSet<string> recordKeys)
        {
            if (map == null || map.Count == 0) return;
            var keys = new List<string>(map.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                if (!map.TryGetValue(k, out var lines) || lines == null || lines.Count == 0) continue;
                recordKeys?.Add(k);
                var vanilla = ResolveVanillaLines(lang, scope, charType, k);
                _dlgEntries.Add(BuildDialogueViewEntry(scope, charType, localeCode, k, scopeBadge, isCustom, isPause, lines, vanilla));
            }
        }

        private static List<string> ResolveVanillaLines(
            Language lang, DialogueConfigLoader.DialogueEntryScope scope, int charType, string key)
        {
            if (lang == null || string.IsNullOrEmpty(key)) return null;
            if (scope == DialogueConfigLoader.DialogueEntryScope.PauseQuotes
                || scope == DialogueConfigLoader.DialogueEntryScope.PauseQuotesLocale)
            {
                if (lang.pauseQuotes != null && lang.pauseQuotes.TryGetValue(key, out var pq) && pq != null && pq.Count > 0)
                {
                    return pq;
                }
                return null;
            }

            if (lang.character == null || lang.character.Length == 0) return null;
            if ((scope == DialogueConfigLoader.DialogueEntryScope.ByCharLines
                 || scope == DialogueConfigLoader.DialogueEntryScope.ByCharLocale)
                && charType >= 0 && charType < lang.character.Length
                && lang.character[charType] != null
                && lang.character[charType].TryGetValue(key, out var charLines)
                && charLines != null && charLines.Count > 0)
            {
                return charLines;
            }

            for (int i = 0; i < lang.character.Length; i++)
            {
                if (lang.character[i] != null && lang.character[i].TryGetValue(key, out var found)
                    && found != null && found.Count > 0)
                {
                    return found;
                }
            }
            return null;
        }

        private static DialogueViewEntry BuildDialogueViewEntry(
            DialogueConfigLoader.DialogueEntryScope scope,
            int charType,
            string localeCode,
            string key,
            string scopeBadge,
            bool isCustom,
            bool isPause,
            IReadOnlyList<string> sourceLines,
            IReadOnlyList<string> vanillaLines)
        {
            var copy = new List<string>(sourceLines.Count);
            var sb = new StringBuilder(160);
            sb.Append(key).Append(' ').Append(scopeBadge);
            for (int i = 0; i < sourceLines.Count; i++)
            {
                string line = sourceLines[i] ?? "";
                copy.Add(line);
                sb.Append(' ').Append(line);
            }

            var vanillaCopy = new List<string>(vanillaLines != null ? vanillaLines.Count : 0);
            if (vanillaLines != null)
            {
                for (int i = 0; i < vanillaLines.Count; i++)
                {
                    string vLine = vanillaLines[i] ?? "";
                    vanillaCopy.Add(vLine);
                    if (isCustom) sb.Append(' ').Append(vLine);
                }
            }

            int maxMainLen = isCustom && vanillaCopy.Count > 0 ? 18 : 26;
            string preview = BuildSingleLinePreview(copy, maxMainLen);
            string vanillaPreview = isCustom ? BuildSingleLinePreview(vanillaCopy, 16) : "";

            return new DialogueViewEntry
            {
                UniqueId = $"{(int)scope}:{charType}:{localeCode ?? ""}:{key}",
                Scope = scope,
                CharType = charType,
                LocaleCode = localeCode,
                Key = key,
                ScopeBadge = scopeBadge,
                IsCustom = isCustom,
                IsPauseQuote = isPause,
                Lines = copy,
                VanillaLines = vanillaCopy,
                PreviewLine = preview,
                VanillaPreviewLine = vanillaPreview,
                SearchBlob = sb.ToString(),
            };
        }

        private static string BuildSingleLinePreview(IReadOnlyList<string> lines, int maxChars)
        {
            if (lines == null || lines.Count == 0) return "";
            string s = (lines[0] ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (s.Length > maxChars) s = s.Substring(0, maxChars) + "...";
            return s;
        }

        private static bool MatchesDialogueFilter(DialogueViewEntry entry, int scopeFilter)
        {
            switch (scopeFilter)
            {
                case 1: return entry.IsCustom;
                case 2: return !entry.IsPauseQuote;
                case 3: return entry.IsPauseQuote;
                default: return true;
            }
        }

        private static List<string> ParseMultilineDialogueInput(string raw)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(raw)) return result;
            string[] split = raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < split.Length; i++)
            {
                string line = split[i].Trim();
                if (line.Length > 0) result.Add(line);
            }
            return result;
        }

        private static int CountTextLines(string text)
        {
            if (string.IsNullOrEmpty(text)) return 1;
            int count = 1;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') count++;
            }
            return count;
        }
    }
}
