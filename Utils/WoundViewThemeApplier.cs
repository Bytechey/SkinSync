using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace SkinSyncMod
{
    /// <summary>管理医疗面板（WoundView）终端底色、图标线条色、心电图波形色、面板文字色与物种名的实时应用与无损还原。</summary>
    internal static partial class WoundViewThemeApplier
    {
        private static readonly FieldInfo SpeciesTextField = AccessTools.Field(typeof(WoundView), "speciesText");
        private static readonly Type EcgType = AccessTools.TypeByName("ECGVisualizer");
        private static readonly FieldInfo EcgImgField = EcgType != null ? AccessTools.Field(EcgType, "img") : null;
        private static readonly FieldInfo EcgTexField = EcgType != null ? AccessTools.Field(EcgType, "tex") : null;
        private static readonly FieldInfo EcgBufferField = EcgType != null ? AccessTools.Field(EcgType, "pixelBuffer") : null;

        private static bool _tmpPropsResolved;
        private static PropertyInfo _tmpTextProp;
        private static PropertyInfo _tmpColorProp;

        internal struct ResolvedPanelPalette : IEquatable<ResolvedPanelPalette>
        {
            public bool Active;
            public Color BgColor;
            public Color AccentColor;
            public Color TextColor;
            public Color CritTextColor;

            public Color32 Bg32 => BgColor;
            public Color32 Accent32 => AccentColor;
            public Color32 Text32 => TextColor;
            public Color32 Crit32 => CritTextColor;

            public bool Equals(ResolvedPanelPalette other)
            {
                if (!Active && !other.Active) return true;
                if (Active != other.Active) return false;
                return SameColor(Bg32, other.Bg32)
                    && SameColor(Accent32, other.Accent32)
                    && SameColor(Text32, other.Text32)
                    && SameColor(Crit32, other.Crit32);
            }

            private static bool SameColor(Color32 a, Color32 b)
                => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
        }

        private sealed class TerminalImageSlot
        {
            public Image Image;
            public Sprite OrigSprite;
            public Color OrigColor;
            public bool IsGreenTinted;
            public bool HasGreenPixels;
        }

        private sealed class TerminalTextSlot
        {
            public Component Component;
            public Color OrigColor;
        }

        private sealed class ViewBaseline
        {
            public Color OrigNormalTextColor;
            public Color OrigCritTextColor;
            public Sprite[] OrigMoodIcons;
            public Sprite OrigFracturedSprite;
            public Sprite OrigDislocatedSprite;
            public Sprite OrigModeHealth;
            public Sprite OrigModeArmor;
            public Sprite OrigHeartNormal;
            public Sprite OrigHeartStopped;
            public readonly List<TerminalImageSlot> TerminalImages = new List<TerminalImageSlot>();
            public readonly List<TerminalTextSlot> TerminalTexts = new List<TerminalTextSlot>();
            public Component EcgComponent;
            public RawImage EcgRawImage;
            public Color OrigEcgRawColor;
            public bool EcgUsesRawImageTint;

            public ResolvedPanelPalette LastAppliedPalette;
            public bool HasAppliedPalette;
            public string ExpectedSpeciesLabel;
            public bool AppliedCustomSpeciesLabel;
            public readonly List<Sprite> OwnedSprites = new List<Sprite>();
            public readonly List<Texture2D> OwnedTextures = new List<Texture2D>();
        }

        private static readonly Dictionary<int, ViewBaseline> _baselines
            = new Dictionary<int, ViewBaseline>();

        private static Color32[] _ecgTempBuffer;

        internal static void OnSceneChanged()
        {
            foreach (var kv in _baselines)
            {
                DestroyViewOwnedAssets(kv.Value);
            }
            _baselines.Clear();
            _ecgTempBuffer = null;
        }

        internal static void ClearCaches()
        {
            foreach (var kv in _baselines)
            {
                DestroyViewOwnedAssets(kv.Value);
                kv.Value.HasAppliedPalette = false;
                kv.Value.LastAppliedPalette = default;
            }
            _baselines.Clear();
        }

        internal static bool IsFeatureEnabled()
        {
            var cfg = SkinSync.Settings;
            return cfg == null || cfg.ReplaceWoundView.Value;
        }

        /// <summary>按优先级解析当前生效的医疗终端面板配色：游戏内全局自定义 > 皮肤 woundview.json > 原版绿。</summary>
        internal static ResolvedPanelPalette ResolvePanelPalette(WoundView view, Body body, string skinName)
        {
            Color defaultBg = DialogueConfigLoader.ParseHexColor(SkinSyncSettings.DefaultWoundPanelBgHex) ?? new Color(0.18f, 0.26f, 0.19f, 1f);
            Color defaultAccent = DialogueConfigLoader.ParseHexColor(SkinSyncSettings.DefaultWoundPanelAccentHex) ?? new Color(0.18f, 0.88f, 0.51f, 1f);
            Color defaultText = view != null ? view.normalTextColor : (DialogueConfigLoader.ParseHexColor(SkinSyncSettings.DefaultWoundPanelTextHex) ?? new Color(0.09f, 0.73f, 0.23f, 1f));
            Color defaultCrit = view != null ? view.critTextColor : (DialogueConfigLoader.ParseHexColor(SkinSyncSettings.DefaultWoundPanelCritHex) ?? new Color(1f, 0f, 0.03f, 1f));

            if (view != null && _baselines.TryGetValue(view.GetInstanceID(), out var b))
            {
                defaultText = b.OrigNormalTextColor;
                defaultCrit = b.OrigCritTextColor;
            }

            if (!IsFeatureEnabled()) return default;

            var cfg = SkinSync.Settings;
            if (cfg != null && cfg.WoundPanelColorEnabled.Value)
            {
                return new ResolvedPanelPalette
                {
                    Active = true,
                    BgColor = DialogueConfigLoader.ParseHexColor(cfg.WoundPanelBgColor.Value) ?? defaultBg,
                    AccentColor = DialogueConfigLoader.ParseHexColor(cfg.WoundPanelAccentColor.Value) ?? defaultAccent,
                    TextColor = DialogueConfigLoader.ParseHexColor(cfg.WoundPanelTextColor.Value) ?? defaultText,
                    CritTextColor = DialogueConfigLoader.ParseHexColor(cfg.WoundPanelCritTextColor.Value) ?? defaultCrit,
                };
            }

            if (!string.IsNullOrEmpty(skinName))
            {
                int charType = body != null ? Mathf.Clamp(body.charType, 0, 2) : 0;
                var wvCfg = WoundViewConfigLoader.Load(skinName);
                var theme = WoundViewConfigLoader.Resolve(wvCfg, charType, Locale.currentLangName);
                if (theme != null && theme.HasPanelColors)
                {
                    return new ResolvedPanelPalette
                    {
                        Active = true,
                        BgColor = theme.PanelBgColor ?? defaultBg,
                        AccentColor = theme.PanelAccentColor ?? defaultAccent,
                        TextColor = theme.PanelTextColor ?? defaultText,
                        CritTextColor = theme.PanelCritTextColor ?? defaultCrit,
                    };
                }
            }

            return default;
        }

        /// <summary>在 WoundView 刷新或配置变动时应用/还原终端面板配色、面板文字色与物种标题。</summary>
        internal static void ApplyPanelMeta(WoundView view, Body body, string skinName)
        {
            if (view == null) return;
            var b = EnsureBaseline(view);
            int charType = body != null ? Mathf.Clamp(body.charType, 0, 2) : 0;

            var palette = ResolvePanelPalette(view, body, skinName);
            ApplyTerminalPalette(view, b, palette);

            string desiredSpecies = null;
            if (IsFeatureEnabled() && !string.IsNullOrEmpty(skinName))
            {
                var wvCfg = WoundViewConfigLoader.Load(skinName);
                var theme = WoundViewConfigLoader.Resolve(wvCfg, charType, Locale.currentLangName);
                if (theme != null && !string.IsNullOrEmpty(theme.SpeciesLabel))
                {
                    desiredSpecies = theme.SpeciesLabel;
                }
            }

            if (!string.IsNullOrEmpty(desiredSpecies))
            {
                b.ExpectedSpeciesLabel = desiredSpecies;
                TrySetTmpText(SpeciesTextField?.GetValue(view), desiredSpecies);
                b.AppliedCustomSpeciesLabel = true;
            }
            else if (b.AppliedCustomSpeciesLabel)
            {
                b.ExpectedSpeciesLabel = null;
                TrySetTmpText(SpeciesTextField?.GetValue(view), GetVanillaSpeciesLabel(charType));
                b.AppliedCustomSpeciesLabel = false;
            }
        }

        /// <summary>O(1) 纠偏：防止 Together 打开医疗面板时将 speciesText 重置回原版物种名，并同步刷新心电图波形色。</summary>
        internal static void MaintainPerFrame(WoundView view, Body body, string skinName)
        {
            if (view == null) return;
            if (!_baselines.TryGetValue(view.GetInstanceID(), out var b)) return;

            if (b.AppliedCustomSpeciesLabel && !string.IsNullOrEmpty(b.ExpectedSpeciesLabel))
            {
                object spTmp = SpeciesTextField?.GetValue(view);
                string cur = TryGetTmpText(spTmp);
                if (!string.Equals(cur, b.ExpectedSpeciesLabel, StringComparison.Ordinal))
                {
                    TrySetTmpText(spTmp, b.ExpectedSpeciesLabel);
                }
            }

            if (b.LastAppliedPalette.Active)
            {
                UpdateEcgAccent(b, b.LastAppliedPalette.Accent32);
            }
        }

        /// <summary>仅为显式放入彩色自定义身体贴图的用户保留白色基底与受伤叠红，不对原版或自动生成的纯白身体图改色。</summary>
        internal static void ApplyColoredMusclePreservation(
            WoundView view,
            string skinName,
            Image[] muscles,
            HashSet<Sprite> coloredSprites)
        {
            if (view == null || view.limbImages == null || view.body == null || view.body.limbs == null) return;
            if (!IsFeatureEnabled() || string.IsNullOrEmpty(skinName)) return;
            if (coloredSprites == null || coloredSprites.Count == 0) return;

            bool tintDamage = true;
            var cfg = WoundViewConfigLoader.Load(skinName);
            if (cfg != null)
            {
                int charType = Mathf.Clamp(view.body.charType, 0, 2);
                var theme = WoundViewConfigLoader.Resolve(cfg, charType, Locale.currentLangName);
                if (theme != null) tintDamage = theme.ColoredMuscleDamageTint;
            }

            if (view.armorMode) return;

            Limb[] limbs = view.body.limbs;
            int count = Mathf.Min(view.limbImages.Length, limbs.Length);
            for (int i = 0; i < count; i++)
            {
                Image outer = view.limbImages[i];
                Limb limb = limbs[i];
                if (outer == null || limb == null) continue;

                Image middle = muscles != null && i < muscles.Length ? muscles[i] : null;
                if (middle == null && outer.transform.childCount > 0)
                {
                    middle = outer.transform.GetChild(0).GetComponent<Image>();
                    if (muscles != null && i < muscles.Length) muscles[i] = middle;
                }
                if (middle == null || middle.sprite == null || !coloredSprites.Contains(middle.sprite)) continue;

                bool isCriticalFlash = WorldGeneration.unchipped
                    ? limb.pain > 80f
                    : limb.muscleHealth < 10f;
                if (isCriticalFlash) continue;

                float alpha = middle.color.a;
                float damageFrac = WorldGeneration.unchipped ? 0f : Mathf.Clamp01(1f - limb.muscleHealth * 0.01f);
                if (!tintDamage || damageFrac <= 0.001f)
                {
                    middle.color = new Color(1f, 1f, 1f, alpha);
                }
                else
                {
                    Color tinted = Color.Lerp(Color.white, Color.red, damageFrac * 0.7f);
                    middle.color = new Color(tinted.r, tinted.g, tinted.b, alpha);
                }
            }
        }

        private static void ApplyTerminalPalette(WoundView view, ViewBaseline b, ResolvedPanelPalette palette)
        {
            if (b.HasAppliedPalette && b.LastAppliedPalette.Equals(palette))
            {
                // 若只是保持开启状态，确保静态文字颜色同步即可
                if (palette.Active)
                {
                    view.normalTextColor = palette.TextColor;
                    view.critTextColor = palette.CritTextColor;
                }
                return;
            }

            // 先全部还原至原版基线，再销毁上一组动态贴图，避免 UI 悬空引用已释放材质
            RestoreTerminalBaseline(view, b);
            DestroyViewOwnedAssets(b);

            b.LastAppliedPalette = palette;
            b.HasAppliedPalette = true;
            if (!palette.Active) return;

            Color32 bg32 = palette.Bg32;
            Color32 accent32 = palette.Accent32;
            var recoloredByOrigId = new Dictionary<int, Sprite>(32);

            // 1. 重着色终端面板与进度条/图标贴图
            for (int i = 0; i < b.TerminalImages.Count; i++)
            {
                var slot = b.TerminalImages[i];
                if (slot.Image == null) continue;

                if (slot.HasGreenPixels && slot.OrigSprite != null)
                {
                    Sprite recolored = GetOrBuildRecoloredSprite(slot.OrigSprite, bg32, accent32, recoloredByOrigId, b);
                    if (recolored != null) slot.Image.sprite = recolored;
                }
                if (slot.IsGreenTinted)
                {
                    slot.Image.color = new Color(palette.AccentColor.r, palette.AccentColor.g, palette.AccentColor.b, slot.OrigColor.a);
                }
            }

            // 2. 重着色 WoundView 每帧动态切换的图标池（情绪、骨折/脱臼、模式切换、心率图标）
            if (b.OrigMoodIcons != null && view.moodIcons != null)
            {
                int n = Mathf.Min(b.OrigMoodIcons.Length, view.moodIcons.Length);
                for (int i = 0; i < n; i++)
                {
                    if (b.OrigMoodIcons[i] == null) continue;
                    Sprite rc = GetOrBuildRecoloredSprite(b.OrigMoodIcons[i], bg32, accent32, recoloredByOrigId, b);
                    if (rc != null) view.moodIcons[i] = rc;
                }
            }
            if (b.OrigFracturedSprite != null)
            {
                Sprite rc = GetOrBuildRecoloredSprite(b.OrigFracturedSprite, bg32, accent32, recoloredByOrigId, b);
                if (rc != null) view.limbFracturedSprite = rc;
            }
            if (b.OrigDislocatedSprite != null)
            {
                Sprite rc = GetOrBuildRecoloredSprite(b.OrigDislocatedSprite, bg32, accent32, recoloredByOrigId, b);
                if (rc != null) view.limbDislocatedSprite = rc;
            }
            if (b.OrigModeHealth != null)
            {
                Sprite rc = GetOrBuildRecoloredSprite(b.OrigModeHealth, bg32, accent32, recoloredByOrigId, b);
                if (rc != null) view.modeToggleHealth = rc;
            }
            if (b.OrigModeArmor != null)
            {
                Sprite rc = GetOrBuildRecoloredSprite(b.OrigModeArmor, bg32, accent32, recoloredByOrigId, b);
                if (rc != null) view.modeToggleArmor = rc;
            }
            if (b.OrigHeartNormal != null)
            {
                Sprite rc = GetOrBuildRecoloredSprite(b.OrigHeartNormal, bg32, accent32, recoloredByOrigId, b);
                if (rc != null) view.heartNormal = rc;
            }
            if (b.OrigHeartStopped != null)
            {
                Sprite rc = GetOrBuildRecoloredSprite(b.OrigHeartStopped, bg32, accent32, recoloredByOrigId, b);
                if (rc != null) view.heartStopped = rc;
            }

            // 3. 重着色所有终端文字及闪烁主色/危急色
            view.normalTextColor = palette.TextColor;
            view.critTextColor = palette.CritTextColor;
            for (int i = 0; i < b.TerminalTexts.Count; i++)
            {
                var slot = b.TerminalTexts[i];
                if (slot.Component == null) continue;
                Color target = new Color(palette.TextColor.r, palette.TextColor.g, palette.TextColor.b, slot.OrigColor.a);
                TrySetTmpColor(slot.Component, target);
            }

            // 4. 同步心电图波形色
            UpdateEcgAccent(b, accent32);
        }

        private static void RestoreTerminalBaseline(WoundView view, ViewBaseline b)
        {
            if (view == null || b == null) return;
            view.normalTextColor = b.OrigNormalTextColor;
            view.critTextColor = b.OrigCritTextColor;

            for (int i = 0; i < b.TerminalImages.Count; i++)
            {
                var slot = b.TerminalImages[i];
                if (slot.Image == null) continue;
                if (slot.HasGreenPixels && slot.OrigSprite != null) slot.Image.sprite = slot.OrigSprite;
                if (slot.IsGreenTinted) slot.Image.color = slot.OrigColor;
            }

            if (b.OrigMoodIcons != null && view.moodIcons != null)
            {
                int n = Mathf.Min(b.OrigMoodIcons.Length, view.moodIcons.Length);
                for (int i = 0; i < n; i++) view.moodIcons[i] = b.OrigMoodIcons[i];
            }
            if (b.OrigFracturedSprite != null) view.limbFracturedSprite = b.OrigFracturedSprite;
            if (b.OrigDislocatedSprite != null) view.limbDislocatedSprite = b.OrigDislocatedSprite;
            if (b.OrigModeHealth != null) view.modeToggleHealth = b.OrigModeHealth;
            if (b.OrigModeArmor != null) view.modeToggleArmor = b.OrigModeArmor;
            if (b.OrigHeartNormal != null) view.heartNormal = b.OrigHeartNormal;
            if (b.OrigHeartStopped != null) view.heartStopped = b.OrigHeartStopped;

            for (int i = 0; i < b.TerminalTexts.Count; i++)
            {
                var slot = b.TerminalTexts[i];
                if (slot.Component != null) TrySetTmpColor(slot.Component, slot.OrigColor);
            }

            if (b.EcgRawImage != null)
            {
                b.EcgRawImage.color = b.OrigEcgRawColor;
            }
        }

        private static void UpdateEcgAccent(ViewBaseline b, Color32 accent32)
        {
            if (b == null || b.EcgComponent == null) return;
            if (b.EcgUsesRawImageTint && b.EcgRawImage != null)
            {
                b.EcgRawImage.color = new Color(accent32.r / 255f, accent32.g / 255f, accent32.b / 255f, b.OrigEcgRawColor.a);
                return;
            }

            if (EcgTexField == null || EcgBufferField == null) return;
            try
            {
                var tex = EcgTexField.GetValue(b.EcgComponent) as Texture2D;
                var buf = EcgBufferField.GetValue(b.EcgComponent) as Color32[];
                if (tex == null || buf == null || buf.Length == 0) return;

                if (_ecgTempBuffer == null || _ecgTempBuffer.Length != buf.Length)
                {
                    _ecgTempBuffer = new Color32[buf.Length];
                }

                bool anyChanged = false;
                for (int i = 0; i < buf.Length; i++)
                {
                    Color32 p = buf[i];
                    if (p.a > 10 && p.g > p.r + 12 && p.g > p.b + 8)
                    {
                        float k = Mathf.Clamp(p.g / 224f, 0.25f, 1.15f);
                        _ecgTempBuffer[i] = new Color32(
                            ClampByte(accent32.r * k),
                            ClampByte(accent32.g * k),
                            ClampByte(accent32.b * k),
                            p.a);
                        anyChanged = true;
                    }
                    else
                    {
                        _ecgTempBuffer[i] = p;
                    }
                }
                if (anyChanged)
                {
                    tex.SetPixels32(_ecgTempBuffer);
                    tex.Apply(false, false);
                }
            }
            catch { }
        }

        private static Sprite GetOrBuildRecoloredSprite(
            Sprite orig,
            Color32 bg32,
            Color32 accent32,
            Dictionary<int, Sprite> cache,
            ViewBaseline owner)
        {
            if (orig == null || orig.texture == null) return null;
            int id = orig.GetInstanceID();
            if (cache.TryGetValue(id, out var hit)) return hit;

            Texture2D readable = SkinPaletteExtractor.CopyTextureReadable(orig.texture);
            if (readable == null) return null;

            try
            {
                int w = readable.width;
                int h = readable.height;
                Color32[] px = readable.GetPixels32();
                bool modified = RemapTerminalGreenPixels(px, bg32, accent32);
                if (!modified)
                {
                    cache[id] = orig;
                    return orig;
                }

                Sprite sp = SkinPaletteExtractor.CloneSpriteWithPixels(
                    orig, px, w, h, orig.texture.filterMode, out Texture2D ownedTex);
                if (sp != null)
                {
                    if (ownedTex != null) owner.OwnedTextures.Add(ownedTex);
                    owner.OwnedSprites.Add(sp);
                    cache[id] = sp;
                    return sp;
                }
                return orig;
            }
            finally
            {
                UnityEngine.Object.Destroy(readable);
            }
        }

        private static ViewBaseline EnsureBaseline(WoundView view)
        {
            int id = view.GetInstanceID();
            if (_baselines.TryGetValue(id, out var existing)) return existing;

            var b = new ViewBaseline
            {
                OrigNormalTextColor = view.normalTextColor,
                OrigCritTextColor = view.critTextColor,
                OrigMoodIcons = view.moodIcons != null ? (Sprite[])view.moodIcons.Clone() : null,
                OrigFracturedSprite = view.limbFracturedSprite,
                OrigDislocatedSprite = view.limbDislocatedSprite,
                OrigModeHealth = view.modeToggleHealth,
                OrigModeArmor = view.modeToggleArmor,
                OrigHeartNormal = view.heartNormal,
                OrigHeartStopped = view.heartStopped,
            };

            var greenSpriteProbeCache = new Dictionary<int, bool>(32);
            foreach (Image img in view.GetComponentsInChildren<Image>(true))
            {
                if (img == null || IsExcludedFromTerminalRecolor(view, img)) continue;

                bool greenTint = IsGreenColor(img.color);
                bool hasGreenPx = false;
                if (img.sprite != null)
                {
                    int spId = img.sprite.GetInstanceID();
                    if (!greenSpriteProbeCache.TryGetValue(spId, out hasGreenPx))
                    {
                        hasGreenPx = SpriteContainsTerminalGreen(img.sprite);
                        greenSpriteProbeCache[spId] = hasGreenPx;
                    }
                }

                if (hasGreenPx || greenTint)
                {
                    b.TerminalImages.Add(new TerminalImageSlot
                    {
                        Image = img,
                        OrigSprite = img.sprite,
                        OrigColor = img.color,
                        HasGreenPixels = hasGreenPx,
                        IsGreenTinted = greenTint,
                    });
                }
            }

            foreach (Component comp in view.GetComponentsInChildren<Component>(true))
            {
                if (comp == null) continue;
                string fullName = comp.GetType().FullName ?? "";
                if (fullName.StartsWith("TMPro.TextMesh", StringComparison.Ordinal))
                {
                    if (IsExcludedTextFromTerminalRecolor(view, comp.transform)) continue;
                    Color origCol = TryGetTmpColor(comp);
                    if (IsGreenColor(origCol))
                    {
                        b.TerminalTexts.Add(new TerminalTextSlot
                        {
                            Component = comp,
                            OrigColor = origCol,
                        });
                    }
                }
                else if (EcgType != null && comp.GetType() == EcgType && b.EcgComponent == null)
                {
                    b.EcgComponent = comp;
                    b.EcgRawImage = EcgImgField?.GetValue(comp) as RawImage ?? comp.GetComponent<RawImage>();
                    if (b.EcgRawImage != null)
                    {
                        b.OrigEcgRawColor = b.EcgRawImage.color;
                        b.EcgUsesRawImageTint = IsGreenColor(b.OrigEcgRawColor);
                    }
                }
            }

            _baselines[id] = b;
            return b;
        }
    }
}
