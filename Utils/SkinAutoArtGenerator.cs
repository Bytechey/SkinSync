using System;
using System.Collections.Generic;
using UnityEngine;

namespace SkinSyncMod
{
    /// <summary>在皮肤未提供自定义贴图且启用自动生成时，通过皮肤真实部件组装生成主标题 3 帧眨眼立绘、选角 3 角色（含匹配白轮廓）与医疗面板纯白剪影。</summary>
    internal static partial class SkinAutoArtGenerator
    {
        private static readonly Dictionary<string, GeneratedWoundBodySet> _woundBodyCache
            = new Dictionary<string, GeneratedWoundBodySet>(StringComparer.Ordinal);
        private static readonly HashSet<string> _woundBodyEmpty
            = new HashSet<string>(StringComparer.Ordinal);

        internal sealed class GeneratedMenuSet
        {
            public Sprite Frame0;
            public Sprite Frame1;
            public Sprite Frame2;
            public Sprite Outline;
            public readonly List<Sprite> OwnedSprites = new List<Sprite>(4);
            public readonly List<Texture2D> OwnedTextures = new List<Texture2D>(4);
        }

        internal sealed class GeneratedSelectPair
        {
            public Sprite Inner;
            public Sprite Frame;
            public readonly List<Sprite> OwnedSprites = new List<Sprite>(2);
            public readonly List<Texture2D> OwnedTextures = new List<Texture2D>(2);
        }

        internal sealed class GeneratedWoundBodySet
        {
            public Sprite HeadOuter;
            public Sprite HeadInner;
            public Sprite ThoraxOuter;
            public Sprite ThoraxInner;
            public readonly List<Sprite> OwnedSprites = new List<Sprite>(4);
            public readonly List<Texture2D> OwnedTextures = new List<Texture2D>(4);

            internal void Destroy()
            {
                for (int i = 0; i < OwnedSprites.Count; i++)
                {
                    if (OwnedSprites[i] != null) UnityEngine.Object.Destroy(OwnedSprites[i]);
                }
                OwnedSprites.Clear();
                for (int i = 0; i < OwnedTextures.Count; i++)
                {
                    if (OwnedTextures[i] != null) UnityEngine.Object.Destroy(OwnedTextures[i]);
                }
                OwnedTextures.Clear();
                HeadOuter = null;
                HeadInner = null;
                ThoraxOuter = null;
                ThoraxInner = null;
            }
        }

        internal static GeneratedWoundBodySet GetOrBuildWoundBody(
            string skinId,
            int charType,
            Sprite stockHeadOuter,
            Sprite stockHeadInner,
            Sprite stockThoraxOuter,
            Sprite stockThoraxInner,
            HashSet<Sprite> managedRegistry)
        {
            if (string.IsNullOrEmpty(skinId)) return null;
            int ct = Mathf.Clamp(charType, 0, 2);
            string key = skinId + "|" + ct;
            if (_woundBodyCache.TryGetValue(key, out var cached)) return cached;
            if (_woundBodyEmpty.Contains(key)) return null;

            var built = GenerateWoundViewBodySprites(
                skinId, ct, stockHeadOuter, stockHeadInner, stockThoraxOuter, stockThoraxInner);
            if (built == null)
            {
                _woundBodyEmpty.Add(key);
                return null;
            }
            if (managedRegistry != null)
            {
                for (int i = 0; i < built.OwnedSprites.Count; i++)
                {
                    if (built.OwnedSprites[i] != null) managedRegistry.Add(built.OwnedSprites[i]);
                }
            }
            _woundBodyCache[key] = built;
            return built;
        }

