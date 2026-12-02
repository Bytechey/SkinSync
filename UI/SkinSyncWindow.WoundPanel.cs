using System;
using System.Globalization;
using BepInEx.Configuration;
using UnityEngine;

namespace SkinSyncMod
{
    internal sealed partial class SkinSyncWindow
    {
        private sealed class WoundColorPreset
        {
            public string LabelKey;
            public string BgHex;
            public string AccentHex;
            public string TextHex;
            public string CritHex;
            public bool Enable;
        }

        private static readonly WoundColorPreset[] WoundPresets =
        {
            new WoundColorPreset { LabelKey = "preset.wound_vanilla", BgHex = "#2D4230", AccentHex = "#2FE081", TextHex = "#18B93B", CritHex = "#FF0008", Enable = false },
            new WoundColorPreset { LabelKey = "preset.wound_glacier", BgHex = "#172E40", AccentHex = "#56DCFF", TextHex = "#8CE8FF", CritHex = "#FF4A6E", Enable = true },
            new WoundColorPreset { LabelKey = "preset.wound_amber",   BgHex = "#3B2B14", AccentHex = "#FFB833", TextHex = "#FFD166", CritHex = "#FF3B30", Enable = true },
            new WoundColorPreset { LabelKey = "preset.wound_sakura",  BgHex = "#3B1E2E", AccentHex = "#FF7EB6", TextHex = "#FFB3D9", CritHex = "#FF2E4D", Enable = true },
            new WoundColorPreset { LabelKey = "preset.wound_cyber",   BgHex = "#271A3D", AccentHex = "#B37CFF", TextHex = "#D2B4FF", CritHex = "#FF4569", Enable = true },
            new WoundColorPreset { LabelKey = "preset.wound_crimson", BgHex = "#38171C", AccentHex = "#FF5A6E", TextHex = "#FF94A1", CritHex = "#FFE066", Enable = true },
            new WoundColorPreset { LabelKey = "preset.wound_mono",    BgHex = "#24282E", AccentHex = "#D8E2EC", TextHex = "#ECF2F8", CritHex = "#FF4D5E", Enable = true },
        };

        private static readonly string[] WoundSlotLabelKeys =
        {
            "lbl.wound_color_bg",
            "lbl.wound_color_accent",
            "lbl.wound_color_text",
            "lbl.wound_color_crit",
        };

        // RGB 手动滑块默认折叠；点击 #RRGGBB 色块弹出独立局内悬浮调色盘窗口
        private bool _rgbSlidersExpanded;
        private int _woundColorSlot;

        internal void Dispose()
        {
            DisposeWoundPaletteTextures();
        }

