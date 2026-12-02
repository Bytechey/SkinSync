using System;
using BepInEx.Configuration;
using UnityEngine;

namespace SkinSyncMod
{
    internal sealed partial class SkinSyncWindow
    {
        private const float PaletteWinW = 540f;
        private const float PaletteWinH = 406f;
        private const float PaletteTitleH = 52f;
        private const float PaletteCloseSize = 36f;

        private static readonly string[] QuickPaletteHexes =
        {
            "#172E40", "#2D4230", "#3B2B14", "#3B1E2E", "#271A3D", "#24282E",
            "#56DCFF", "#2FE081", "#FFD166", "#FF7EB6", "#B37CFF", "#FF4A6E",
        };

        private enum PaletteTargetKind
        {
            WoundPanel,
            DialogueTextColor,
        }

        private bool _woundPaletteOpen;
        private PaletteTargetKind _paletteTarget = PaletteTargetKind.WoundPanel;
        private string _paletteDialogueSkin = "";
        private bool _paletteDialogueDirty;
        private bool _paletteDrawActive;
        private bool _palettePosInitialized;
        private bool _paletteLastEmbedded;
        private Rect _paletteRect = new Rect(120f, 100f, PaletteWinW, PaletteWinH);
        private float _paletteH = 0.54f;
        private float _paletteS = 0.65f;
        private float _paletteV = 0.85f;
        private float _renderedSvHue = -1f;
        private string _paletteHexBuf = "";
        private string _paletteSyncedHex = "";
        private int _paletteSyncedSlot = -1;
        private bool _draggingSv;
        private bool _draggingHue;
        private bool _draggingPopup;
        private Vector2 _popupDragOffset;
        private Texture2D _paletteSvTex;
        private Texture2D _paletteHueTex;

        internal bool IsWoundPaletteOpen => _woundPaletteOpen;

        internal void CloseWoundPalette()
        {
            if (_paletteTarget == PaletteTargetKind.DialogueTextColor && _paletteDialogueDirty)
            {
                FlushDialoguePaletteColorSave();
            }
            _woundPaletteOpen = false;
            _draggingSv = false;
            _draggingHue = false;
            _draggingPopup = false;
            _paletteDialogueDirty = false;
        }

        internal void OpenWoundPalette(int slotIndex)
        {
            if (_paletteTarget == PaletteTargetKind.DialogueTextColor && _paletteDialogueDirty)
            {
                FlushDialoguePaletteColorSave();
            }
            _paletteTarget = PaletteTargetKind.WoundPanel;
            _paletteDialogueDirty = false;
            _woundColorSlot = Mathf.Clamp(slotIndex, 0, 3);
            _woundPaletteOpen = true;
            _palettePosInitialized = false;
            _draggingSv = false;
            _draggingHue = false;
            _draggingPopup = false;
            SyncPaletteFromActiveSlot(force: true);
        }

        internal void OpenDialogueColorPalette(string skinId)
        {
            _paletteTarget = PaletteTargetKind.DialogueTextColor;
            _paletteDialogueSkin = skinId ?? "";
            _paletteDialogueDirty = false;
            _woundPaletteOpen = true;
            _palettePosInitialized = false;
            _draggingSv = false;
            _draggingHue = false;
            _draggingPopup = false;
            SyncPaletteFromActiveSlot(force: true);
        }

        private void BeginPaletteFrameSnapshot()
        {
            if (Event.current == null || Event.current.type == EventType.Layout)
            {
                _paletteDrawActive = _woundPaletteOpen;
            }
            // 模态浮层打开时提前吞掉滚轮，防止穿透滚动底层页签
            if (_paletteDrawActive && Event.current != null && Event.current.type == EventType.ScrollWheel)
            {
                Event.current.Use();
            }
        }

        private void DisposeWoundPaletteTextures()
        {
            if (_paletteSvTex != null)
            {
                UnityEngine.Object.Destroy(_paletteSvTex);
                _paletteSvTex = null;
            }
            if (_paletteHueTex != null)
            {
                UnityEngine.Object.Destroy(_paletteHueTex);
                _paletteHueTex = null;
            }
            _renderedSvHue = -1f;
            _draggingSv = false;
            _draggingHue = false;
            _draggingPopup = false;
        }