        internal static bool TryResolveAutoWoundSprite(GeneratedWoundBodySet set, string stockName, out Sprite sprite)
        {
            sprite = null;
            if (set == null || string.IsNullOrEmpty(stockName)) return false;
            if (set.HeadOuter != null && (
                stockName.Equals("headoutline", StringComparison.OrdinalIgnoreCase)
                || stockName.Equals("milkheadouter", StringComparison.OrdinalIgnoreCase)
                || stockName.Equals("headOuterDune", StringComparison.OrdinalIgnoreCase)))
            {
                sprite = set.HeadOuter;
                return true;
            }
            if (set.HeadInner != null && (
                stockName.Equals("headMiddle", StringComparison.OrdinalIgnoreCase)
                || stockName.Equals("milkheadmiddle", StringComparison.OrdinalIgnoreCase)
                || stockName.Equals("headMiddleDune", StringComparison.OrdinalIgnoreCase)))
            {
                sprite = set.HeadInner;
                return true;
            }
            if (set.ThoraxOuter != null && stockName.Equals("thoraxOutline", StringComparison.OrdinalIgnoreCase))
            {
                sprite = set.ThoraxOuter;
                return true;
            }
            if (set.ThoraxInner != null && stockName.Equals("thoraxMiddle", StringComparison.OrdinalIgnoreCase))
            {
                sprite = set.ThoraxInner;
                return true;
            }
            return false;
        }

        internal static void InvalidateWoundBody(string skinId, HashSet<Sprite> managedRegistry)
        {
            if (string.IsNullOrEmpty(skinId))
            {
                ClearWoundBodyCache(managedRegistry);
                return;
            }
            string prefix = skinId + "|";
            var keys = new List<string>();
            foreach (var k in _woundBodyCache.Keys)
            {
                if (k.StartsWith(prefix, StringComparison.Ordinal)) keys.Add(k);
            }
            for (int i = 0; i < keys.Count; i++)
            {
                var set = _woundBodyCache[keys[i]];
                UnregisterAndDestroy(set, managedRegistry);
                _woundBodyCache.Remove(keys[i]);
            }
            _woundBodyEmpty.RemoveWhere(k => k.StartsWith(prefix, StringComparison.Ordinal));
        }

        internal static void ClearWoundBodyCache(HashSet<Sprite> managedRegistry)
        {
            foreach (var kv in _woundBodyCache)
            {
                UnregisterAndDestroy(kv.Value, managedRegistry);
            }
            _woundBodyCache.Clear();
            _woundBodyEmpty.Clear();
        }

        private static void UnregisterAndDestroy(GeneratedWoundBodySet set, HashSet<Sprite> managedRegistry)
        {
            if (set == null) return;
            if (managedRegistry != null)
            {
                for (int i = 0; i < set.OwnedSprites.Count; i++)
                {
                    if (set.OwnedSprites[i] != null) managedRegistry.Remove(set.OwnedSprites[i]);
                }
            }
            set.Destroy();
        }