        private void DrawWoundPanelThemeSection()
        {
            DrawSectionHeader(SkinSyncI18n.T("sec.wound_panel_colors"));
            GUILayout.BeginVertical(BlackWhiteSkin.CardStyle);

            bool replaceWound = _cfg.ReplaceWoundView.Value;
            bool prevEnabled = GUI.enabled;
            GUI.enabled = prevEnabled && replaceWound;

            bool colorEnabled = DrawSwitch(SkinSyncI18n.T("sw.wound_panel_colors_enable"), _cfg.WoundPanelColorEnabled.Value);
            if (colorEnabled != _cfg.WoundPanelColorEnabled.Value)
            {
                _cfg.WoundPanelColorEnabled.Value = colorEnabled;
            }

            float cardInnerW = Mathf.Max(220f, GetScrollContentWidth() - 48f);

            GUILayout.Space(8f);
            DrawWoundPresetStrip(cardInnerW);

            GUILayout.Space(8f);
            DrawWoundTargetTabsAndHexButton(cardInnerW);

            // RGB 手动滑块默认折叠，玩家可直接点上方 #RRGGBB 色块打开悬浮调色盘，也可展开此栏精调单通道
            GUILayout.Space(8f);
            string rgbFoldLabel = (_rgbSlidersExpanded ? "▼ " : "▶ ")
                + SkinSyncI18n.T(_rgbSlidersExpanded ? "btn.wound_rgb_collapse" : "btn.wound_rgb_expand");
            float rgbFoldW = Mathf.Min(cardInnerW, CalcButtonWidth(BlackWhiteSkin.ControlBtnStyle, rgbFoldLabel, 210f, 22f));
            GUIStyle rgbFoldStyle = _rgbSlidersExpanded ? BlackWhiteSkin.ControlBtnActiveStyle : BlackWhiteSkin.ControlBtnStyle;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(rgbFoldLabel, rgbFoldStyle, GUILayout.Width(rgbFoldW), GUILayout.Height(ControlHeight)))
            {
                ClearTextFocus();
                _rgbSlidersExpanded = !_rgbSlidersExpanded;
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            if (_rgbSlidersExpanded)
            {
                GUILayout.Space(6f);
                GUI.enabled = prevEnabled && replaceWound && _cfg.WoundPanelColorEnabled.Value;
                ConfigEntry<string> activeEntry = GetActiveWoundColorEntry(out string defaultHex);
                Color curColor = DialogueConfigLoader.ParseHexColor(activeEntry.Value)
                    ?? DialogueConfigLoader.ParseHexColor(defaultHex)
                    ?? Color.white;
                Color32 cur32 = curColor;

                int r = DrawRgbChannelSlider("R", cur32.r);
                int g = DrawRgbChannelSlider("G", cur32.g);
                int b = DrawRgbChannelSlider("B", cur32.b);

                if (r != cur32.r || g != cur32.g || b != cur32.b)
                {
                    activeEntry.Value = $"#{r:X2}{g:X2}{b:X2}";
                    SyncPaletteFromActiveSlot(force: true);
                }
            }

            GUI.enabled = prevEnabled && replaceWound;
            GUILayout.Space(8f);

            string matchLabel = SkinSyncI18n.T("btn.wound_panel_match_skin");
            float matchW = CalcButtonWidth(BlackWhiteSkin.ButtonStyle, matchLabel, 170f, 20f);
            string resetLabel = SkinSyncI18n.T("btn.wound_panel_reset");
            float resetW = CalcButtonWidth(BlackWhiteSkin.ButtonStyle, resetLabel, 130f, 20f);
            bool splitActions = matchW + 10f + resetW > cardInnerW;

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(matchLabel, BlackWhiteSkin.ButtonStyle, GUILayout.Width(Mathf.Min(matchW, cardInnerW)), GUILayout.Height(ButtonHeight)))
            {
                ClearTextFocus();
                string curSkin = _getCurrentSkin?.Invoke();
                var pal = SkinPaletteExtractor.ExtractPalette(curSkin, 0);
                SkinPaletteExtractor.SuggestPanelColors(pal, out Color sBg, out Color sAccent, out Color sText, out Color sCrit);
                _cfg.ApplyWoundPanelColors(
                    ToHex(sBg), ToHex(sAccent), ToHex(sText), ToHex(sCrit), enable: true);
                SyncPaletteFromActiveSlot(force: true);
            }

            if (splitActions)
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

            if (GUILayout.Button(resetLabel, BlackWhiteSkin.ButtonStyle, GUILayout.Width(Mathf.Min(resetW, cardInnerW)), GUILayout.Height(ButtonHeight)))
            {
                ClearTextFocus();
                _cfg.ResetWoundPanelColors();
                SyncPaletteFromActiveSlot(force: true);
            }

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            GUILayout.Label(
                SkinSyncI18n.T("hint.wound_panel_colors"),
                BlackWhiteSkin.MutedWrapStyle,
                GUILayout.MinWidth(60f),
                GUILayout.ExpandWidth(true));

            GUI.enabled = prevEnabled;
            GUILayout.EndVertical();
        }

