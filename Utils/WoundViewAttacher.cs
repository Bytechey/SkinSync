using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace SkinSyncMod
{
    /// <summary>按被观察角色当前生效皮肤替换 WoundView 伤势面板贴图，维护原版尺寸比例与彩色肌肉层显示。</summary>
    internal static partial class WoundViewAttacher
    {
        private const float PIXELS_PER_UNIT = 8f;

        private sealed class WoundSkinData
        {
            public readonly Dictionary<string, Sprite> Sprites
                = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, Sprite>[] SpeciesSprites =
            {
                new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase),
            };
            public readonly List<Sprite> OwnedSprites = new List<Sprite>();
            public readonly HashSet<Sprite> ColoredSprites = new HashSet<Sprite>();
            public Dictionary<string, Vector2Int> BaseSizes;
        }

        private struct ViewAppliedKey : IEquatable<ViewAppliedKey>
        {
            public int BodyId;
            public int CharType;
            public int SkinVersion;
            public string SkinName;
            public bool AutoGenBody;
            public Sprite ExpectedHeadOuter;
            public Sprite ExpectedHeadInner;

            public bool Equals(ViewAppliedKey other)
                => BodyId == other.BodyId
                && CharType == other.CharType
                && SkinVersion == other.SkinVersion
                && AutoGenBody == other.AutoGenBody
                && string.Equals(SkinName, other.SkinName, StringComparison.Ordinal);
        }

        private static readonly string[] HeadOuterNames = { "headoutline", "milkheadouter", "headOuterDune" };
        private static readonly string[] HeadInnerNames = { "headMiddle", "milkheadmiddle", "headMiddleDune" };

        private static readonly HashSet<string> KnownWoundSpriteNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "abdomenMiddle", "abdomenOutline",
            "armMiddle", "armOutline",
            "crusMiddle", "crusOutline",
            "disfiguredExpWound", "eyeGoneExpWound",
            "footMiddle", "footOutline",
            "forearmMiddle", "forearmOutline",
            "handMiddle", "handOutline",
            "headMiddle", "headMiddleDune", "headOuterDune", "headoutline",
            "milkheadmiddle", "milkheadouter",
            "thighMiddle", "thighOutline",
            "thoraxMiddle", "thoraxOutline",
        };

        private static readonly Dictionary<string, WoundSkinData> _skinCache
            = new Dictionary<string, WoundSkinData>(StringComparer.Ordinal);
        private static readonly HashSet<string> _emptySkins
            = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<Sprite> _customSprites
            = new HashSet<Sprite>();

        private const int ImagePruneThreshold = 256;

        private static readonly HashSet<WoundView> _activeViews = new HashSet<WoundView>();
        private static readonly List<WoundView> _viewSnapshot = new List<WoundView>(8);
        private static readonly List<WoundView> _deadViews = new List<WoundView>(4);
        private static readonly Dictionary<int, Image[]> _muscleImagesByView = new Dictionary<int, Image[]>();

        private static readonly Dictionary<int, Image> _trackedImages = new Dictionary<int, Image>();
        private static readonly List<int> _deadImageIds = new List<int>();
        private static readonly Dictionary<int, Sprite> _origImageSprites = new Dictionary<int, Sprite>();
        private static readonly Dictionary<int, Vector2> _stockImageSizes = new Dictionary<int, Vector2>();
        private static readonly Dictionary<int, Sprite> _origSrSprites = new Dictionary<int, Sprite>();
        private static readonly Dictionary<int, ViewAppliedKey> _lastAppliedByView = new Dictionary<int, ViewAppliedKey>();

        internal static void OnSceneChanged()
        {
            _activeViews.Clear();
            _viewSnapshot.Clear();
            _deadViews.Clear();
            _muscleImagesByView.Clear();
            _trackedImages.Clear();
            _deadImageIds.Clear();
            _origImageSprites.Clear();
            _stockImageSizes.Clear();
            _origSrSprites.Clear();
            _lastAppliedByView.Clear();
            SkinAutoArtGenerator.ClearWoundBodyCache(_customSprites);
            WoundViewThemeApplier.OnSceneChanged();
        }

        private static void RegisterActiveView(WoundView view)
        {
            if (view != null && view.gameObject.scene.IsValid())
            {
                _activeViews.Add(view);
            }
        }

        private static List<WoundView> CollectActiveViews()
        {
            _viewSnapshot.Clear();
            if (_activeViews.Count > 0)
            {
                _deadViews.Clear();
                foreach (WoundView v in _activeViews)
                {
                    if (v == null || !v.gameObject.scene.IsValid())
                    {
                        _deadViews.Add(v);
                        continue;
                    }
                    _viewSnapshot.Add(v);
                }
                for (int i = 0; i < _deadViews.Count; i++)
                {
                    WoundView dead = _deadViews[i];
                    _activeViews.Remove(dead);
                    if (!ReferenceEquals(dead, null))
                    {
                        int deadId = dead.GetInstanceID();
                        _muscleImagesByView.Remove(deadId);
                        _lastAppliedByView.Remove(deadId);
                    }
                }
                _deadViews.Clear();
            }

            if (_viewSnapshot.Count == 0)
            {
                foreach (WoundView v in Resources.FindObjectsOfTypeAll<WoundView>())
                {
                    if (v == null || !v.gameObject.scene.IsValid()) continue;
                    _activeViews.Add(v);
                    _viewSnapshot.Add(v);
                }
            }
            return _viewSnapshot;
        }

        private static Image[] GetMuscleImages(WoundView view)
        {
            if (view == null || view.limbImages == null) return null;
            int viewId = view.GetInstanceID();
            int count = view.limbImages.Length;
            if (_muscleImagesByView.TryGetValue(viewId, out Image[] cached) && cached != null && cached.Length == count)
            {
                return cached;
            }

            var arr = new Image[count];
            for (int i = 0; i < count; i++)
            {
                Image outer = view.limbImages[i];
                if (outer != null && outer.transform.childCount > 0)
                {
                    arr[i] = outer.transform.GetChild(0).GetComponent<Image>();
                }
            }
            _muscleImagesByView[viewId] = arr;
            return arr;
        }

        /// <summary>伤势面板切换目标或重置物种头图后强制重涂自定义贴图并维持彩色肌肉层显示。</summary>
        internal static void OnTargetApplied(WoundView view, Body body)
        {
            if (view == null) return;
            RegisterActiveView(view);
            _lastAppliedByView.Remove(view.GetInstanceID());
            Apply(view, body != null ? body : view.body);
            ApplyCustomMuscleColors(view);
        }

        /// <summary>刷新场景中所有打开或已实例化的伤势面板。</summary>
        internal static void RefreshAll()
        {
            _lastAppliedByView.Clear();
            List<WoundView> views = CollectActiveViews();
            for (int i = 0; i < views.Count; i++)
            {
                WoundView view = views[i];
                if (view != null) Apply(view, view.body);
            }
        }

        /// <summary>当指定躯体的皮肤或原版开关变化时同步刷新正在观察它的伤势面板。</summary>
        internal static void RefreshForBody(Body body)
        {
            if (body == null) return;
            List<WoundView> views = CollectActiveViews();
            for (int i = 0; i < views.Count; i++)
            {
                WoundView view = views[i];
                if (view == null || view.body != body) continue;
                _lastAppliedByView.Remove(view.GetInstanceID());
                Apply(view, body);
            }
        }

        /// <summary>清理单个皮肤的伤势面板贴图与配色缓存并安全释放纹理。</summary>
        internal static void Invalidate(string skinID)
        {
            if (string.IsNullOrEmpty(skinID)) return;
            WoundViewConfigLoader.Invalidate(skinID);
            SkinPaletteExtractor.Invalidate(skinID);
            _emptySkins.Remove(skinID);
            if (_skinCache.TryGetValue(skinID, out WoundSkinData retired))
            {
                RestoreViewsUsing(retired);
                _skinCache.Remove(skinID);
                DestroyData(retired);
            }
            RestoreViewsBeforeAutoBodyClear();
            SkinAutoArtGenerator.InvalidateWoundBody(skinID, _customSprites);
            _lastAppliedByView.Clear();
        }

        /// <summary>清空全部伤势面板贴图与配色缓存并先将面板还原至原版基线。</summary>
        internal static void ClearCaches()
        {
            WoundViewConfigLoader.Invalidate(null);
            SkinPaletteExtractor.Invalidate(null);
            List<WoundView> views = CollectActiveViews();
            for (int i = 0; i < views.Count; i++)
            {
                WoundView view = views[i];
                if (view != null)
                {
                    ApplyWithData(view, view.body, null, null, false, out _, out _);
                    WoundViewThemeApplier.ApplyPanelMeta(view, view.body, null);
                }
            }

            foreach (var kv in _skinCache)
            {
                DestroyData(kv.Value);
            }
            _skinCache.Clear();
            _emptySkins.Clear();
            SkinAutoArtGenerator.ClearWoundBodyCache(_customSprites);
            WoundViewThemeApplier.ClearCaches();
            _customSprites.Clear();
            _lastAppliedByView.Clear();
        }

        private static void RestoreViewsBeforeAutoBodyClear()
        {
            List<WoundView> views = CollectActiveViews();
            for (int i = 0; i < views.Count; i++)
            {
                if (views[i] != null) ApplyWithData(views[i], views[i].body, null, null, false, out _, out _);
            }
        }

        /// <summary>查询指定皮肤是否配置了自定义医疗面板身体图或配色文件。</summary>
        internal static void DescribeSkinAssets(string skinID, out int spriteCount, out bool hasTheme)
        {
            spriteCount = 0;
            hasTheme = false;
            if (string.IsNullOrEmpty(skinID)) return;
            var data = GetOrLoad(skinID);
            if (data != null) spriteCount = data.OwnedSprites.Count;
            hasTheme = WoundViewConfigLoader.Load(skinID) != null;
        }

        /// <summary>对指定 WoundView 实例应用或还原自定义伤势贴图与配色元数据。</summary>
        internal static void Apply(WoundView view, Body bodyOverride = null)
        {
            if (view == null) return;
            RegisterActiveView(view);
            Body body = bodyOverride != null ? bodyOverride : view.body;
            int skinVersion = SkinApplier.SkinStateVersion;
            bool enabled = WoundViewThemeApplier.IsFeatureEnabled();
            bool autoBody = enabled && SkinSync.Settings != null && SkinSync.Settings.AutoGenerateWoundViewBody.Value;
            string skinName = enabled ? SkinApplier.GetActiveSkinForBody(body) : null;
            WoundSkinData data = string.IsNullOrEmpty(skinName) ? null : GetOrLoad(skinName);
            ApplyWithData(view, body, data, skinName, autoBody, out Sprite expHeadOut, out Sprite expHeadIn);
            WoundViewThemeApplier.ApplyPanelMeta(view, body, skinName);

            _lastAppliedByView[view.GetInstanceID()] = new ViewAppliedKey
            {
                BodyId = body != null ? body.GetInstanceID() : 0,
                CharType = body != null ? body.charType : 0,
                SkinVersion = skinVersion,
                SkinName = skinName ?? string.Empty,
                AutoGenBody = autoBody,
                ExpectedHeadOuter = expHeadOut,
                ExpectedHeadInner = expHeadIn,
            };
        }

        /// <summary>在 WoundView.UpdateView 后监测目标变更与 Together 覆写漂移，维持头部剪影、物种名、心电图色与彩色自定义肌肉层。</summary>
        internal static void OnUpdateView(WoundView view)
        {
            if (view == null) return;
            RegisterActiveView(view);
            Body body = view.body;
            int bodyId = body != null ? body.GetInstanceID() : 0;
            int charType = body != null ? body.charType : 0;
            int skinVersion = SkinApplier.SkinStateVersion;
            bool autoBody = WoundViewThemeApplier.IsFeatureEnabled()
                && SkinSync.Settings != null && SkinSync.Settings.AutoGenerateWoundViewBody.Value;
            int viewId = view.GetInstanceID();

            if (_lastAppliedByView.TryGetValue(viewId, out ViewAppliedKey prevKey)
                && prevKey.BodyId == bodyId
                && prevKey.CharType == charType
                && prevKey.SkinVersion == skinVersion
                && prevKey.AutoGenBody == autoBody)
            {
                // O(1) 检测 Together 打开面板时将 limbImages[0]（头部）重置回原版 headCharSprites 的情况
                if (HasHeadSpriteDrifted(view, prevKey))
                {
                    Apply(view, body);
                }
                else
                {
                    WoundViewThemeApplier.MaintainPerFrame(view, body, prevKey.SkinName);
                }
                ApplyCustomMuscleColors(view);
                return;
            }

            string skinName = WoundViewThemeApplier.IsFeatureEnabled() ? SkinApplier.GetActiveSkinForBody(body) : null;
            if (!_lastAppliedByView.TryGetValue(viewId, out prevKey)
                || prevKey.BodyId != bodyId
                || prevKey.CharType != charType
                || prevKey.AutoGenBody != autoBody
                || !string.Equals(prevKey.SkinName, skinName ?? string.Empty, StringComparison.Ordinal))
            {
                Apply(view, body);
            }
            else
            {
                prevKey.SkinVersion = skinVersion;
                _lastAppliedByView[viewId] = prevKey;
                if (HasHeadSpriteDrifted(view, prevKey)) Apply(view, body);
                else WoundViewThemeApplier.MaintainPerFrame(view, body, prevKey.SkinName);
            }

            ApplyCustomMuscleColors(view);
        }

        private static bool HasHeadSpriteDrifted(WoundView view, ViewAppliedKey key)
        {
            if (key.ExpectedHeadOuter == null && key.ExpectedHeadInner == null) return false;
            if (view.limbImages == null || view.limbImages.Length == 0) return false;
            Image headOuter = view.limbImages[0];
            if (headOuter == null) return false;
            if (key.ExpectedHeadOuter != null && headOuter.sprite != key.ExpectedHeadOuter) return true;
            if (key.ExpectedHeadInner != null && headOuter.transform.childCount > 0)
            {
                Image headInner = headOuter.transform.GetChild(0).GetComponent<Image>();
                if (headInner != null && headInner.sprite != key.ExpectedHeadInner) return true;
            }
            return false;
        }

        private static void ApplyCustomMuscleColors(WoundView view)
        {
            if (view == null || view.limbImages == null) return;
            if (!WoundViewThemeApplier.IsFeatureEnabled()) return;
            string skinName = _lastAppliedByView.TryGetValue(view.GetInstanceID(), out ViewAppliedKey applied)
                ? applied.SkinName
                : SkinApplier.GetActiveSkinForBody(view.body);
            if (string.IsNullOrEmpty(skinName)) return;

            WoundSkinData data = GetOrLoad(skinName);
            if (data != null && data.ColoredSprites.Count > 0)
            {
                WoundViewThemeApplier.ApplyColoredMusclePreservation(view, skinName, GetMuscleImages(view), data.ColoredSprites);
            }
        }

        /// <summary>替换动态挂载到肢体框上的伤口贴片并按原图比例缩放。</summary>
        internal static void ApplyDynamicLimbImage(WoundView view, Image added, Body limbBody = null)
        {
            if (view == null || added == null || added.sprite == null || !WoundViewThemeApplier.IsFeatureEnabled()) return;
            RegisterActiveView(view);
            PruneDeadImagesIfNeeded();
            Body body = limbBody != null ? limbBody : view.body;
            string skinName = SkinApplier.GetActiveSkinForBody(body);
            if (string.IsNullOrEmpty(skinName)) return;
            WoundSkinData data = GetOrLoad(skinName);
            if (data == null) return;

            int charType = body != null ? Mathf.Clamp(body.charType, 0, 2) : 0;
            Sprite stock = added.sprite;
            int id = added.GetInstanceID();
            Vector2 stockSize = added.rectTransform.sizeDelta;
            _trackedImages[id] = added;
            _origImageSprites[id] = stock;
            _stockImageSizes[id] = stockSize;

            string side = ResolveSideForImage(view, added);
            if (TryResolveSprite(data, charType, stock.name, side, out Sprite custom))
            {
                added.sprite = custom;
                FitToStock(added, stockSize, stock, custom, data.BaseSizes);
            }
        }

        private static void ApplyWithData(
            WoundView view,
            Body body,
            WoundSkinData data,
            string skinName,
            bool allowAutoBody,
            out Sprite appliedHeadOuter,
            out Sprite appliedHeadInner)
        {
            appliedHeadOuter = null;
            appliedHeadInner = null;
            if (view == null) return;
            PruneDeadImagesIfNeeded();
            int charType = body != null ? Mathf.Clamp(body.charType, 0, 2) : 0;

            Image headOuter = view.limbImages != null && view.limbImages.Length > 0 ? view.limbImages[0] : null;
            Image headInner = headOuter != null && headOuter.transform.childCount > 0
                ? headOuter.transform.GetChild(0).GetComponent<Image>()
                : null;
            Image thoraxOuter = view.limbImages != null && view.limbImages.Length > 1 ? view.limbImages[1] : null;
            Image thoraxInner = thoraxOuter != null && thoraxOuter.transform.childCount > 0
                ? thoraxOuter.transform.GetChild(0).GetComponent<Image>()
                : null;

            TryGetStockHeadSprite(view, charType, false, out Sprite stockHeadOuter);
            TryGetStockHeadSprite(view, charType, true, out Sprite stockHeadInner);
            Sprite stockThoraxOuter = ResolveStockSpriteSnapshot(thoraxOuter);
            Sprite stockThoraxInner = ResolveStockSpriteSnapshot(thoraxInner);

            SkinAutoArtGenerator.GeneratedWoundBodySet autoSet = null;
            if (allowAutoBody && !string.IsNullOrEmpty(skinName))
            {
                autoSet = SkinAutoArtGenerator.GetOrBuildWoundBody(
                    skinName, charType, stockHeadOuter, stockHeadInner, stockThoraxOuter, stockThoraxInner, _customSprites);
            }

            foreach (Image img in view.GetComponentsInChildren<Image>(true))
            {
                if (img == null || img.sprite == null) continue;
                // 跳过终端面板重着色生成的 UI 精灵，避免误记为身体原版基线
                if (img.sprite.name != null && img.sprite.name.EndsWith("_SkinSync", StringComparison.Ordinal)) continue;
                int id = img.GetInstanceID();

                Sprite stockSprite;
                Vector2 stockSize;
                if (img == headOuter && stockHeadOuter != null)
                {
                    stockSprite = stockHeadOuter;
                    stockSize = ComputeNativeUiSize(img, stockSprite);
                    _trackedImages[id] = img;
                    _origImageSprites[id] = stockSprite;
                    _stockImageSizes[id] = stockSize;
                }
                else if (img == headInner && stockHeadInner != null)
                {
                    stockSprite = stockHeadInner;
                    stockSize = ComputeNativeUiSize(img, stockSprite);
                    _trackedImages[id] = img;
                    _origImageSprites[id] = stockSprite;
                    _stockImageSizes[id] = stockSize;
                }
                else
                {
                    if (!_customSprites.Contains(img.sprite))
                    {
                        _trackedImages[id] = img;
                        _origImageSprites[id] = img.sprite;
                        _stockImageSizes[id] = img.rectTransform.sizeDelta;
                    }
                    if (!_origImageSprites.TryGetValue(id, out stockSprite) || stockSprite == null) continue;
                    if (!_stockImageSizes.TryGetValue(id, out stockSize)) stockSize = img.rectTransform.sizeDelta;
                }

                string side = ResolveSideForImage(view, img);
                Sprite custom = null;
                bool useCustom = data != null && TryResolveSprite(data, charType, stockSprite.name, side, out custom);
                if (!useCustom && autoSet != null)
                {
                    useCustom = SkinAutoArtGenerator.TryResolveAutoWoundSprite(autoSet, stockSprite.name, out custom);
                }

                if (useCustom && custom != null)
                {
                    if (img.sprite != custom) img.sprite = custom;
                    FitToStock(img, stockSize, stockSprite, custom, data?.BaseSizes);
                    // 扩边后的胸廓翅膀外框开启像素级透明区点击穿透，确保头部与双臂点击热区不被透明留白拦截
                    if (img == thoraxOuter && custom.texture != null && custom.texture.isReadable)
                    {
                        img.alphaHitTestMinimumThreshold = 0.2f;
                    }
                    else if (img == thoraxOuter)
                    {
                        img.alphaHitTestMinimumThreshold = 0f;
                    }
                    if (img == headOuter) appliedHeadOuter = custom;
                    else if (img == headInner) appliedHeadInner = custom;
                }
                else if (_customSprites.Contains(img.sprite))
                {
                    img.sprite = stockSprite;
                    img.rectTransform.sizeDelta = stockSize;
                    if (img == thoraxOuter) img.alphaHitTestMinimumThreshold = 0f;
                }
            }

            foreach (SpriteRenderer sr in view.GetComponentsInChildren<SpriteRenderer>(true))
            {
                if (sr == null || sr.sprite == null) continue;
                int id = sr.GetInstanceID();
                if (!_customSprites.Contains(sr.sprite)) _origSrSprites[id] = sr.sprite;
                if (!_origSrSprites.TryGetValue(id, out Sprite stockSr) || stockSr == null) continue;

                if (data != null && TryResolveSprite(data, charType, stockSr.name, "", out Sprite customSr)) sr.sprite = customSr;
                else if (_customSprites.Contains(sr.sprite)) sr.sprite = stockSr;
            }
        }

        private static Sprite ResolveStockSpriteSnapshot(Image img)
        {
            if (img == null) return null;
            int id = img.GetInstanceID();
            if (_origImageSprites.TryGetValue(id, out Sprite stock) && stock != null) return stock;
            if (img.sprite != null && !_customSprites.Contains(img.sprite)) return img.sprite;
            return null;
        }

        private static Vector2 ComputeNativeUiSize(Image img, Sprite sp)
        {
            if (sp == null) return Vector2.zero;
            float ppu = sp.pixelsPerUnit > 0f ? sp.pixelsPerUnit : 100f;
            float refPpu = img != null && img.canvas != null && img.canvas.referencePixelsPerUnit > 0f
                ? img.canvas.referencePixelsPerUnit
                : 100f;
            return sp.rect.size * (refPpu / ppu);
        }

        private static void PruneDeadImagesIfNeeded()
        {
            if (_trackedImages.Count <= ImagePruneThreshold) return;
            _deadImageIds.Clear();
            foreach (var kv in _trackedImages)
            {
                if (kv.Value == null)
                {
                    _deadImageIds.Add(kv.Key);
                }
            }
            for (int i = 0; i < _deadImageIds.Count; i++)
            {
                int deadId = _deadImageIds[i];
                _trackedImages.Remove(deadId);
                _origImageSprites.Remove(deadId);
                _stockImageSizes.Remove(deadId);
            }
            _deadImageIds.Clear();
        }

        private static bool TryGetStockHeadSprite(WoundView view, int charType, bool inner, out Sprite sprite)
        {
            sprite = null;
            if (view.headCharSprites == null || view.headCharSprites.Length < 6) return false;
            int idx = Mathf.Clamp(charType, 0, 2) * 2 + (inner ? 1 : 0);
            sprite = view.headCharSprites[idx];
            return sprite != null;
        }

        private static string ResolveSideForImage(WoundView view, Image img)
        {
            if (view == null || img == null || view.limbImages == null) return "";
            for (int i = 0; i < view.limbImages.Length; i++)
            {
                Image outer = view.limbImages[i];
                if (outer == null) continue;
                if (img == outer || img.transform.IsChildOf(outer.transform))
                {
                    return WoundViewThemeApplier.DetectLimbSideSuffix(outer);
                }
            }
            return "";
        }

        private static bool TryResolveSprite(WoundSkinData data, int charType, string stockName, string sideSuffix, out Sprite sprite)
        {
            sprite = null;
            if (data == null || string.IsNullOrEmpty(stockName)) return false;

            var speciesDict = data.SpeciesSprites[Mathf.Clamp(charType, 0, 2)];
            if (!string.IsNullOrEmpty(sideSuffix))
            {
                string sided = stockName + sideSuffix;
                if (speciesDict.TryGetValue(sided, out sprite) && sprite != null) return true;
                if (data.Sprites.TryGetValue(sided, out sprite) && sprite != null) return true;
            }
            if (speciesDict.TryGetValue(stockName, out sprite) && sprite != null) return true;
            if (data.Sprites.TryGetValue(stockName, out sprite) && sprite != null) return true;

            if (MatchesAny(stockName, HeadOuterNames))
            {
                return TryLookupFallback(speciesDict, HeadOuterNames, stockName, out sprite)
                    || TryLookupFallback(data.Sprites, HeadOuterNames, stockName, out sprite);
            }
            if (MatchesAny(stockName, HeadInnerNames))
            {
                return TryLookupFallback(speciesDict, HeadInnerNames, stockName, out sprite)
                    || TryLookupFallback(data.Sprites, HeadInnerNames, stockName, out sprite);
            }
            return false;
        }

        private static bool MatchesAny(string name, string[] candidates)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                if (string.Equals(name, candidates[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static bool TryLookupFallback(Dictionary<string, Sprite> dict, string[] candidates, string skip, out Sprite sprite)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                if (string.Equals(candidates[i], skip, StringComparison.OrdinalIgnoreCase)) continue;
                if (dict.TryGetValue(candidates[i], out sprite) && sprite != null) return true;
            }
            sprite = null;
            return false;
        }

        private static void FitToStock(
            Image image,
            Vector2 stockBox,
            Sprite stock,
            Sprite custom,
            Dictionary<string, Vector2Int> baseSizes)
        {
            float logicalW = custom.rect.width;
            float logicalH = custom.rect.height;
            if (baseSizes != null && baseSizes.TryGetValue(custom.name, out Vector2Int bs) && bs.x > 0 && bs.y > 0)
            {
                logicalW = bs.x;
                logicalH = bs.y;
            }

            float stockW = stock != null ? stock.rect.width : 0f;
            float stockH = stock != null ? stock.rect.height : 0f;
            float scaleX = stockW > 0.5f ? logicalW / stockW : 1f;
            float scaleY = stockH > 0.5f ? logicalH / stockH : 1f;
            image.rectTransform.sizeDelta = new Vector2(stockBox.x * scaleX, stockBox.y * scaleY);
        }
    }
}