        /// <summary>使用皮肤真实部件与皮肤自带的眼部贴图（睁/半闭/闭眼）按对应角色姿势组装主界面 3 帧眨眼立绘与白色描边层。</summary>
        internal static GeneratedMenuSet GenerateAssembledMenuSet(string skinId, int charType, SkinSyncSettings settings)
        {
            if (string.IsNullOrEmpty(skinId)) return null;
            int ct = Mathf.Clamp(charType, 0, 2);

            SkinCharacterAssembler.PoseKind pose = ct == 1
                ? SkinCharacterAssembler.PoseKind.MenuMilky
                : (ct == 2 ? SkinCharacterAssembler.PoseKind.MenuDune : SkinCharacterAssembler.PoseKind.MenuExperiment);
            string openEye = ct == 1 ? "EyeHalfClosed" : (ct == 2 ? "EyePanic" : "EyeOpen");

            var f0 = SkinCharacterAssembler.Assemble(skinId, ct, pose, openEye, settings);
            if (!f0.HasPixels) return null;

            var f1 = SkinCharacterAssembler.Assemble(skinId, ct, pose, "EyeHalfClosed", settings);
            var f2 = SkinCharacterAssembler.Assemble(skinId, ct, pose, "EyeClosed", settings);
            if (!f1.HasPixels) f1 = f0;
            if (!f2.HasPixels) f2 = f1;

            // 对 3 帧取联合包围盒，确保眨眼切换时立绘位置纹丝不动
            int minX = Math.Min(f0.MinX, Math.Min(f1.MinX, f2.MinX));
            int minY = Math.Min(f0.MinY, Math.Min(f1.MinY, f2.MinY));
            int maxX = Math.Max(f0.MaxX, Math.Max(f1.MaxX, f2.MaxX));
            int maxY = Math.Max(f0.MaxY, Math.Max(f1.MaxY, f2.MaxY));
            int cropW = maxX - minX + 1;
            int cropH = maxY - minY + 1;
            if (cropW < 4 || cropH < 4) return null;

            // 在 960x540（与 1920x1080 精确 1:2 等比）画布上按整数倍放大，点采样呈现 100% 锐利像素艺术
            const int canvasW = 960;
            const int canvasH = 540;
            int scaleByH = Mathf.FloorToInt(255f / cropH);
            int scaleByW = Mathf.FloorToInt(380f / cropW);
            int intScale = Mathf.Clamp(Math.Min(scaleByH, scaleByW), 2, 5);

            int drawW = cropW * intScale;
            int drawH = cropH * intScale;
            // 落位在原版 back15 左下洞穴岩台位置（x≈256 居中，底部落在 y≈86）
            int dstLeft = Mathf.Clamp(256 - drawW / 2, 20, canvasW - drawW - 20);
            int dstBottom = Mathf.Clamp(86, 16, canvasH - drawH - 16);

            var set = new GeneratedMenuSet();
            set.Frame0 = BuildMenuFrameSprite(f0, minX, minY, cropW, cropH, intScale, canvasW, canvasH, dstLeft, dstBottom, "auto_menu_0_SkinSync", out Texture2D t0);
            set.Frame1 = BuildMenuFrameSprite(f1, minX, minY, cropW, cropH, intScale, canvasW, canvasH, dstLeft, dstBottom, "auto_menu_1_SkinSync", out Texture2D t1);
            set.Frame2 = BuildMenuFrameSprite(f2, minX, minY, cropW, cropH, intScale, canvasW, canvasH, dstLeft, dstBottom, "auto_menu_2_SkinSync", out Texture2D t2);
            set.Outline = BuildMenuOutlineSprite(f0, minX, minY, cropW, cropH, intScale, canvasW, canvasH, dstLeft, dstBottom, "auto_menu_outline_SkinSync", out Texture2D tOut);

            if (set.Frame0 == null) return null;
            RegisterOwned(set.OwnedSprites, set.OwnedTextures, set.Frame0, t0);
            RegisterOwned(set.OwnedSprites, set.OwnedTextures, set.Frame1, t1);
            RegisterOwned(set.OwnedSprites, set.OwnedTextures, set.Frame2, t2);
            RegisterOwned(set.OwnedSprites, set.OwnedTextures, set.Outline, tOut);
            return set;
        }