        /// <summary>在当前窗口/嵌入区顶层绘制模态 RGB 调色盘浮层，避免与宿主 GUI.ModalWindow 冲突。</summary>
        private void DrawWoundPaletteOverlay(Rect hostRect)
        {
            if (!_paletteDrawActive) return;

            float hostW = Mathf.Max(360f, hostRect.width);
            float hostH = Mathf.Max(320f, hostRect.height);
            hostRect = new Rect(hostRect.x, hostRect.y, hostW, hostH);

            float popW = Mathf.Min(PaletteWinW, Mathf.Max(420f, hostW - 24f));
            float popH = Mathf.Min(PaletteWinH, Mathf.Max(344f, hostH - 24f));
            if (!_palettePosInitialized || _paletteLastEmbedded != _drawingEmbedded)
            {
                _paletteRect = new Rect(
                    hostRect.x + Mathf.Max(8f, (hostW - popW) * 0.5f),
                    hostRect.y + Mathf.Max(8f, (hostH - popH) * 0.5f),
                    popW,
                    popH);
                _palettePosInitialized = true;
                _paletteLastEmbedded = _drawingEmbedded;
            }
            _paletteRect.width = popW;
            _paletteRect.height = popH;
            ClampPaletteRectToHost(hostRect);

            if (!Input.GetMouseButton(0) && Event.current != null && Event.current.type == EventType.Repaint)
            {
                bool wasDraggingColor = _draggingSv || _draggingHue;
                _draggingSv = false;
                _draggingHue = false;
                _draggingPopup = false;
                if (wasDraggingColor && _paletteTarget == PaletteTargetKind.DialogueTextColor && _paletteDialogueDirty)
                {
                    FlushDialoguePaletteColorSave();
                }
            }

            try
            {
                SyncPaletteFromActiveSlot(force: false);
                EnsurePaletteTextures();

                HandleOverlayOuterEvents(hostRect);

                // 半透明遮罩 + 投影 + 纯黑实体弹窗底板，确保叠加在任何宿主面板之上都清晰可读
                DrawSolidRect(hostRect, new Color(0f, 0f, 0f, 0.62f));
                DrawSolidRect(
                    new Rect(_paletteRect.x + 6f, _paletteRect.y + 6f, _paletteRect.width, _paletteRect.height),
                    new Color(0f, 0f, 0f, 0.78f));
                DrawSolidRect(_paletteRect, new Color(0.05f, 0.05f, 0.05f, 0.98f));
                BlackWhiteSkin.DrawBorder(_paletteRect, 4f);

                GUI.BeginGroup(_paletteRect);
                try
                {
                    DrawPaletteGroupInner(popW, popH);
                }
                finally
                {
                    GUI.EndGroup();
                }
            }
            catch (ExitGUIException)
            {
                throw;
            }
            catch (Exception ex)
            {
                ModLog.Warning($"DrawWoundPaletteOverlay 异常：{ex}");
                CloseWoundPalette();
            }
        }

        private void HandleOverlayOuterEvents(Rect hostRect)
        {
            Event ev = Event.current;
            if (ev == null) return;

            if (ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Escape)
            {
                ClearTextFocus();
                CloseWoundPalette();
                ev.Use();
                return;
            }

            var titleDragRect = new Rect(
                _paletteRect.x,
                _paletteRect.y,
                Mathf.Max(80f, _paletteRect.width - PaletteCloseSize - 18f),
                PaletteTitleH);

            if (ev.type == EventType.MouseUp && _draggingPopup)
            {
                _draggingPopup = false;
                ev.Use();
                return;
            }

            if (ev.type == EventType.MouseDrag && ev.button == 0 && _draggingPopup)
            {
                _paletteRect.position = ev.mousePosition - _popupDragOffset;
                ClampPaletteRectToHost(hostRect);
                ev.Use();
                return;
            }

            if (ev.type == EventType.MouseDown && ev.button == 0)
            {
                if (titleDragRect.Contains(ev.mousePosition))
                {
                    ClearTextFocus();
                    _draggingPopup = true;
                    _popupDragOffset = ev.mousePosition - _paletteRect.position;
                    ev.Use();
                    return;
                }

                if (hostRect.Contains(ev.mousePosition)
                    && !_paletteRect.Contains(ev.mousePosition)
                    && !_draggingSv && !_draggingHue && !_draggingPopup)
                {
                    ClearTextFocus();
                    CloseWoundPalette();
                    ev.Use();
                }
            }
        }

