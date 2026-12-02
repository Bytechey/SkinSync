using System;
using System.Collections.Generic;
using UnityEngine;

namespace SkinSyncMod
{
    internal sealed partial class SkinSyncWindow
    {
        private const int DialogueDefaultVisibleCap = 30;
        private const int VanillaPreviewLineCap = 6;
        private const float DialogueLocalTipDurationSec = 5f;

        private sealed class DialogueViewEntry
        {
            public string UniqueId;
            public DialogueConfigLoader.DialogueEntryScope Scope;
            public int CharType;
            public string LocaleCode;
            public string Key;
            public string ScopeBadge;
            public bool IsCustom;
            public bool IsPauseQuote;
            public List<string> Lines;
            public List<string> VanillaLines;
            public string PreviewLine;
            public string VanillaPreviewLine;
            public string SearchBlob;
        }

        // 台词配置大折叠搜索、筛选与行内编辑状态（仅在 Layout 阶段同步 Applied 快照，避免同帧布局错位）
        private string _dlgSearchQuery = "";
        private string _dlgAppliedQuery = "";
        private int _dlgScopeFilter;
        private int _dlgAppliedScopeFilter;
        private bool _dlgShowAllMatches;
        private bool _dlgAppliedShowAll;
        private int _dlgCacheRev;
        private string _dlgCachedSkin = "";
        private string _dlgCachedLang = "";
        private int _dlgCachedRev = -1;
        private int _dlgCustomCount;
        private readonly List<DialogueViewEntry> _dlgEntries = new List<DialogueViewEntry>(128);
        private readonly Dictionary<string, string> _dlgEditBuffers = new Dictionary<string, string>(StringComparer.Ordinal);

        private DialogueConfigLoader.MergeMode _dlgMode = DialogueConfigLoader.MergeMode.Replace;
        private string _dlgColorHexBuf = "";
        private string _dlgFullMouthBuf = "";
        private string _dlgUnderwaterBuf = "";
        private string _dlgLocalTip = "";
        private float _dlgLocalTipUntil;
        private bool _dlgLocalTipVisible;

        private void InvalidateDialogueEditorCache()
        {
            _dlgCacheRev++;
            _dlgEditBuffers.Clear();
        }

        private void DrawDialogueConfigGroup(string currentSkin)
        {
            if (Event.current == null || Event.current.type == EventType.Layout)
            {
                EnsureDialogueEntriesCache(currentSkin);
                _dlgAppliedQuery = _dlgSearchQuery ?? "";
                _dlgAppliedScopeFilter = _dlgScopeFilter;
                _dlgAppliedShowAll = _dlgShowAllMatches;
                _dlgLocalTipVisible = !string.IsNullOrEmpty(_dlgLocalTip) && Time.unscaledTime < _dlgLocalTipUntil;
            }

            const string rootKey = "dialogue_root";
            if (!_currentExpanded.ContainsKey(rootKey)) _currentExpanded[rootKey] = false;
            bool expanded = _currentExpanded[rootKey];

            string badge = SkinSyncI18n.F("fmt.dlg_summary_badge", _dlgCustomCount, _dlgEntries.Count);
            string headerLabel = (expanded ? "▼  " : "▶  ") + SkinSyncI18n.T("sec.dialogue_config") + "    " + badge;

            if (GUILayout.Button(headerLabel, BlackWhiteSkin.HeaderButtonStyle,
                GUILayout.ExpandWidth(true), GUILayout.Height(50f)))
            {
                ClearTextFocus();
                _currentExpanded[rootKey] = !expanded;
                _hasLayoutSnapshot = false;
                GUIUtility.ExitGUI();
            }
            if (!expanded) return;

            float cardInnerW = Mathf.Max(220f, GetScrollContentWidth() - 48f);
            GUILayout.BeginVertical(BlackWhiteSkin.CardStyle);

            DrawDialogueHeaderControls(currentSkin, cardInnerW);
            GUILayout.Space(8f);
            BlackWhiteSkin.DrawHLine(GUILayoutUtility.GetRect(1f, 2f, GUILayout.ExpandWidth(true)));
            GUILayout.Space(8f);

            DrawDialogueSearchAndFilters(cardInnerW);

            string[] tokens = SplitSearchTokens(_dlgAppliedQuery);
            var matched = new List<DialogueViewEntry>(_dlgEntries.Count);
            for (int i = 0; i < _dlgEntries.Count; i++)
            {
                var entry = _dlgEntries[i];
                if (!MatchesDialogueFilter(entry, _dlgAppliedScopeFilter)) continue;
                if (tokens.Length > 0 && !MatchesTokens(entry.SearchBlob, tokens)) continue;
                matched.Add(entry);
            }

            GUILayout.Space(6f);
            DrawDialogueMatchStatusRow(matched.Count, _dlgEntries.Count);

            if (_dlgLocalTipVisible)
            {
                GUILayout.Space(4f);
                GUILayout.Label(_dlgLocalTip, BlackWhiteSkin.MutedWrapStyle,
                    GUILayout.MinWidth(60f), GUILayout.ExpandWidth(true));
            }

            GUILayout.Space(6f);
            if (matched.Count == 0)
            {
                GUILayout.Label(SkinSyncI18n.T("msg.no_matching_dialogue"),
                    BlackWhiteSkin.MutedWrapStyle, GUILayout.MinWidth(60f), GUILayout.ExpandWidth(true));
            }
            else
            {
                int visibleCount = _dlgAppliedShowAll
                    ? matched.Count
                    : Mathf.Min(matched.Count, DialogueDefaultVisibleCap);
                for (int i = 0; i < visibleCount; i++)
                {
                    DrawDialogueEntryGroup(currentSkin, matched[i], cardInnerW);
                    if (i + 1 < visibleCount) GUILayout.Space(RowGap);
                }

                if (matched.Count > DialogueDefaultVisibleCap)
                {
                    GUILayout.Space(8f);
                    string moreLbl = _dlgAppliedShowAll
                        ? SkinSyncI18n.F("btn.show_compact_matches", DialogueDefaultVisibleCap)
                        : SkinSyncI18n.F("btn.show_all_matches", matched.Count - visibleCount);
                    float moreW = Mathf.Min(cardInnerW, CalcButtonWidth(BlackWhiteSkin.ControlBtnStyle, moreLbl, 150f, 20f));
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button(moreLbl, BlackWhiteSkin.ControlBtnStyle, GUILayout.Width(moreW), GUILayout.Height(ControlHeight)))
                    {
                        ClearTextFocus();
                        _dlgShowAllMatches = !_dlgShowAllMatches;
                    }
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                }
            }