        /// <summary>使用皮肤真实部件按物种槽位姿态组装选角角色图，并同步生成严丝合缝的纯白选中外轮廓剪影。</summary>
        internal static GeneratedSelectPair GenerateAssembledSelectPair(string skinId, int charType, SkinSyncSettings settings)
        {
            if (string.IsNullOrEmpty(skinId)) return null;
            int ct = Mathf.Clamp(charType, 0, 2);

            SkinCharacterAssembler.PoseKind pose = ct == 1
                ? SkinCharacterAssembler.PoseKind.SelectMilky
                : (ct == 2 ? SkinCharacterAssembler.PoseKind.SelectDune : SkinCharacterAssembler.PoseKind.SelectExperiment);
            string eye = ct == 1 ? "EyeHappy" : "EyeOpen";

            var buf = SkinCharacterAssembler.Assemble(skinId, ct, pose, eye, settings);
            if (!buf.HasPixels) return null;

            int cropW = buf.MaxX - buf.MinX + 1;
            int cropH = buf.MaxY - buf.MinY + 1;
            if (cropW < 4 || cropH < 4) return null;

            // 以 3x 整数网格渲染角色像素，再用 1px（约屏幕 2~3px）精细白描边，彻底消除粗白边感并与原版选中轮廓粗细一致
            const int gridScale = 3;
            const int pad = 3;
            int outW = cropW * gridScale + pad * 2;
            int outH = cropH * gridScale + pad * 2;

            var innerPx = new Color32[outW * outH];
            var solid = new bool[outW, outH];

            for (int y = 0; y < cropH; y++)
            {
                int srcRow = (buf.MinY + y) * buf.W;
                int baseDstY = pad + (cropH - 1 - y) * gridScale;
                for (int x = 0; x < cropW; x++)
                {
                    int s = (srcRow + buf.MinX + x) * 4;
                    byte a = buf.Rgba[s + 3];
                    if (a < 12) continue;
                    Color32 col = new Color32(buf.Rgba[s], buf.Rgba[s + 1], buf.Rgba[s + 2], a);
                    bool isSolid = a >= 96;
                    int baseDstX = pad + x * gridScale;
                    for (int dy = 0; dy < gridScale; dy++)
                    {
                        int py = baseDstY + dy;
                        int dstRow = py * outW;
                        for (int dx = 0; dx < gridScale; dx++)
                        {
                            int pxX = baseDstX + dx;
                            innerPx[dstRow + pxX] = col;
                            if (isSolid) solid[pxX, py] = true;
                        }
                    }
                }
            }

            // 仅外扩 1px（8 邻域）纯白剪影，与 charImages 相对 charInnerImages 的细微外边距合成约 3px 干脆利落的选中白边
            var framePx = new Color32[outW * outH];
            Color32 white = new Color32(255, 255, 255, 255);
            for (int y = 0; y < outH; y++)
            {
                int row = y * outW;
                for (int x = 0; x < outW; x++)
                {
                    if (IsWithinMaskRadius(solid, outW, outH, x, y, radius: 1, radiusSq: 2))
                    {
                        framePx[row + x] = white;
                    }
                }
            }

            var pair = new GeneratedSelectPair();
            pair.Inner = CreatePixelSprite(innerPx, outW, outH, 33.33333f, $"auto_select_inner_{ct}_SkinSync", out Texture2D tIn);
            pair.Frame = CreatePixelSprite(framePx, outW, outH, 33.33333f, $"auto_select_frame_{ct}_SkinSync", out Texture2D tFr);
            RegisterOwned(pair.OwnedSprites, pair.OwnedTextures, pair.Inner, tIn);
            RegisterOwned(pair.OwnedSprites, pair.OwnedTextures, pair.Frame, tFr);
            return pair;
        }

        /// <summary>在原版纯白医疗剪影基础上按皮肤头部特征与真实翅膀贴图生成纯白 Alpha 遮罩图，100% 保持原版黑白红医疗风格。</summary>
        internal static GeneratedWoundBodySet GenerateWoundViewBodySprites(
            string skinId,
            int charType,
            Sprite stockHeadOuter,
            Sprite stockHeadInner,
            Sprite stockThoraxOuter,
            Sprite stockThoraxInner)
        {
            if (string.IsNullOrEmpty(skinId)) return null;
            var feat = SkinPaletteExtractor.ExtractHeadFeatures(skinId, charType);
            if (!feat.Valid && !feat.HasWings) return null;

            var set = new GeneratedWoundBodySet();

            if (feat.Valid && stockHeadInner != null && stockHeadOuter != null)
            {
                if (TryBuildAutoHeadPair(stockHeadOuter, stockHeadInner, feat,
                    out Sprite hOut, out Texture2D hOutTex,
                    out Sprite hIn, out Texture2D hInTex))
                {
                    set.HeadOuter = hOut;
                    set.HeadInner = hIn;
                    RegisterOwned(set.OwnedSprites, set.OwnedTextures, hOut, hOutTex);
                    RegisterOwned(set.OwnedSprites, set.OwnedTextures, hIn, hInTex);
                }
            }

            if (feat.HasWings && stockThoraxInner != null && stockThoraxOuter != null)
            {
                if (TryBuildAutoWingedThoraxPair(skinId, stockThoraxOuter, stockThoraxInner,
                    out Sprite tOut, out Texture2D tOutTex,
                    out Sprite tIn, out Texture2D tInTex))
                {
                    set.ThoraxOuter = tOut;
                    set.ThoraxInner = tIn;
                    RegisterOwned(set.OwnedSprites, set.OwnedTextures, tOut, tOutTex);
                    RegisterOwned(set.OwnedSprites, set.OwnedTextures, tIn, tInTex);
                }
            }

            return set.OwnedSprites.Count > 0 ? set : null;
        }

