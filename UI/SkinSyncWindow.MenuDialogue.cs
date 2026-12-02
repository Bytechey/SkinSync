using System;
using UnityEngine;

namespace SkinSyncMod
{
    internal sealed partial class SkinSyncWindow
    {
        private const float DialogueTipDurationSec = 6f;

        private string _dialogueTip;
        private float _dialogueTipUntil;
        private bool _dialogueTipVisible;

        private void DrawMenuAndDialogueSection(string currentSkin)
        {
            // 仅在 Layout 阶段更新提示可见态，确保同帧 Layout 与 Repaint 控件数量一致
            if (Event.current == null || Event.current.type == EventType.Layout)
            {
                _dialogueTipVisible = !string.IsNullOrEmpty(_dialogueTip) && Time.unscaledTime < _dialogueTipUntil;
            }

            DrawSectionHeader(SkinSyncI18n.T("sec.menu_dialogue"));
            GUILayout.BeginVertical(BlackWhiteSkin.CardStyle);

            bool hasMenu = MenuPortraitConfigLoader.HasMenuAssets(currentSkin);
            bool autoMenuOn = _cfg.ReplaceMenuPortrait.Value
                && (_cfg.AutoGenerateMenuPortrait.Value || _cfg.AutoGenerateSelectPortraits.Value);
            string menuStatus = hasMenu
                ? SkinSyncI18n.T("status.menu_portrait_detected")
                : (autoMenuOn
                    ? SkinSyncI18n.T("status.menu_portrait_auto")
                    : SkinSyncI18n.T("status.menu_portrait_missing"));
            GUILayout.Label(menuStatus, BlackWhiteSkin.BodyTextStyle,
                GUILayout.MinWidth(60f), GUILayout.ExpandWidth(true), GUILayout.MinHeight(38f));

            GUILayout.Space(RowGap);

            var dlgCfg = DialogueConfigLoader.Load(currentSkin);
            int keyCount = dlgCfg != null ? dlgCfg.CountConfiguredLineKeys() : 0;
            int pauseCount = dlgCfg != null
                ? ((dlgCfg.PauseQuotes?.Count ?? 0) + (dlgCfg.PauseQuotesLocales?.Count ?? 0))
                : 0;
            string dlgStatus = dlgCfg != null
                ? SkinSyncI18n.F("status.dialogue_loaded", keyCount, pauseCount)
                : SkinSyncI18n.T("status.dialogue_missing");
            GUILayout.Label(dlgStatus, BlackWhiteSkin.BodyTextStyle,
                GUILayout.MinWidth(60f), GUILayout.ExpandWidth(true), GUILayout.MinHeight(38f));

            GUILayout.Space(RowGap);

            WoundViewAttacher.DescribeSkinAssets(currentSkin, out int woundSprites, out bool hasWoundTheme);
            bool globalPanelColor = _cfg.WoundPanelColorEnabled.Value;
            bool autoWoundOn = _cfg.ReplaceWoundView.Value && _cfg.AutoGenerateWoundViewBody.Value;
            string panelColorState = globalPanelColor
                ? SkinSyncI18n.T("status.wound_theme_global")
                : SkinSyncI18n.T(hasWoundTheme ? "status.wound_theme_yes" : "status.wound_theme_no");
            string woundStatus = woundSprites > 0
                ? SkinSyncI18n.F("status.wound_view_loaded", woundSprites, panelColorState)
                : (autoWoundOn || globalPanelColor || hasWoundTheme
                    ? SkinSyncI18n.F("status.wound_view_auto",
                        SkinSyncI18n.T(autoWoundOn ? "status.wound_body_auto" : "status.wound_body_vanilla"),
                        panelColorState)
                    : SkinSyncI18n.T("status.wound_view_missing"));
            GUILayout.Label(woundStatus, BlackWhiteSkin.BodyTextStyle,
                GUILayout.MinWidth(60f), GUILayout.ExpandWidth(true), GUILayout.MinHeight(38f));

            float cardInnerW = Mathf.Max(220f, GetScrollContentWidth() - 48f);
            string exportLabel = SkinSyncI18n.T("btn.export_dialogue_template");
            float exportW = Mathf.Min(cardInnerW, CalcButtonWidth(BlackWhiteSkin.ButtonStyle, exportLabel, 170f, 22f));
            string reloadLabel = SkinSyncI18n.T("btn.reload_menu_dialogue");
            float reloadW = Mathf.Min(cardInnerW, CalcButtonWidth(BlackWhiteSkin.ButtonStyle, reloadLabel, 170f, 22f));
            string panelColorBtn = SkinSyncI18n.T("btn.open_wound_panel_colors");
            float panelColorW = Mathf.Min(cardInnerW, CalcButtonWidth(BlackWhiteSkin.ButtonStyle, panelColorBtn, 160f, 22f));

            const float btnGap = 10f;
            float rowUsed = 0f;

            GUILayout.Space(8f);
            GUILayout.BeginHorizontal();

            if (GUILayout.Button(exportLabel, BlackWhiteSkin.ButtonStyle,
                GUILayout.Width(exportW), GUILayout.Height(ButtonHeight)))
            {
                ClearTextFocus();
                if (DialogueConfigLoader.ExportTemplateForSkin(currentSkin, out string outPath, out string err))
                {
                    ModLog.Info($"已导出台词模板：{outPath}");
                    SetDialogueTip(SkinSyncI18n.F("msg.dialogue_template_exported", DialogueConfigLoader.TemplateFileName));
                }
                else
                {
                    ModLog.Warning($"导出台词模板失败：{err}");
                    SetDialogueTip(SkinSyncI18n.F("msg.dialogue_template_failed", err));
                }
            }
            rowUsed += exportW;

            if (rowUsed + btnGap + reloadW > cardInnerW)
            {
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.Space(6f);
                GUILayout.BeginHorizontal();
                rowUsed = 0f;
            }
            else
            {
                GUILayout.Space(btnGap);
                rowUsed += btnGap;
            }

            if (GUILayout.Button(reloadLabel, BlackWhiteSkin.ButtonStyle,
                GUILayout.Width(reloadW), GUILayout.Height(ButtonHeight)))
            {
                ClearTextFocus();
                SkinPathResolver.Invalidate(currentSkin);
                SkinPaletteExtractor.Invalidate(currentSkin);
                MenuPortraitAttacher.RefreshCurrentScene(clearCaches: true);
                DialogueResolver.InvalidateAndRefresh(clearConfigCache: true);
                WoundViewAttacher.Invalidate(currentSkin);
                WoundViewAttacher.RefreshAll();
                SkinSync.BroadcastLocalSkinContentUpdated(currentSkin);
                InvalidateDialogueEditorCache();
                SetDialogueTip(SkinSyncI18n.T("msg.menu_dialogue_reloaded"));
            }
            rowUsed += reloadW;

            if (rowUsed + btnGap + panelColorW > cardInnerW)
            {
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.Space(6f);
                GUILayout.BeginHorizontal();
            }
            else
            {
                GUILayout.Space(btnGap);
            }

            if (GUILayout.Button(panelColorBtn, BlackWhiteSkin.ButtonStyle,
                GUILayout.Width(panelColorW), GUILayout.Height(ButtonHeight)))
            {
                ClearTextFocus();
                _tab = 0;
                OpenWoundPalette(_woundColorSlot);
            }

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            if (_dialogueTipVisible)
            {
                GUILayout.Space(6f);
                GUILayout.Label(_dialogueTip, BlackWhiteSkin.MutedWrapStyle,
                    GUILayout.MinWidth(60f), GUILayout.ExpandWidth(true));
            }

            GUILayout.EndVertical();
        }

        private void SetDialogueTip(string text)
        {
            _dialogueTip = text;
            _dialogueTipUntil = Time.unscaledTime + DialogueTipDurationSec;
        }
    }
}