        private void DrawWoundPresetStrip(float maxRowWidth)
        {
            const float gap = 6f;
            float rowUsed = 0f;
            int rowItems = 0;

            GUILayout.BeginHorizontal();
            for (int i = 0; i < WoundPresets.Length; i++)
            {
                var p = WoundPresets[i];
                string label = SkinSyncI18n.T(p.LabelKey);
                bool active = IsPresetActive(p);
                GUIStyle style = active ? BlackWhiteSkin.ControlBtnActiveStyle : BlackWhiteSkin.ControlBtnStyle;
                float btnW = Mathf.Min(maxRowWidth, CalcButtonWidth(style, "   " + label, 108f, 24f));

                if (rowItems > 0 && rowUsed + gap + btnW > maxRowWidth)
                {
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                    GUILayout.Space(6f);
                    GUILayout.BeginHorizontal();
                    rowUsed = 0f;
                    rowItems = 0;
                }
                if (rowItems > 0)
                {
                    GUILayout.Space(gap);
                    rowUsed += gap;
                }

                Rect r = GUILayoutUtility.GetRect(btnW, ControlHeight, GUILayout.Width(btnW), GUILayout.Height(ControlHeight));
                if (GUI.Button(r, "   " + label, style))
                {
                    ClearTextFocus();
                    _cfg.ApplyWoundPanelColors(p.BgHex, p.AccentHex, p.TextHex, p.CritHex, p.Enable);
                    SyncPaletteFromActiveSlot(force: true);
                }

                Color swatch = DialogueConfigLoader.ParseHexColor(p.AccentHex) ?? Color.white;
                DrawColorSwatch(new Rect(r.x + 10f, r.y + (r.height - 14f) * 0.5f, 14f, 14f), swatch);
                rowUsed += btnW;
                rowItems++;
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private void DrawWoundTargetTabsAndHexButton(float maxRowWidth)
        {
            string[] hexes =
            {
                NormalizeDisplayHex(_cfg.WoundPanelBgColor.Value, SkinSyncSettings.DefaultWoundPanelBgHex),
                NormalizeDisplayHex(_cfg.WoundPanelAccentColor.Value, SkinSyncSettings.DefaultWoundPanelAccentHex),
                NormalizeDisplayHex(_cfg.WoundPanelTextColor.Value, SkinSyncSettings.DefaultWoundPanelTextHex),
                NormalizeDisplayHex(_cfg.WoundPanelCritTextColor.Value, SkinSyncSettings.DefaultWoundPanelCritHex),
            };

            const float gap = 6f;
            float rowUsed = 0f;
            int rowItems = 0;

            GUILayout.BeginHorizontal();
            for (int i = 0; i < 4; i++)
            {
                string label = SkinSyncI18n.T(WoundSlotLabelKeys[i]);
                bool sel = _woundColorSlot == i;
                GUIStyle style = sel ? BlackWhiteSkin.ControlBtnActiveStyle : BlackWhiteSkin.ControlBtnStyle;
                float btnW = Mathf.Min(maxRowWidth, CalcButtonWidth(style, "   " + label, 118f, 24f));

                if (rowItems > 0 && rowUsed + gap + btnW > maxRowWidth)
                {
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                    GUILayout.Space(6f);
                    GUILayout.BeginHorizontal();
                    rowUsed = 0f;
                    rowItems = 0;
                }
                if (rowItems > 0)
                {
                    GUILayout.Space(gap);
                    rowUsed += gap;
                }

                Rect r = GUILayoutUtility.GetRect(btnW, ControlHeight, GUILayout.Width(btnW), GUILayout.Height(ControlHeight));
                if (GUI.Button(r, "   " + label, style))
                {
                    ClearTextFocus();
                    _woundColorSlot = i;
                    SyncPaletteFromActiveSlot(force: true);
                }
                Color swatch = DialogueConfigLoader.ParseHexColor(hexes[i]) ?? Color.white;
                DrawColorSwatch(new Rect(r.x + 10f, r.y + (r.height - 14f) * 0.5f, 14f, 14f), swatch);
                rowUsed += btnW;
                rowItems++;
            }

            // 可点击的 #RRGGBB 调色盘按钮：替代原先不可点击的纯文本色号，点击即弹出独立悬浮 RGB 调色盘
            string curHex = hexes[Mathf.Clamp(_woundColorSlot, 0, 3)];
            string hexBtnText = "    " + curHex + " " + SkinSyncI18n.T("btn.wound_palette_open");
            bool woundPickerOpen = _woundPaletteOpen && _paletteTarget == PaletteTargetKind.WoundPanel;
            GUIStyle hexStyle = woundPickerOpen ? BlackWhiteSkin.ControlBtnActiveStyle : BlackWhiteSkin.ButtonStyle;
            float hexW = Mathf.Min(maxRowWidth, CalcButtonWidth(hexStyle, hexBtnText, 168f, 22f));
            if (rowItems > 0 && rowUsed + gap + hexW > maxRowWidth)
            {
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.Space(6f);
                GUILayout.BeginHorizontal();
            }
            else if (rowItems > 0)
            {
                GUILayout.Space(gap);
            }

            Rect hexSlot = GUILayoutUtility.GetRect(hexW, ControlHeight, GUILayout.Width(hexW), GUILayout.Height(ControlHeight));
            if (GUI.Button(hexSlot, hexBtnText, hexStyle))
            {
                ClearTextFocus();
                if (woundPickerOpen) CloseWoundPalette();
                else OpenWoundPalette(_woundColorSlot);
            }
            Color activeSwatch = DialogueConfigLoader.ParseHexColor(curHex) ?? Color.white;
            DrawColorSwatch(new Rect(hexSlot.x + 10f, hexSlot.y + (hexSlot.height - 16f) * 0.5f, 16f, 16f), activeSwatch);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private static int DrawRgbChannelSlider(string channelLabel, byte currentValue)
        {
            bool prevChanged = GUI.changed;
            GUI.changed = false;

            string badge = currentValue.ToString(CultureInfo.InvariantCulture);
            GUILayout.BeginHorizontal();
            GUILayout.Label(channelLabel, BlackWhiteSkin.RowLabelStyle, GUILayout.Width(42f), GUILayout.MinHeight(ControlHeight));
            GUILayout.Space(8f);
            float raw = GUILayout.HorizontalSlider(
                currentValue,
                0f,
                255f,
                BlackWhiteSkin.SliderTrackStyle,
                BlackWhiteSkin.SliderThumbStyle,
                GUILayout.MinWidth(140f),
                GUILayout.ExpandWidth(true));
            bool moved = GUI.changed;
            GUILayout.Space(12f);
            Rect valSlot = ReserveVerticalCenterSlot(72f, ControlHeight);
            GUI.Label(valSlot, badge, BlackWhiteSkin.ValueBoxStyle);
            GUILayout.EndHorizontal();
            GUILayout.Space(4f);

            GUI.changed = prevChanged || moved;
            return moved ? Mathf.Clamp(Mathf.RoundToInt(raw), 0, 255) : currentValue;
        }

        private ConfigEntry<string> GetActiveWoundColorEntry(out string defaultHex)
        {
            switch (_woundColorSlot)
            {
                case 1:
                    defaultHex = SkinSyncSettings.DefaultWoundPanelAccentHex;
                    return _cfg.WoundPanelAccentColor;
                case 2:
                    defaultHex = SkinSyncSettings.DefaultWoundPanelTextHex;
                    return _cfg.WoundPanelTextColor;
                case 3:
                    defaultHex = SkinSyncSettings.DefaultWoundPanelCritHex;
                    return _cfg.WoundPanelCritTextColor;
                default:
                    defaultHex = SkinSyncSettings.DefaultWoundPanelBgHex;
                    return _cfg.WoundPanelBgColor;
            }
        }

        private bool IsPresetActive(WoundColorPreset p)
        {
            if (p.Enable != _cfg.WoundPanelColorEnabled.Value) return false;
            if (!p.Enable) return true;
            return string.Equals(_cfg.WoundPanelBgColor.Value, p.BgHex, StringComparison.OrdinalIgnoreCase)
                && string.Equals(_cfg.WoundPanelAccentColor.Value, p.AccentHex, StringComparison.OrdinalIgnoreCase)
                && string.Equals(_cfg.WoundPanelTextColor.Value, p.TextHex, StringComparison.OrdinalIgnoreCase)
                && string.Equals(_cfg.WoundPanelCritTextColor.Value, p.CritHex, StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeDisplayHex(string raw, string fallback)
        {
            string s = string.IsNullOrWhiteSpace(raw) ? fallback : raw.Trim().ToUpperInvariant();
            if (!s.StartsWith("#", StringComparison.Ordinal)) s = "#" + s;
            return s;
        }

        private static void DrawColorSwatch(Rect rect, Color color)
        {
            Color prev = GUI.color;
            GUI.color = new Color(color.r, color.g, color.b, 1f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = prev;
            BlackWhiteSkin.DrawBorder(rect, 1f);
        }

        private static string ToHex(Color c)
        {
            Color32 c32 = c;
            return $"#{c32.r:X2}{c32.g:X2}{c32.b:X2}";
        }
    }
}