        private static Sprite BuildMenuFrameSprite(
            SkinCharacterAssembler.AssembledBuffer buf,
            int minX, int minY, int cropW, int cropH, int intScale,
            int canvasW, int canvasH, int dstLeft, int dstBottom,
            string spriteName, out Texture2D ownedTex)
        {
            var px = new Color32[canvasW * canvasH];

            // 1. 先铺一层柔和岩台接触阴影，使组装角色自然落座于洞穴地面而非漂浮贴纸
            float shadowCx = dstLeft + (cropW * intScale) * 0.48f;
            float shadowCy = dstBottom + intScale * 1.2f;
            float shadowRx = Math.Max(20f, cropW * intScale * 0.46f);
            float shadowRy = Math.Max(5f, intScale * 3.0f);
            int sy0 = Mathf.Clamp(Mathf.FloorToInt(shadowCy - shadowRy), 0, canvasH - 1);
            int sy1 = Mathf.Clamp(Mathf.CeilToInt(shadowCy + shadowRy), 0, canvasH - 1);
            int sx0 = Mathf.Clamp(Mathf.FloorToInt(shadowCx - shadowRx), 0, canvasW - 1);
            int sx1 = Mathf.Clamp(Mathf.CeilToInt(shadowCx + shadowRx), 0, canvasW - 1);
            for (int y = sy0; y <= sy1; y++)
            {
                float dy = (y - shadowCy) / shadowRy;
                int row = y * canvasW;
                for (int x = sx0; x <= sx1; x++)
                {
                    float dx = (x - shadowCx) / shadowRx;
                    float d2 = dx * dx + dy * dy;
                    if (d2 >= 1f) continue;
                    byte a = (byte)Mathf.RoundToInt((1f - d2) * 115f);
                    px[row + x] = new Color32(6, 10, 22, a);
                }
            }

            // 2. 整数倍最近邻绘制组装角色，同时在底部施加轻微洞穴暗调衔接环境光
            for (int y = 0; y < cropH; y++)
            {
                int srcRow = (minY + y) * buf.W;
                float heightFrac = cropH > 1 ? 1f - (float)y / (cropH - 1) : 1f;
                // 底部微暗（0.86）-> 顶部明亮（1.00），保持色彩原汁原味又贴合洞穴光影
                float caveShade = Mathf.Lerp(0.86f, 1.00f, Mathf.Clamp01(heightFrac * 1.4f));
                int baseDstY = dstBottom + (cropH - 1 - y) * intScale;

                for (int x = 0; x < cropW; x++)
                {
                    int s = (srcRow + minX + x) * 4;
                    byte a = buf.Rgba[s + 3];
                    if (a < 12) continue;

                    Color32 col = new Color32(
                        ClampByte(buf.Rgba[s] * caveShade),
                        ClampByte(buf.Rgba[s + 1] * caveShade),
                        ClampByte(buf.Rgba[s + 2] * caveShade),
                        a);
                    int baseDstX = dstLeft + x * intScale;
                    for (int dy = 0; dy < intScale; dy++)
                    {
                        int py = baseDstY + dy;
                        if (py < 0 || py >= canvasH) continue;
                        int dRow = py * canvasW;
                        for (int dx = 0; dx < intScale; dx++)
                        {
                            int pxX = baseDstX + dx;
                            if (pxX >= 0 && pxX < canvasW) px[dRow + pxX] = AlphaBlend(px[dRow + pxX], col);
                        }
                    }
                }
            }

            return CreatePixelSprite(px, canvasW, canvasH, 33.33333f, spriteName, out ownedTex);
        }

