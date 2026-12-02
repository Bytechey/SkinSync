using System;
using System.IO;
using UnityEngine;

namespace SkinSyncMod
{
    internal static partial class SkinAutoArtGenerator
    {
        private static bool TryBuildAutoHeadPair(
            Sprite stockOuter,
            Sprite stockInner,
            SkinPaletteExtractor.HeadSilhouetteInfo feat,
            out Sprite outOuter,
            out Texture2D outOuterTex,
            out Sprite outInner,
            out Texture2D outInnerTex)
        {
            outOuter = null;
            outOuterTex = null;
            outInner = null;
            outInnerTex = null;

            Texture2D srcInner = SkinPaletteExtractor.CopyTextureReadable(stockInner.texture);
            if (srcInner == null) return false;

            try
            {
                int sw = Mathf.RoundToInt(stockInner.rect.width);
                int sh = Mathf.RoundToInt(stockInner.rect.height);
                int sx0 = Mathf.Clamp(Mathf.RoundToInt(stockInner.rect.x), 0, Math.Max(0, srcInner.width - sw));
                int sy0 = Mathf.Clamp(Mathf.RoundToInt(stockInner.rect.y), 0, Math.Max(0, srcInner.height - sh));
                if (sw < 16 || sh < 16) return false;

                Color32[] srcPx = srcInner.GetPixels32();
                int srcW = srcInner.width;

                // 提取原版 headMiddle 的不透明遮罩并找到实际边界（y=0 在底，y=sh-1 在顶）
                bool[,] stockMask = new bool[sw, sh];
                int minX = sw, maxX = -1, minY = sh, maxY = -1;
                for (int y = 0; y < sh; y++)
                {
                    int row = (sy0 + y) * srcW + sx0;
                    for (int x = 0; x < sw; x++)
                    {
                        bool on = srcPx[row + x].a >= 120;
                        stockMask[x, y] = on;
                        if (on)
                        {
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                }
                if (maxX <= minX + 6 || maxY <= minY + 6) return false;

                // 对称四周扩边（+10x / +12y），保证尖耳与双角绝不被顶边削平且下巴与颈部中心坐标完全不漂移
                const int padX = 10;
                const int padY = 12;
                int cw = Mathf.RoundToInt(stockOuter.rect.width) + padX * 2;
                int ch = Mathf.RoundToInt(stockOuter.rect.height) + padY * 2;
                int offX = (cw - sw) / 2;
                int offY = (ch - sh) / 2;
                float cx = (cw - 1) * 0.5f;

                bool[,] mask = new bool[cw, ch];
                int headH = maxY - minY + 1;
                int headW = maxX - minX + 1;
                // 保留原版下半脸至眉骨（下 66%），确保下巴与颈部完全严丝合缝
                int crownLocalY = minY + Mathf.RoundToInt(headH * 0.66f);

                for (int y = minY; y <= crownLocalY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        if (stockMask[x, y])
                        {
                            mask[offX + x, offY + y] = true;
                        }
                    }
                }

                // 测量眉骨处半宽，用光滑颅顶弧线封闭头顶（移除原版圆熊耳）
                int crownHalfW = 0;
                for (int x = minX; x <= maxX; x++)
                {
                    if (stockMask[x, crownLocalY])
                    {
                        int d = Mathf.Abs((offX + x) - Mathf.RoundToInt(cx));
                        if (d > crownHalfW) crownHalfW = d;
                    }
                }
                if (crownHalfW < 6) crownHalfW = Mathf.Max(8, headW / 2 - 2);

                float domeBaseY = offY + crownLocalY;
                float domeH = Mathf.Max(5f, headH * 0.20f);
                FillSymmetricEllipseUpper(mask, cw, ch, cx, domeBaseY, crownHalfW, domeH);

                // 按皮肤分析出的耳高、耳宽与耳尖轮廓曲线对称嫁接左右耳，并预留顶边安全余量防止削平
                float earRootY = domeBaseY + domeH * 0.25f;
                float maxSafeEarH = Mathf.Max(8f, (ch - 5f) - earRootY);
                float earH = Mathf.Clamp(headH * (0.28f + feat.EarHeightRatio * 0.58f), 8f, maxSafeEarH);
                float earBaseHalfW = Mathf.Clamp(crownHalfW * (0.28f + feat.EarWidthRatio * 0.36f), 4f, crownHalfW * 0.48f);
                float earCenterOffsetX = crownHalfW * 0.62f;
                bool pointedEar = feat.EarTipSharpness < 0.62f;
                float earTiltOut = pointedEar ? (crownHalfW * 0.36f) : (crownHalfW * 0.14f);

                StampSymmetricEars(mask, cw, ch, cx, earRootY, earCenterOffsetX, earBaseHalfW, earH, earTiltOut, pointedEar, feat.EarProfile);

                // 若检测到独立角状峰（如龙角/鹿角/尖角），在双耳内侧对称嫁接带根部厚度的流线尖角
                if (feat.HasDistinctHorn)
                {
                    float hornRootY = domeBaseY + domeH * 0.52f;
                    float maxSafeHornH = Mathf.Max(7f, (ch - 6f) - hornRootY);
                    float hornH = Mathf.Clamp(earH * 0.70f, 7f, maxSafeHornH);
                    float hornBaseX = crownHalfW * 0.24f;
                    StampSymmetricHorns(mask, cw, ch, cx, hornRootY, hornBaseX, hornH);
                }

                // 若皮肤中下脸有颊毛尖簇，顺着脸颊两侧平滑外延柔和颊毛簇（避免锯齿缺口）
                if (feat.CheekFlare > 0.08f)
                {
                    float cheekY = offY + minY + headH * 0.36f;
                    float tuftOut = Mathf.Clamp(headW * feat.CheekFlare * 0.34f, 2f, 4.5f);
                    StampSymmetricCheekTufts(mask, cw, ch, cx, cheekY, crownHalfW, tuftOut);
                }

                // 强制左右镜像对称并填补 1px 孤立空洞，保持像素剪影干脆利落
                EnforceHorizontalSymmetryAndCloseHoles(mask, cw, ch);

                bool[,] outline = BuildOutlineFromMask(mask, cw, ch, radiusSq: 5);
                float ppu = stockOuter.pixelsPerUnit > 0.001f ? stockOuter.pixelsPerUnit : 33.33333f;

                outInner = CreatePureWhiteMaskSprite(mask, cw, ch, ppu, stockInner.name, out outInnerTex);
                outOuter = CreatePureWhiteMaskSprite(outline, cw, ch, ppu, stockOuter.name, out outOuterTex);
                return outInner != null && outOuter != null;
            }
            finally
            {
                UnityEngine.Object.Destroy(srcInner);
            }
        }

        private static SkinPreviewRenderer.Pixels LoadWingPixels(string skinId, string skinDir, string wingStem)
        {
            if (!string.IsNullOrEmpty(skinDir) && Directory.Exists(skinDir))
            {
                string direct = Path.Combine(skinDir, "Wings", wingStem + ".png");
                if (File.Exists(direct)) return SkinPreviewRenderer.LoadPng(direct);
            }

            var pack = SkinPackCodec.GetInMemory(skinId);
            if (pack != null)
            {
                foreach (var kv in pack)
                {
                    if (!kv.Key.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                        || kv.Value == null || kv.Value.Length == 0)
                    {
                        continue;
                    }
                    if (Path.GetFileNameWithoutExtension(kv.Key).Equals(wingStem, StringComparison.OrdinalIgnoreCase))
                    {
                        return SkinPreviewRenderer.LoadPngBytes(kv.Value, $"{skinId}/{kv.Key}");
                    }
                }
            }
            return default;
        }

        private static bool TryBuildAutoWingedThoraxPair(
            string skinId,
            Sprite stockOuter,
            Sprite stockInner,
            out Sprite outOuter,
            out Texture2D outOuterTex,
            out Sprite outInner,
            out Texture2D outInnerTex)
        {
            outOuter = null;
            outOuterTex = null;
            outInner = null;
            outInnerTex = null;

            Texture2D srcInner = SkinPaletteExtractor.CopyTextureReadable(stockInner.texture);
            if (srcInner == null) return false;

            try
            {
                int sw = Mathf.RoundToInt(stockInner.rect.width);
                int sh = Mathf.RoundToInt(stockInner.rect.height);
                int sx0 = Mathf.Clamp(Mathf.RoundToInt(stockInner.rect.x), 0, Math.Max(0, srcInner.width - sw));
                int sy0 = Mathf.Clamp(Mathf.RoundToInt(stockInner.rect.y), 0, Math.Max(0, srcInner.height - sh));
                if (sw < 12 || sh < 12) return false;

                Color32[] srcPx = srcInner.GetPixels32();
                int srcW = srcInner.width;

                // 对称四周扩边（+48x / +34y），确保大翼展从肩胛后背自然垂展在 T-pose 双臂下方肋侧，同时胸部重心零偏移
                const int padX = 48;
                const int padY = 34;
                int cw = Mathf.RoundToInt(stockOuter.rect.width) + padX * 2;
                int ch = Mathf.RoundToInt(stockOuter.rect.height) + padY * 2;
                int offX = (cw - sw) / 2;
                int offY = (ch - sh) / 2;
                float cx = (cw - 1) * 0.5f;

                bool[,] mask = new bool[cw, ch];
                int minY = sh, maxY = -1;
                for (int y = 0; y < sh; y++)
                {
                    int row = (sy0 + y) * srcW + sx0;
                    for (int x = 0; x < sw; x++)
                    {
                        if (srcPx[row + x].a >= 120)
                        {
                            mask[offX + x, offY + y] = true;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                }
                if (maxY <= minY + 4) return false;

                // 优先直接合入皮肤真实 wingUL + wingDL 双层翅膀剪影，对称展开于双肩后背与双臂下方肋侧（绝不挤到头底下）
                bool stampedRealWing = TryStampRealSkinWings(mask, cw, ch, cx, offY + minY, maxY - minY + 1, sw, skinId);
                if (!stampedRealWing)
                {
                    float shoulderY = offY + minY + (maxY - minY) * 0.62f;
                    float torsoHalfW = sw * 0.30f;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        for (float t = 0f; t <= 1f; t += 0.025f)
                        {
                            float wx = cx + side * (torsoHalfW + t * (padX - 6f));
                            float wy = shoulderY - t * (padY * 0.85f) + Mathf.Sin(t * Mathf.PI) * 5f;
                            FillDisk(mask, cw, ch, wx, wy, Mathf.Lerp(6.0f, 1.8f, Mathf.Pow(t, 0.85f)));
                        }
                    }
                }

                EnforceHorizontalSymmetryAndCloseHoles(mask, cw, ch);
                bool[,] outline = BuildOutlineFromMask(mask, cw, ch, radiusSq: 5);
                float ppu = stockOuter.pixelsPerUnit > 0.001f ? stockOuter.pixelsPerUnit : 33.33333f;

                outInner = CreatePureWhiteMaskSprite(mask, cw, ch, ppu, stockInner.name, out outInnerTex, keepReadable: false);
                // 外框纹理保留可读，供 WoundViewAttacher 开启像素级透明区点击穿透，避免扩边遮挡头部/手臂点击热区
                outOuter = CreatePureWhiteMaskSprite(outline, cw, ch, ppu, stockOuter.name, out outOuterTex, keepReadable: true);
                return outInner != null && outOuter != null;
            }
            finally
            {
                UnityEngine.Object.Destroy(srcInner);
            }
        }

        private static bool TryStampRealSkinWings(
            bool[,] mask, int cw, int ch, float cx, int torsoBottomY, int torsoH, int torsoW, string skinId)
        {
            string skinDir = SkinPathResolver.GetSkinDir(skinId);
            var ulPx = LoadWingPixels(skinId, skinDir, "wingUL");
            var dlPx = LoadWingPixels(skinId, skinDir, "wingDL");
            if (ulPx.W < 4 && dlPx.W < 4) return false;

            // 先在临时小画布上按 wings.json 关系合成完整的单侧双层翼廓（上翼 + 下翼），避免漏掉下翼羽簇
            const int tmpW = 96;
            const int tmpH = 96;
            var tmp = new byte[tmpW * tmpH * 4];
            var wingsCfg = SkinPreviewRenderer.LoadWingsForSkin(skinId, skinDir);

            if (ulPx.W >= 4)
            {
                // 逆时针旋 +18° 使原图向左上伸出的翼尖自然外展下垂，贴合正面 T-pose 后背双翼形态
                const float ulRot = 18f;
                SkinPreviewRenderer.BlitWithRotation(tmp, tmpW, tmpH, ulPx.Rgba, ulPx.W, ulPx.H, tmpW / 2, tmpH / 2 - 4, ulRot, false);
                if (dlPx.W >= 4)
                {
                    int dlOffX = -2;
                    int dlOffY = ulPx.H / 3 + 4;
                    float dlRot = ulRot + 10f;
                    if (wingsCfg.TryGetValue("wingDL", out var wpDl))
                    {
                        dlOffX = Mathf.Clamp(wpDl.X - 2, -24, 24);
                        dlOffY = Mathf.Clamp(ulPx.H / 2 + wpDl.Y + 4, -16, 28);
                        dlRot = ulRot + wpDl.Rotation + 10f;
                    }
                    float rad = -ulRot * Mathf.Deg2Rad;
                    float c = Mathf.Cos(rad), s = Mathf.Sin(rad);
                    int rxOff = Mathf.RoundToInt(dlOffX * c - dlOffY * s);
                    int ryOff = Mathf.RoundToInt(dlOffX * s + dlOffY * c);
                    SkinPreviewRenderer.BlitWithRotation(tmp, tmpW, tmpH, dlPx.Rgba, dlPx.W, dlPx.H, tmpW / 2 + rxOff, tmpH / 2 - 4 + ryOff, dlRot, false);
                }
            }
            else
            {
                SkinPreviewRenderer.BlitWithRotation(tmp, tmpW, tmpH, dlPx.Rgba, dlPx.W, dlPx.H, tmpW / 2, tmpH / 2, 14f, false);
            }

            int minX = tmpW, maxX = -1, minY = tmpH, maxY = -1;
            for (int y = 0; y < tmpH; y++)
            {
                int row = y * tmpW;
                for (int x = 0; x < tmpW; x++)
                {
                    if (tmp[(row + x) * 4 + 3] < 96) continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
            if (maxX <= minX + 2 || maxY <= minY + 2) return false;

            int bw = maxX - minX + 1;
            int bh = maxY - minY + 1;

            // 单侧大翼展等比缩放至约 48x56 px，顶缘严格压在肩线以下避开头部，羽梢自然垂展在双臂下方胸腹两侧空隙
            float fitScale = Mathf.Min(48f / bw, 56f / bh);
            int dstW = Mathf.Clamp(Mathf.RoundToInt(bw * fitScale), 18, 50);
            int dstH = Mathf.Clamp(Mathf.RoundToInt(bh * fitScale), 18, 58);

            int rootOffsetX = Mathf.RoundToInt(torsoW * 0.24f);
            int torsoTopY = torsoBottomY + torsoH - 1;
            int anchorTopY = Mathf.Clamp(torsoTopY - 1, dstH + 3, ch - 4);
            int anchorBottomY = Math.Max(3, anchorTopY - dstH + 1);

            for (int y = 0; y < dstH; y++)
            {
                int sy = minY + Math.Min(bh - 1, (y * bh) / dstH);
                int dstY = anchorBottomY + (dstH - 1 - y);
                if (dstY < 3 || dstY >= ch - 3) continue;
                int sRow = sy * tmpW;

                for (int x = 0; x < dstW; x++)
                {
                    int sx = minX + Math.Min(bw - 1, (x * bw) / dstW);
                    if (tmp[(sRow + sx) * 4 + 3] < 96) continue;

                    int distFromRoot = (dstW - 1) - x;
                    int lx = Mathf.RoundToInt(cx) - rootOffsetX - distFromRoot;
                    int rx = Mathf.RoundToInt(cx) + rootOffsetX + distFromRoot;
                    if (lx >= 3 && lx < cw - 3) mask[lx, dstY] = true;
                    if (rx >= 3 && rx < cw - 3) mask[rx, dstY] = true;
                }
            }
            return true;
        }

        private static void FillSymmetricEllipseUpper(bool[,] mask, int cw, int ch, float cx, float baseY, float rx, float ry)
        {
            int yStart = Mathf.Clamp(Mathf.FloorToInt(baseY) - 1, 2, ch - 3);
            int yEnd = Mathf.Clamp(Mathf.CeilToInt(baseY + ry), yStart, ch - 3);
            for (int y = yStart; y <= yEnd; y++)
            {
                float dy = (y - baseY) / Mathf.Max(1f, ry);
                if (dy < -0.1f || dy > 1f) continue;
                float span = rx * Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Max(0f, dy) * Mathf.Max(0f, dy)));
                int x0 = Mathf.Clamp(Mathf.RoundToInt(cx - span), 2, cw - 3);
                int x1 = Mathf.Clamp(Mathf.RoundToInt(cx + span), 2, cw - 3);
                for (int x = x0; x <= x1; x++) mask[x, y] = true;
            }
        }

        private static void StampSymmetricEars(
            bool[,] mask, int cw, int ch, float cx,
            float rootY, float offsetX, float baseHalfW, float earH, float tiltOut, bool pointedEar, float[] profile)
        {
            int steps = Mathf.Max(16, Mathf.CeilToInt(earH * 2.5f));
            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps;
                float prof = SampleProfile(profile, t);
                // 尖耳特征强制融合平滑锥形收尖曲线，避免低分辨率原图采样导致的平顶方耳
                float taper = pointedEar ? Mathf.Pow(1f - t, 0.92f) : Mathf.Sqrt(Mathf.Max(0f, 1f - t * t));
                float widthFactor = pointedEar ? Mathf.Lerp(taper, prof * (1f - t * 0.88f), 0.35f) : Mathf.Lerp(taper, prof, 0.45f);
                float halfW = Mathf.Max(0.75f, baseHalfW * widthFactor);
                float y = rootY + t * earH;
                float lateral = offsetX + Mathf.Pow(t, 0.9f) * tiltOut;

                for (int side = -1; side <= 1; side += 2)
                {
                    float ex = cx + side * lateral;
                    int x0 = Mathf.Clamp(Mathf.RoundToInt(ex - halfW), 3, cw - 4);
                    int x1 = Mathf.Clamp(Mathf.RoundToInt(ex + halfW), 3, cw - 4);
                    int iy = Mathf.Clamp(Mathf.RoundToInt(y), 3, ch - 4);
                    for (int x = x0; x <= x1; x++) mask[x, iy] = true;
                }
            }
        }

        private static void StampSymmetricHorns(
            bool[,] mask, int cw, int ch, float cx, float rootY, float baseOffsetX, float hornH)
        {
            int steps = Mathf.Max(14, Mathf.CeilToInt(hornH * 2.5f));
            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps;
                float rad = Mathf.Lerp(2.8f, 0.85f, Mathf.Pow(t, 0.85f));
                float lateral = baseOffsetX + Mathf.Sin(t * Mathf.PI * 0.65f) * 3.8f;
                float y = rootY + t * hornH;
                for (int side = -1; side <= 1; side += 2)
                {
                    FillDisk(mask, cw, ch, cx + side * lateral, y, rad);
                }
            }
        }