        private void ClampPaletteRectToHost(Rect hostRect)
        {
            float minX = hostRect.x + 4f;
            float minY = hostRect.y + 4f;
            float maxX = Mathf.Max(minX, hostRect.xMax - _paletteRect.width - 4f);
            float maxY = Mathf.Max(minY, hostRect.yMax - _paletteRect.height - 4f);
            _paletteRect.x = Mathf.Clamp(_paletteRect.x, minX, maxX);
            _paletteRect.y = Mathf.Clamp(_paletteRect.y, minY, maxY);
        }

        private void DrawPaletteGroupInner(float popW, float popH)
        {
            float closeY = (PaletteTitleH - PaletteCloseSize) * 0.5f;
            var closeRect = new Rect(popW - PaletteCloseSize - 10f, closeY, PaletteCloseSize, PaletteCloseSize);
            string slotLabel = _paletteTarget == PaletteTargetKind.DialogueTextColor
                ? SkinSyncI18n.T("lbl.dlg_text_color_slot")
                : SkinSyncI18n.T(WoundSlotLabelKeys[Mathf.Clamp(_woundColorSlot, 0, 3)]);
            string titleText = SkinSyncI18n.F("fmt.wound_palette_editing", slotLabel);
            GUI.Label(new Rect(16f, 6f, closeRect.x - 22f, PaletteTitleH - 12f), titleText, BlackWhiteSkin.SectionHeaderStyle);

            if (GUI.Button(closeRect, GUIContent.none, BlackWhiteSkin.ButtonStyle))
            {
                ClearTextFocus();
                CloseWoundPalette();
            }
            BlackWhiteSkin.DrawBorder(closeRect, 3f);
            BlackWhiteSkin.DrawCloseX(new Rect(closeRect.x + 9f, closeRect.y + 9f,
                closeRect.width - 18f, closeRect.height - 18f), 4f);
            BlackWhiteSkin.DrawHLine(new Rect(0f, PaletteTitleH, popW, 3f));

            const float padX = 16f;
            float innerW = popW - padX * 2f;
            float curY = PaletteTitleH + 12f;

            // 医疗面板模式显示 4 槽位切换；台词字幕模式显示实时字幕颜色预览条
            if (_paletteTarget == PaletteTargetKind.DialogueTextColor)
            {
                DrawDialoguePalettePreviewBar(padX, curY, innerW, 36f);
            }
            else
            {
                DrawPaletteSlotRowFixed(padX, curY, innerW, 36f);
            }
            curY += 36f + 12f;

            // 底部栏预留高度，剩余纵向空间全部给 SV 方块 + Hue 色相条 + 右侧色号与色板
            const float footerH = 46f;
            const float bottomPad = 14f;
            float pickerH = Mathf.Clamp(popH - curY - footerH - bottomPad - 12f, 140f, 196f);
            DrawPalettePickerFixed(padX, curY, innerW, pickerH);

            // 底部提示 + 关闭按钮
            float footerY = popH - bottomPad - footerH;
            string closeLbl = SkinSyncI18n.T("btn.wound_palette_close");
            float closeW = CalcButtonWidth(BlackWhiteSkin.ButtonStyle, closeLbl, 96f, 18f);
            GUI.Label(
                new Rect(padX, footerY, Mathf.Max(80f, innerW - closeW - 10f), footerH),
                SkinSyncI18n.T("hint.wound_palette_popup"),
                BlackWhiteSkin.MutedWrapStyle);
            if (GUI.Button(new Rect(padX + innerW - closeW, footerY, closeW, footerH), closeLbl, BlackWhiteSkin.ButtonStyle))
            {
                ClearTextFocus();
                CloseWoundPalette();
            }
        }