        private static Sprite BuildMenuOutlineSprite(
            SkinCharacterAssembler.AssembledBuffer buf,
            int minX, int minY, int cropW, int cropH, int intScale,
            int canvasW, int canvasH, int dstLeft, int dstBottom,
            string spriteName, out Texture2D ownedTex)
        {
            var mask = new bool[cropW, cropH];
            for (int y = 0; y < cropH; y++)
            {
                int srcRow = (minY + y) * buf.W;
                for (int x = 0; x < cropW; x++)
                {
                    mask[x, y] = buf.Rgba[(srcRow + minX + x) * 4 + 3] >= 96;
                }
            }

            var px = new Color32[canvasW * canvasH];
            Color32 white = new Color32(255, 255, 255, 255);
            for (int y = -1; y <= cropH; y++)
            {
                int baseDstY = dstBottom + (cropH - 1 - y) * intScale;
                for (int x = -1; x <= cropW; x++)
                {
                    bool inside = x >= 0 && x < cropW && y >= 0 && y < cropH && mask[x, y];
                    if (inside) continue;
                    bool adj = (x > 0 && y >= 0 && y < cropH && mask[x - 1, y])
                        || (x + 1 < cropW && y >= 0 && y < cropH && mask[x + 1, y])
                        || (y > 0 && x >= 0 && x < cropW && mask[x, y - 1])
                        || (y + 1 < cropH && x >= 0 && x < cropW && mask[x, y + 1]);
                    if (!adj) continue;

                    int baseDstX = dstLeft + x * intScale;
                    for (int dy = 0; dy < intScale; dy++)
                    {
                        int py = baseDstY + dy;
                        if (py < 0 || py >= canvasH) continue;
                        int dRow = py * canvasW;
                        for (int dx = 0; dx < intScale; dx++)
                        {
                            int pxX = baseDstX + dx;
                            if (pxX >= 0 && pxX < canvasW) px[dRow + pxX] = white;
                        }
                    }
                }
            }

            return CreatePixelSprite(px, canvasW, canvasH, 33.33333f, spriteName, out ownedTex);
        }

        private static bool IsWithinMaskRadius(bool[,] mask, int w, int h, int x, int y, int radius, int radiusSq)
        {
            if (mask[x, y]) return true;
            int y0 = Math.Max(0, y - radius);
            int y1 = Math.Min(h - 1, y + radius);
            int x0 = Math.Max(0, x - radius);
            int x1 = Math.Min(w - 1, x + radius);
            for (int ny = y0; ny <= y1; ny++)
            {
                int dy = ny - y;
                for (int nx = x0; nx <= x1; nx++)
                {
                    int dx = nx - x;
                    if (dx * dx + dy * dy <= radiusSq && mask[nx, ny]) return true;
                }
            }
            return false;
        }

        private static Color32 AlphaBlend(Color32 dst, Color32 src)
        {
            if (src.a == 255 || dst.a == 0) return src;
            int inv = 255 - src.a;
            int dstFactor = (dst.a * inv + 127) / 255;
            int outA = src.a + dstFactor;
            if (outA == 0) return new Color32(0, 0, 0, 0);
            int half = outA / 2;
            return new Color32(
                (byte)Math.Min(255, (src.r * src.a + dst.r * dstFactor + half) / outA),
                (byte)Math.Min(255, (src.g * src.a + dst.g * dstFactor + half) / outA),
                (byte)Math.Min(255, (src.b * src.a + dst.b * dstFactor + half) / outA),
                (byte)Math.Min(255, outA));
        }

        private static Sprite CreatePixelSprite(Color32[] px, int w, int h, float ppu, string name, out Texture2D ownedTex)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), ppu, 0, SpriteMeshType.FullRect);
            sp.name = name;
            sp.hideFlags = HideFlags.HideAndDontSave;
            ownedTex = tex;
            return sp;
        }

        private static void RegisterOwned(List<Sprite> sprites, List<Texture2D> textures, Sprite sp, Texture2D tex)
        {
            if (sp != null) sprites.Add(sp);
            if (tex != null) textures.Add(tex);
        }

        private static byte ClampByte(float v)
        {
            if (v <= 0f) return 0;
            if (v >= 255f) return 255;
            return (byte)Mathf.RoundToInt(v);
        }
    }
}