            GUILayout.EndVertical();
        }

        private void DrawDialogueHeaderControls(string currentSkin, float cardInnerW)
        {
            string modeLbl = SkinSyncI18n.T("lbl.dlg_mode");
            float modeLblW = CalcButtonWidth(BlackWhiteSkin.RowLabelStyle, modeLbl, 88f, 8f);
            string repLbl = SkinSyncI18n.T("btn.dlg_mode_replace");
            string appLbl = SkinSyncI18n.T("btn.dlg_mode_append");
            GUIStyle repStyle = _dlgMode == DialogueConfigLoader.MergeMode.Replace
                ? BlackWhiteSkin.ControlBtnActiveStyle : BlackWhiteSkin.ControlBtnStyle;
            GUIStyle appStyle = _dlgMode == DialogueConfigLoader.MergeMode.Append
                ? BlackWhiteSkin.ControlBtnActiveStyle : BlackWhiteSkin.ControlBtnStyle;
            float repW = CalcButtonWidth(repStyle, repLbl, 118f, 16f);
            float appW = CalcButtonWidth(appStyle, appLbl, 118f, 16f);

            GUILayout.BeginHorizontal();
            GUILayout.Label(modeLbl, BlackWhiteSkin.RowLabelStyle, GUILayout.Width(modeLblW), GUILayout.Height(ControlHeight));
            GUILayout.Space(6f);
            if (GUILayout.Button(repLbl, repStyle, GUILayout.Width(repW), GUILayout.Height(ControlHeight))
                && _dlgMode != DialogueConfigLoader.MergeMode.Replace)
            {
                ClearTextFocus();
                _dlgMode = DialogueConfigLoader.MergeMode.Replace;
                SaveDialogueHeader(currentSkin);
            }
            GUILayout.Space(6f);
            if (GUILayout.Button(appLbl, appStyle, GUILayout.Width(appW), GUILayout.Height(ControlHeight))
                && _dlgMode != DialogueConfigLoader.MergeMode.Append)
            {
                ClearTextFocus();
                _dlgMode = DialogueConfigLoader.MergeMode.Append;
                SaveDialogueHeader(currentSkin);
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            string colLbl = SkinSyncI18n.T("lbl.dlg_text_color");
            float colLblW = CalcButtonWidth(BlackWhiteSkin.RowLabelStyle, colLbl, 88f, 8f);
            string pickerLbl = "    " + SkinSyncI18n.T("btn.wound_palette_open");
            bool dlgPickerOpen = _woundPaletteOpen && _paletteTarget == PaletteTargetKind.DialogueTextColor;
            GUIStyle pickerStyle = dlgPickerOpen ? BlackWhiteSkin.ControlBtnActiveStyle : BlackWhiteSkin.ButtonStyle;
            float pickerW = CalcButtonWidth(pickerStyle, pickerLbl, 108f, 18f);
            string applyLbl = SkinSyncI18n.T("btn.apply");
            string clearLbl = SkinSyncI18n.T("btn.clear");
            float applyW = CalcButtonWidth(BlackWhiteSkin.ControlBtnStyle, applyLbl, 70f, 16f);
            float clearW = CalcButtonWidth(BlackWhiteSkin.ControlBtnStyle, clearLbl, 70f, 16f);
            const float hexInputW = 122f;
            bool splitColorActions = cardInnerW < colLblW + pickerW + hexInputW + applyW + clearW + 32f;

            GUILayout.BeginHorizontal();
            GUILayout.Label(colLbl, BlackWhiteSkin.RowLabelStyle, GUILayout.Width(colLblW), GUILayout.Height(ControlHeight));
            GUILayout.Space(6f);
            Rect pickerSlot = GUILayoutUtility.GetRect(pickerW, ControlHeight, GUILayout.Width(pickerW), GUILayout.Height(ControlHeight));
            if (GUI.Button(pickerSlot, pickerLbl, pickerStyle))
            {
                ClearTextFocus();
                if (dlgPickerOpen) CloseWoundPalette();
                else OpenDialogueColorPalette(currentSkin);
            }
            Color swColor = DialogueConfigLoader.ParseHexColor(_dlgColorHexBuf) ?? Color.white;
            DrawColorSwatch(new Rect(pickerSlot.x + 10f, pickerSlot.y + (pickerSlot.height - 16f) * 0.5f, 16f, 16f), swColor);

            GUILayout.Space(6f);
            _dlgColorHexBuf = GUILayout.TextField(
                _dlgColorHexBuf ?? "",
                9,
                GUI.skin.textField,
                GUILayout.Width(hexInputW),
                GUILayout.Height(ControlHeight));

            if (splitColorActions)
            {
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.Space(6f);
                GUILayout.BeginHorizontal();
                GUILayout.Space(colLblW + 6f);
            }
            else
            {
                GUILayout.Space(6f);
            }

            if (GUILayout.Button(applyLbl, BlackWhiteSkin.ControlBtnStyle, GUILayout.Width(applyW), GUILayout.Height(ControlHeight)))
            {
                ClearTextFocus();
                string trimmed = (_dlgColorHexBuf ?? "").Trim();
                if (!string.IsNullOrEmpty(trimmed) && !DialogueConfigLoader.ParseHexColor(trimmed).HasValue)
                {
                    SetDialogueLocalTip(SkinSyncI18n.T("msg.dlg_invalid_color"));
                }
                else
                {
                    SaveDialogueHeader(currentSkin);
                }
            }
            GUILayout.Space(6f);
            if (GUILayout.Button(clearLbl, BlackWhiteSkin.ControlBtnStyle, GUILayout.Width(clearW), GUILayout.Height(ControlHeight)))
            {
                ClearTextFocus();
                _dlgColorHexBuf = "";
                SaveDialogueHeader(currentSkin);
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            string fmLbl = SkinSyncI18n.T("lbl.dlg_full_mouth");
            string uwLbl = SkinSyncI18n.T("lbl.dlg_underwater");
            string saveCharsLbl = SkinSyncI18n.T("btn.dlg_save_chars");
            float fmLblW = CalcButtonWidth(BlackWhiteSkin.RowLabelStyle, fmLbl, 88f, 6f);
            float uwLblW = CalcButtonWidth(BlackWhiteSkin.RowLabelStyle, uwLbl, 88f, 6f);
            float saveW = CalcButtonWidth(BlackWhiteSkin.ControlBtnStyle, saveCharsLbl, 96f, 16f);
            const float charInputW = 128f;
            bool splitChars = cardInnerW < fmLblW + uwLblW + saveW + charInputW * 2f + 28f;

            GUILayout.BeginHorizontal();
            GUILayout.Label(fmLbl, BlackWhiteSkin.RowLabelStyle, GUILayout.Width(fmLblW), GUILayout.Height(ControlHeight));
            GUILayout.Space(4f);
            _dlgFullMouthBuf = GUILayout.TextField(_dlgFullMouthBuf ?? "", 24, GUI.skin.textField, GUILayout.Width(charInputW), GUILayout.Height(ControlHeight));
            if (splitChars)
            {
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.Space(6f);
                GUILayout.BeginHorizontal();
            }
            else
            {
                GUILayout.Space(10f);
            }
            GUILayout.Label(uwLbl, BlackWhiteSkin.RowLabelStyle, GUILayout.Width(uwLblW), GUILayout.Height(ControlHeight));
            GUILayout.Space(4f);
            _dlgUnderwaterBuf = GUILayout.TextField(_dlgUnderwaterBuf ?? "", 24, GUI.skin.textField, GUILayout.Width(charInputW), GUILayout.Height(ControlHeight));
            GUILayout.Space(8f);
            if (GUILayout.Button(saveCharsLbl, BlackWhiteSkin.ControlBtnStyle, GUILayout.Width(saveW), GUILayout.Height(ControlHeight)))
            {
                ClearTextFocus();
                SaveDialogueHeader(currentSkin);
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private void DrawDialogueSearchAndFilters(float cardInnerW)
        {
            string searchLbl = SkinSyncI18n.T("lbl.search");
            float lblW = CalcButtonWidth(BlackWhiteSkin.RowLabelStyle, searchLbl, 56f, 8f);
            string clearLbl = SkinSyncI18n.T("btn.clear");
            float clearW = CalcButtonWidth(BlackWhiteSkin.ControlBtnStyle, clearLbl, 72f, 14f);
            bool hasQuery = !string.IsNullOrEmpty(_dlgAppliedQuery);

            GUILayout.BeginHorizontal();
            GUILayout.Label(searchLbl, BlackWhiteSkin.RowLabelStyle, GUILayout.Width(lblW), GUILayout.Height(ControlHeight));
            GUILayout.Space(6f);
            _dlgSearchQuery = GUILayout.TextField(
                _dlgSearchQuery ?? "",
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
                    _dlgSearchQuery = "";
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);

            string[] filterKeys =
            {
                "btn.dlg_filter_all",
                "btn.dlg_filter_custom",
                "btn.dlg_filter_lines",
                "btn.dlg_filter_pause",
            };
            const float gap = 6f;
            float used = 0f;
            int rowCount = 0;

            GUILayout.BeginHorizontal();
            for (int i = 0; i < filterKeys.Length; i++)
            {
                string label = SkinSyncI18n.T(filterKeys[i]);
                GUIStyle style = _dlgScopeFilter == i ? BlackWhiteSkin.ControlBtnActiveStyle : BlackWhiteSkin.ControlBtnStyle;
                float w = Mathf.Min(cardInnerW, CalcButtonWidth(style, label, 84f, 16f));
                if (rowCount > 0 && used + gap + w > cardInnerW)
                {
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                    GUILayout.Space(6f);
                    GUILayout.BeginHorizontal();
                    used = 0f;
                    rowCount = 0;
                }
                if (rowCount > 0)
                {
                    GUILayout.Space(gap);
                    used += gap;
                }
                if (GUILayout.Button(label, style, GUILayout.Width(w), GUILayout.Height(36f)))
                {
                    ClearTextFocus();
                    _dlgScopeFilter = i;
                    _dlgShowAllMatches = false;
                }
                used += w;
                rowCount++;
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private void DrawDialogueMatchStatusRow(int matchedCount, int totalCount)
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
                CollapseExpandedByPrefix("dlg:");
                GUIUtility.ExitGUI();
            }
            GUILayout.EndHorizontal();
        }

        private void DrawDialogueEntryGroup(string currentSkin, DialogueViewEntry entry, float cardInnerW)
        {
            string expandKey = "dlg:" + entry.UniqueId;
            if (!_currentExpanded.ContainsKey(expandKey)) _currentExpanded[expandKey] = false;
            bool expanded = _currentExpanded[expandKey];

            string tag = SkinSyncI18n.T(entry.IsCustom ? "tag.dlg_custom" : "tag.dlg_vanilla");
            string origSuffix = entry.IsCustom && !string.IsNullOrEmpty(entry.VanillaPreviewLine)
                ? SkinSyncI18n.F("fmt.dlg_header_orig_suffix", entry.VanillaPreviewLine)
                : "";
            string header = (expanded ? "▼  " : "▶  ")
                + tag + " [" + entry.ScopeBadge + "] " + entry.Key
                + " (" + entry.Lines.Count + ")  " + entry.PreviewLine + origSuffix;

            if (GUILayout.Button(header, BlackWhiteSkin.HeaderButtonStyle,
                GUILayout.ExpandWidth(true), GUILayout.Height(46f)))
            {
                ClearTextFocus();
                _currentExpanded[expandKey] = !expanded;
                if (!expanded && !_dlgEditBuffers.ContainsKey(entry.UniqueId))
                {
                    _dlgEditBuffers[entry.UniqueId] = string.Join("\n", entry.Lines);
                }
                GUIUtility.ExitGUI();
            }
            if (!expanded) return;

            if (!_dlgEditBuffers.TryGetValue(entry.UniqueId, out string editText))
            {
                editText = string.Join("\n", entry.Lines);
                _dlgEditBuffers[entry.UniqueId] = editText;
            }

            GUILayout.BeginVertical(BlackWhiteSkin.CardStyle);
            GUILayout.Label(
                SkinSyncI18n.F("fmt.dlg_entry_meta", entry.Key, entry.ScopeBadge, entry.Lines.Count),
                BlackWhiteSkin.MutedWrapStyle,
                GUILayout.MinWidth(60f),
                GUILayout.ExpandWidth(true));

            // 展开后展示游戏原版台词对照区，便于对比修改前后差异
            if (entry.IsCustom)
            {
                GUILayout.Space(4f);
                DrawDialogueVanillaCompareBox(entry, cardInnerW);
                GUILayout.Space(6f);
                GUILayout.Label(
                    SkinSyncI18n.T("lbl.dlg_custom_edit_hdr"),
                    BlackWhiteSkin.RowLabelStyle,
                    GUILayout.MinWidth(60f),
                    GUILayout.ExpandWidth(true));
            }
            else
            {
                GUILayout.Space(4f);
                GUILayout.Label(
                    SkinSyncI18n.T("lbl.dlg_vanilla_edit_hdr"),
                    BlackWhiteSkin.MutedWrapStyle,
                    GUILayout.MinWidth(60f),
                    GUILayout.ExpandWidth(true));
            }

            GUILayout.Space(4f);
            int rowLines = Mathf.Max(2, CountTextLines(editText));
            float areaH = Mathf.Clamp(rowLines * 24f + 26f, 76f, 220f);
            string nextText = GUILayout.TextArea(
                editText,
                GUI.skin.textArea,
                GUILayout.ExpandWidth(true),
                GUILayout.Height(areaH));
            if (!string.Equals(nextText, editText, StringComparison.Ordinal))
            {
                _dlgEditBuffers[entry.UniqueId] = nextText;
            }

            GUILayout.Space(6f);
            DrawDialogueEntryActions(currentSkin, entry, cardInnerW);
            GUILayout.EndVertical();
        }

        private void DrawDialogueVanillaCompareBox(DialogueViewEntry entry, float cardInnerW)
        {
            GUILayout.BeginVertical(BlackWhiteSkin.CardStyle);
            if (entry.VanillaLines == null || entry.VanillaLines.Count == 0)
            {
                GUILayout.Label(
                    SkinSyncI18n.T("lbl.dlg_vanilla_missing"),
                    BlackWhiteSkin.MutedWrapStyle,
                    GUILayout.MinWidth(60f),
                    GUILayout.ExpandWidth(true));
                GUILayout.EndVertical();
                return;
            }

            int totalOrig = entry.VanillaLines.Count;
            GUILayout.Label(
                SkinSyncI18n.F("lbl.dlg_vanilla_compare_hdr", totalOrig),
                BlackWhiteSkin.RowLabelStyle,
                GUILayout.MinWidth(60f),
                GUILayout.ExpandWidth(true));
            GUILayout.Space(2f);

            string origKey = "dlg_orig:" + entry.UniqueId;
            if (!_currentExpanded.ContainsKey(origKey)) _currentExpanded[origKey] = false;
            bool showAll = totalOrig <= VanillaPreviewLineCap || _currentExpanded[origKey];
            int visibleOrig = showAll ? totalOrig : VanillaPreviewLineCap;

            for (int i = 0; i < visibleOrig; i++)
            {
                string lineText = totalOrig > 1
                    ? (i + 1) + ". " + entry.VanillaLines[i]
                    : entry.VanillaLines[i];
                GUILayout.Label(
                    lineText,
                    BlackWhiteSkin.MutedWrapStyle,
                    GUILayout.MinWidth(60f),
                    GUILayout.ExpandWidth(true));
            }

            if (totalOrig > VanillaPreviewLineCap)
            {
                GUILayout.Space(4f);
                string toggleLbl = showAll
                    ? SkinSyncI18n.F("btn.dlg_orig_collapse", VanillaPreviewLineCap)
                    : SkinSyncI18n.F("btn.dlg_orig_expand", totalOrig - visibleOrig);
                float toggleW = Mathf.Min(Mathf.Max(140f, cardInnerW - 32f),
                    CalcButtonWidth(BlackWhiteSkin.ControlBtnStyle, toggleLbl, 148f, 18f));
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(toggleLbl, BlackWhiteSkin.ControlBtnStyle, GUILayout.Width(toggleW), GUILayout.Height(34f)))
                {
                    ClearTextFocus();
                    _currentExpanded[origKey] = !showAll;
                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                    GUIUtility.ExitGUI();
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }

            GUILayout.EndVertical();
        }

        private void DrawDialogueEntryActions(string currentSkin, DialogueViewEntry entry, float cardInnerW)
        {
            string saveLbl = SkinSyncI18n.T("btn.dlg_save_entry");
            string revertLbl = SkinSyncI18n.T("btn.dlg_revert_entry");
            string restoreLbl = SkinSyncI18n.T("btn.dlg_restore_vanilla");
            float saveW = Mathf.Min(cardInnerW, CalcButtonWidth(BlackWhiteSkin.ButtonStyle, saveLbl, 148f, 18f));
            float revertW = Mathf.Min(cardInnerW, CalcButtonWidth(BlackWhiteSkin.ControlBtnStyle, revertLbl, 88f, 16f));
            float restoreW = Mathf.Min(cardInnerW, CalcButtonWidth(BlackWhiteSkin.ControlBtnStyle, restoreLbl, 96f, 16f));

            const float gap = 8f;
            float used = 0f;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(saveLbl, BlackWhiteSkin.ButtonStyle, GUILayout.Width(saveW), GUILayout.Height(ControlHeight)))
            {
                ClearTextFocus();
                SaveDialogueEntry(currentSkin, entry, _dlgEditBuffers[entry.UniqueId]);
            }
            used += saveW;

            if (used + gap + revertW > cardInnerW)
            {
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.Space(6f);
                GUILayout.BeginHorizontal();
                used = 0f;
            }
            else
            {
                GUILayout.Space(gap);
                used += gap;
            }

            if (GUILayout.Button(revertLbl, BlackWhiteSkin.ControlBtnStyle, GUILayout.Width(revertW), GUILayout.Height(ControlHeight)))
            {
                ClearTextFocus();
                _dlgEditBuffers[entry.UniqueId] = string.Join("\n", entry.Lines);
            }
            used += revertW;

            if (entry.IsCustom && entry.VanillaLines != null && entry.VanillaLines.Count > 0)
            {
                string fillLbl = SkinSyncI18n.T("btn.dlg_fill_vanilla");
                float fillW = Mathf.Min(cardInnerW, CalcButtonWidth(BlackWhiteSkin.ControlBtnStyle, fillLbl, 88f, 16f));
                if (used + gap + fillW > cardInnerW)
                {
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                    GUILayout.Space(6f);
                    GUILayout.BeginHorizontal();
                    used = 0f;
                }
                else
                {
                    GUILayout.Space(gap);
                    used += gap;
                }

                if (GUILayout.Button(fillLbl, BlackWhiteSkin.ControlBtnStyle, GUILayout.Width(fillW), GUILayout.Height(ControlHeight)))
                {
                    ClearTextFocus();
                    _dlgEditBuffers[entry.UniqueId] = string.Join("\n", entry.VanillaLines);
                }
                used += fillW;
            }

            if (entry.IsCustom)
            {
                if (used + gap + restoreW > cardInnerW)
                {
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                    GUILayout.Space(6f);
                    GUILayout.BeginHorizontal();
                }
                else
                {
                    GUILayout.Space(gap);
                }

                if (GUILayout.Button(restoreLbl, BlackWhiteSkin.ControlBtnStyle, GUILayout.Width(restoreW), GUILayout.Height(ControlHeight)))
                {
                    ClearTextFocus();
                    SaveDialogueEntry(currentSkin, entry, "");
                }
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }
    }
}