        private void DrawPaletteSlotRowFixed(float x, float y, float width, float height)
        {
            string[] hexes =
            {
                NormalizeDisplayHex(_cfg.WoundPanelBgColor.Value, SkinSyncSettings.DefaultWoundPanelBgHex),
                NormalizeDisplayHex(_cfg.WoundPanelAccentColor.Value, SkinSyncSettings.DefaultWoundPanelAccentHex),
                NormalizeDisplayHex(_cfg.WoundPanelTextColor.Value, SkinSyncSettings.DefaultWoundPanelTextHex),
                NormalizeDisplayHex(_cfg.WoundPanelCritTextColor.Value, SkinSyncSettings.DefaultWoundPanelCritHex),
            };
            const float gap = 6f;
            float slotW = (width - gap * 3f) / 4f;

            for (int i = 0; i < 4; i++)
            {
                var r = new Rect(x + i * (slotW + gap), y, slotW, height);
                string lbl = "   " + SkinSyncI18n.T(WoundSlotLabelKeys[i]);
                GUIStyle style = _woundColorSlot == i ? BlackWhiteSkin.ControlBtnActiveStyle : BlackWhiteSkin.ControlBtnStyle;
                if (GUI.Button(r, lbl, style))
                {
                    ClearTextFocus();
                    _woundColorSlot = i;
                    SyncPaletteFromActiveSlot(force: true);
                }
                Color sw = DialogueConfigLoader.ParseHexColor(hexes[i]) ?? Color.white;
                DrawColorSwatch(new Rect(r.x + 8f, r.y + (r.height - 14f) * 0.5f, 14f, 14f), sw);
            }
        }

        private void DrawDialoguePalettePreviewBar(float x, float y, float width, float height)
        {
            var barRect = new Rect(x, y, width, height);
            DrawSolidRect(barRect, new Color(0.08f, 0.08f, 0.08f, 1f));
            BlackWhiteSkin.DrawBorder(barRect, 1f);

            Color curColor = Color.HSVToRGB(_paletteH, _paletteS, _paletteV);
            Color prev = GUI.color;
            GUI.color = new Color(curColor.r, curColor.g, curColor.b, 1f);
            GUI.Label(
                new Rect(x + 12f, y + 2f, Mathf.Max(40f, width - 24f), height - 4f),
                SkinSyncI18n.T("fmt.dlg_palette_preview"),
                BlackWhiteSkin.SingleLineLabelStyle);
            GUI.color = prev;
        }

        private void DrawPalettePickerFixed(float x, float y, float width, float height)
        {
            ConfigEntry<string> activeEntry = null;
            string defaultHex = "#FFFFFF";
            if (_paletteTarget == PaletteTargetKind.WoundPanel)
            {
                activeEntry = GetActiveWoundColorEntry(out defaultHex);
            }
            Color curColor = Color.HSVToRGB(_paletteH, _paletteS, _paletteV);
            Color32 cur32 = curColor;

            const float hueW = 30f;
            const float gap = 12f;
            float rightW = Mathf.Clamp(width * 0.40f, 184f, 214f);
            float svW = Mathf.Max(140f, width - rightW - hueW - gap * 2f);

            var svRect = new Rect(x, y, svW, height);
            var hueRect = new Rect(svRect.xMax + gap, y, hueW, height);
            var rightRect = new Rect(hueRect.xMax + gap, y, width - svW - hueW - gap * 2f, height);

            if (HandlePaletteInput(svRect, hueRect))
            {
                curColor = Color.HSVToRGB(_paletteH, _paletteS, _paletteV);
                cur32 = curColor;
                ApplyPickedColor(activeEntry, curColor, updateHexBuf: true, commitDialogueNow: false);
            }

            GUI.DrawTexture(svRect, _paletteSvTex, ScaleMode.StretchToFill, false);
            BlackWhiteSkin.DrawBorder(svRect, 1f);
            DrawPaletteCursor(
                svRect.x + Mathf.Clamp01(_paletteS) * svRect.width,
                svRect.y + (1f - Mathf.Clamp01(_paletteV)) * svRect.height);

            GUI.DrawTexture(hueRect, _paletteHueTex, ScaleMode.StretchToFill, false);
            BlackWhiteSkin.DrawBorder(hueRect, 1f);
            float hy = hueRect.y + (1f - Mathf.Clamp01(_paletteH)) * hueRect.height;
            DrawSolidRect(new Rect(hueRect.x - 1f, hy - 3f, hueRect.width + 2f, 6f), Color.black);
            DrawSolidRect(new Rect(hueRect.x, hy - 1.5f, hueRect.width, 3f), Color.white);

            DrawPaletteRightMetaFixed(rightRect, activeEntry, defaultHex, curColor, cur32);
        }