        private static void StampSymmetricCheekTufts(
            bool[,] mask, int cw, int ch, float cx, float cheekY, float crownHalfW, float tuftOut)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                for (float t = 0f; t <= 1f; t += 0.06f)
                {
                    float x = cx + side * (crownHalfW - 2.5f + t * tuftOut);
                    float y = cheekY + (1f - t) * 1.5f - t * 2.4f;
                    float rad = Mathf.Lerp(3.2f, 1.0f, t);
                    FillDisk(mask, cw, ch, x, y, rad);
                }
            }
        }

        private static void FillDisk(bool[,] mask, int cw, int ch, float fx, float fy, float radius)
        {
            int r = Mathf.CeilToInt(radius);
            int x0 = Mathf.Clamp(Mathf.FloorToInt(fx) - r, 2, cw - 3);
            int x1 = Mathf.Clamp(Mathf.CeilToInt(fx) + r, 2, cw - 3);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(fy) - r, 2, ch - 3);
            int y1 = Mathf.Clamp(Mathf.CeilToInt(fy) + r, 2, ch - 3);
            float r2 = radius * radius;
            for (int y = y0; y <= y1; y++)
            {
                float dy = y - fy;
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x - fx;
                    if (dx * dx + dy * dy <= r2) mask[x, y] = true;
                }
            }
        }

        private static float SampleProfile(float[] profile, float t)
        {
            if (profile == null || profile.Length == 0) return Mathf.Lerp(1f, 0.2f, t);
            float scaled = Mathf.Clamp01(t) * (profile.Length - 1);
            int i0 = Mathf.FloorToInt(scaled);
            int i1 = Math.Min(profile.Length - 1, i0 + 1);
            return Mathf.Lerp(profile[i0], profile[i1], scaled - i0);
        }

        private static void EnforceHorizontalSymmetryAndCloseHoles(bool[,] mask, int cw, int ch)
        {
            for (int y = 2; y < ch - 2; y++)
            {
                for (int x = 2; x < cw / 2; x++)
                {
                    int mx = cw - 1 - x;
                    bool merged = mask[x, y] || mask[mx, y];
                    mask[x, y] = merged;
                    mask[mx, y] = merged;
                }
            }

            // 填补上下左右四邻域至少 3 个实心包围的 1px 针孔
            bool[,] copy = (bool[,])mask.Clone();
            for (int y = 2; y < ch - 2; y++)
            {
                for (int x = 2; x < cw - 2; x++)
                {
                    if (copy[x, y]) continue;
                    int n = (copy[x - 1, y] ? 1 : 0) + (copy[x + 1, y] ? 1 : 0)
                        + (copy[x, y - 1] ? 1 : 0) + (copy[x, y + 1] ? 1 : 0);
                    if (n >= 3) mask[x, y] = true;
                }
            }
        }

        private static bool[,] BuildOutlineFromMask(bool[,] solid, int cw, int ch, int radiusSq)
        {
            bool[,] outline = new bool[cw, ch];
            int r = Mathf.CeilToInt(Mathf.Sqrt(radiusSq));
            for (int y = 0; y < ch; y++)
            {
                for (int x = 0; x < cw; x++)
                {
                    if (solid[x, y]) continue;
                    bool near = false;
                    int ny0 = Math.Max(0, y - r);
                    int ny1 = Math.Min(ch - 1, y + r);
                    int nx0 = Math.Max(0, x - r);
                    int nx1 = Math.Min(cw - 1, x + r);
                    for (int ny = ny0; ny <= ny1 && !near; ny++)
                    {
                        int dy = ny - y;
                        for (int nx = nx0; nx <= nx1; nx++)
                        {
                            int dx = nx - x;
                            if (dx * dx + dy * dy <= radiusSq && solid[nx, ny])
                            {
                                near = true;
                                break;
                            }
                        }
                    }
                    outline[x, y] = near;
                }
            }
            return outline;
        }

        private static Sprite CreatePureWhiteMaskSprite(
            bool[,] mask, int cw, int ch, float ppu, string name, out Texture2D ownedTex, bool keepReadable = false)
        {
            var tex = new Texture2D(cw, ch, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            var px = new Color32[cw * ch];
            Color32 white = new Color32(255, 255, 255, 255);
            for (int y = 0; y < ch; y++)
            {
                int row = y * cw;
                for (int x = 0; x < cw; x++)
                {
                    if (mask[x, y]) px[row + x] = white;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: !keepReadable);

            Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, cw, ch), new Vector2(0.5f, 0.5f), ppu, 0, SpriteMeshType.FullRect);
            sp.name = name;
            sp.hideFlags = HideFlags.HideAndDontSave;
            ownedTex = tex;
            return sp;
        }
    }
}