        private void DrawPaletteRightMetaFixed(
            Rect r, ConfigEntry<string> activeEntry, string defaultHex, Color curColor, Color32 cur32)
        {
            float cy = r.y;
            const float previewW = 42f;
            DrawColorSwatch(new Rect(r.x, cy, previewW, ControlHeight), curColor);

            var hexRect = new Rect(r.x + previewW + 8f, cy, Mathf.Max(90f, r.width - previewW - 8f), ControlHeight);
            string nextHex = GUI.TextField(hexRect, _paletteHexBuf, 7, GUI.skin.textField);
            if (!string.Equals(nextHex, _paletteHexBuf, StringComparison.Ordinal))
            {
                _paletteHexBuf = nextHex;
                Color? parsed = DialogueConfigLoader.ParseHexColor(nextHex);
                if (parsed.HasValue)
                {
                    ApplyPickedColor(activeEntry, parsed.Value, updateHexBuf: false, commitDialogueNow: true);
                    Color.RGBToHSV(parsed.Value, out _paletteH, out _paletteS, out _paletteV);
                    UpdateSvTextureIfNeeded();
                }
            }

            cy += ControlHeight + 8f;
            GUI.Label(new Rect(r.x, cy, r.width, 28f), $"RGB  {cur32.r}, {cur32.g}, {cur32.b}", BlackWhiteSkin.MutedLabelStyle);
            cy += 28f + 10f;

            const float cellGap = 6f;
            float cell = Mathf.Floor(Mathf.Min(28f, (r.width - cellGap * 5f) / 6f));
            for (int row = 0; row < 2; row++)
            {
                for (int col = 0; col < 6; col++)
                {
                    string hex = QuickPaletteHexes[row * 6 + col];
                    Color swCol = DialogueConfigLoader.ParseHexColor(hex) ?? Color.white;
                    var cellRect = new Rect(r.x + col * (cell + cellGap), cy + row * (cell + cellGap), cell, cell);
                    if (GUI.Button(cellRect, GUIContent.none, GUIStyle.none))
                    {
                        ClearTextFocus();
                        Color.RGBToHSV(swCol, out _paletteH, out _paletteS, out _paletteV);
                        UpdateSvTextureIfNeeded();
                        ApplyPickedColor(activeEntry, swCol, updateHexBuf: true, commitDialogueNow: true);
                    }
                    DrawColorSwatch(cellRect, swCol);
                }
            }

            if (activeEntry != null && string.IsNullOrEmpty(activeEntry.Value))
            {
                _paletteHexBuf = defaultHex;
            }
        }

        private bool HandlePaletteInput(Rect svRect, Rect hueRect)
        {
            Event ev = Event.current;
            if (ev == null) return false;

            if (ev.type == EventType.MouseUp && (_draggingSv || _draggingHue))
            {
                _draggingSv = false;
                _draggingHue = false;
                if (_paletteTarget == PaletteTargetKind.DialogueTextColor && _paletteDialogueDirty)
                {
                    FlushDialoguePaletteColorSave();
                }
                ev.Use();
                return false;
            }

            if (ev.type == EventType.MouseDown && ev.button == 0)
            {
                if (svRect.Contains(ev.mousePosition))
                {
                    ClearTextFocus();
                    _draggingSv = true;
                    _draggingHue = false;
                    UpdateSvFromMouse(svRect, ev.mousePosition);
                    ev.Use();
                    return true;
                }
                if (hueRect.Contains(ev.mousePosition))
                {
                    ClearTextFocus();
                    _draggingHue = true;
                    _draggingSv = false;
                    UpdateHueFromMouse(hueRect, ev.mousePosition);
                    ev.Use();
                    return true;
                }
            }
            else if (ev.type == EventType.MouseDrag && ev.button == 0)
            {
                if (_draggingSv)
                {
                    UpdateSvFromMouse(svRect, ev.mousePosition);
                    ev.Use();
                    return true;
                }
                if (_draggingHue)
                {
                    UpdateHueFromMouse(hueRect, ev.mousePosition);
                    ev.Use();
                    return true;
                }
            }
            return false;
        }

        private void UpdateSvFromMouse(Rect svRect, Vector2 pos)
        {
            _paletteS = Mathf.Clamp01((pos.x - svRect.x) / Mathf.Max(1f, svRect.width));
            _paletteV = 1f - Mathf.Clamp01((pos.y - svRect.y) / Mathf.Max(1f, svRect.height));
        }

        private void UpdateHueFromMouse(Rect hueRect, Vector2 pos)
        {
            _paletteH = 1f - Mathf.Clamp01((pos.y - hueRect.y) / Mathf.Max(1f, hueRect.height));
            UpdateSvTextureIfNeeded();
        }

        private void ApplyPickedColor(
            ConfigEntry<string> activeEntry, Color picked, bool updateHexBuf = true, bool commitDialogueNow = true)
        {
            string hex = ToHex(picked);
            if (_paletteTarget == PaletteTargetKind.DialogueTextColor)
            {
                _dlgColorHexBuf = hex;
                _paletteSyncedHex = hex;
                _paletteSyncedSlot = 100;
                if (updateHexBuf) _paletteHexBuf = hex;
                _paletteDialogueDirty = true;
                if (commitDialogueNow)
                {
                    FlushDialoguePaletteColorSave();
                }
                return;
            }

            if (!_cfg.WoundPanelColorEnabled.Value)
            {
                _cfg.WoundPanelColorEnabled.Value = true;
            }
            if (activeEntry != null && !string.Equals(activeEntry.Value, hex, StringComparison.OrdinalIgnoreCase))
            {
                activeEntry.Value = hex;
            }
            _paletteSyncedHex = hex;
            _paletteSyncedSlot = _woundColorSlot;
            if (updateHexBuf) _paletteHexBuf = hex;
        }

        private void FlushDialoguePaletteColorSave()
        {
            _paletteDialogueDirty = false;
            if (!string.IsNullOrEmpty(_paletteDialogueSkin))
            {
                SaveDialogueHeader(_paletteDialogueSkin);
            }
        }

        private void SyncPaletteFromActiveSlot(bool force)
        {
            int activeSlotId;
            string hex;
            if (_paletteTarget == PaletteTargetKind.DialogueTextColor)
            {
                activeSlotId = 100;
                hex = NormalizeDisplayHex(_dlgColorHexBuf, "#FFFFFF");
            }
            else
            {
                activeSlotId = _woundColorSlot;
                ConfigEntry<string> activeEntry = GetActiveWoundColorEntry(out string defaultHex);
                hex = NormalizeDisplayHex(activeEntry.Value, defaultHex);
            }

            if (!force && _paletteSyncedSlot == activeSlotId
                && string.Equals(_paletteSyncedHex, hex, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            Color c = DialogueConfigLoader.ParseHexColor(hex) ?? Color.white;
            Color.RGBToHSV(c, out float h, out float s, out float v);
            if (s > 0.005f) _paletteH = h;
            _paletteS = s;
            _paletteV = v;
            _paletteHexBuf = hex;
            _paletteSyncedHex = hex;
            _paletteSyncedSlot = activeSlotId;
            UpdateSvTextureIfNeeded();
        }

        private void EnsurePaletteTextures()
        {
            if (_paletteHueTex == null)
            {
                const int hh = 128;
                _paletteHueTex = new Texture2D(1, hh, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                var px = new Color32[hh];
                for (int y = 0; y < hh; y++)
                {
                    px[y] = Color.HSVToRGB((float)y / (hh - 1), 1f, 1f);
                }
                _paletteHueTex.SetPixels32(px);
                _paletteHueTex.Apply(false, makeNoLongerReadable: true);
            }

            if (_paletteSvTex == null)
            {
                _paletteSvTex = new Texture2D(64, 64, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                _renderedSvHue = -1f;
            }
            UpdateSvTextureIfNeeded();
        }

        private void UpdateSvTextureIfNeeded()
        {
            if (_paletteSvTex == null) return;
            if (Mathf.Abs(_paletteH - _renderedSvHue) <= 0.001f) return;

            const int w = 64;
            const int h = 64;
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = (float)y / (h - 1);
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    px[row + x] = Color.HSVToRGB(_paletteH, (float)x / (w - 1), v);
                }
            }
            _paletteSvTex.SetPixels32(px);
            _paletteSvTex.Apply(false, makeNoLongerReadable: false);
            _renderedSvHue = _paletteH;
        }

        private static void DrawSolidRect(Rect rect, Color color)
        {
            Color prev = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = prev;
        }

        private static void DrawPaletteCursor(float cx, float cy)
        {
            DrawSolidRect(new Rect(cx - 6f, cy - 6f, 12f, 12f), Color.black);
            DrawSolidRect(new Rect(cx - 4f, cy - 4f, 8f, 8f), Color.white);
            DrawSolidRect(new Rect(cx - 2f, cy - 2f, 4f, 4f), Color.black);
        }
    }
}
