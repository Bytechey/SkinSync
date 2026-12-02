using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SkinSyncMod
{
    /// <summary>从皮肤贴图中提取主毛色、阴影色、腹毛辅色、点缀色与瞳色，并解析头部剪影与翅膀特征供运行时自动生成使用。</summary>
    internal static class SkinPaletteExtractor
    {
        internal sealed class SkinPalette
        {
            public bool HasValidPalette;
            public Color PrimaryFur;
            public Color ShadowFur;
            public Color SecondaryFur;
            public Color AccentColor;
            public Color EyeColor;
            public bool HasWings;
        }

        internal sealed class HeadSilhouetteInfo
        {
            public bool Valid;
            public bool HasWings;
            /// <summary>耳部/头部上方凸起高度占头高的比例（0.08 ~ 0.45）。</summary>
            public float EarHeightRatio;
            /// <summary>耳尖宽度相对耳根宽度的收敛比（越小越尖，0.15=尖耳，0.85=圆耳）。</summary>
            public float EarTipSharpness;
            /// <summary>耳根横向跨度比例。</summary>
            public float EarWidthRatio;
            /// <summary>脸颊中下段外扩凸起度（0=圆滑，0.15~0.40=有颊毛尖簇）。</summary>
            public float CheekFlare;
            /// <summary>顶部是否检测到与耳朵分离的第二高光/角状峰。</summary>
            public bool HasDistinctHorn;
            /// <summary>顶部轮廓自底至顶采样的归一化宽度曲线（8 档），用于贴合原皮肤耳形。</summary>
            public float[] EarProfile;
        }

        private static readonly string[][] HeadCandidatesBySpecies =
        {
            new[] { "experimentHead", "experimentHeadBack", "head" },
            new[] { "milkyHead", "milkyHeadBack", "experimentHead", "head" },
            new[] { "duneHead", "duneHeadBack", "experimentHead", "head" },
        };

        private static readonly string[][] BodyCandidatesBySpecies =
        {
            new[] { "experimentUpTorso", "experimentDownTorso", "experimentThigh", "upTorso" },
            new[] { "milkyUpTorso", "milkyDownTorso", "experimentUpTorso", "upTorso" },
            new[] { "duneUpTorso", "duneDownTorso", "experimentUpTorso", "upTorso" },
        };

        private static readonly string[][] TailCandidatesBySpecies =
        {
            new[] { "experimentTail", "tail" },
            new[] { "milkyTail", "experimentTail", "tail" },
            new[] { "duneTail", "experimentTail", "tail" },
        };

        private static readonly string[][] EyeCandidatesBySpecies =
        {
            new[] { "experimentEyeOpen", "eyeOpen" },
            new[] { "milkyEyeOpen", "experimentEyeOpen", "eyeOpen" },
            new[] { "duneEyeOpen", "experimentEyeOpen", "eyeOpen" },
        };

        private static readonly Dictionary<string, SkinPalette> _paletteCache
            = new Dictionary<string, SkinPalette>(StringComparer.Ordinal);
        private static readonly Dictionary<string, HeadSilhouetteInfo> _headFeatureCache
            = new Dictionary<string, HeadSilhouetteInfo>(StringComparer.Ordinal);

        internal static void Invalidate(string skinId = null)
        {
            if (string.IsNullOrEmpty(skinId))
            {
                _paletteCache.Clear();
                _headFeatureCache.Clear();
                return;
            }
            string prefix = skinId + "|";
            RemoveByPrefix(_paletteCache, prefix);
            RemoveByPrefix(_headFeatureCache, prefix);
        }

        private static void RemoveByPrefix<T>(Dictionary<string, T> dict, string prefix)
        {
            if (dict.Count == 0) return;
            var toRemove = new List<string>();
            foreach (var k in dict.Keys)
            {
                if (k.StartsWith(prefix, StringComparison.Ordinal)) toRemove.Add(k);
            }
            for (int i = 0; i < toRemove.Count; i++) dict.Remove(toRemove[i]);
        }

        /// <summary>将 Unity 不可读贴图安全拷出为 CPU 可读 Texture2D（调用方负责 Destroy 返回纹理）。</summary>
        internal static Texture2D CopyTextureReadable(Texture2D src)
        {
            if (src == null || src.width <= 0 || src.height <= 0) return null;
            RenderTexture rt = null;
            RenderTexture prev = RenderTexture.active;
            try
            {
                rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                var copy = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0f, 0f, src.width, src.height), 0, 0, false);
                copy.Apply(false, false);
                return copy;
            }
            catch (Exception ex)
            {
                ModLog.Warning($"CopyTextureReadable 失败 ({src.name})：{ex.Message}");
                return null;
            }
            finally
            {
                RenderTexture.active = prev;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
            }
        }

        /// <summary>按原版 Sprite 的 rect、pivot、ppu 与九宫格 border 构造像素替换后的新 Sprite。</summary>
        internal static Sprite CloneSpriteWithPixels(
            Sprite stock,
            Color32[] pixels,
            int texW,
            int texH,
            FilterMode filterMode,
            out Texture2D ownedTexture)
        {
            ownedTexture = null;
            if (stock == null || pixels == null || texW <= 0 || texH <= 0) return null;

            var tex = new Texture2D(texW, texH, TextureFormat.RGBA32, false)
            {
                filterMode = filterMode,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            tex.SetPixels32(pixels);
            tex.Apply(false, makeNoLongerReadable: true);

            Rect r = stock.rect;
            if (r.width <= 0f || r.height <= 0f || r.xMax > texW || r.yMax > texH)
            {
                r = new Rect(0f, 0f, texW, texH);
            }
            Vector2 normPivot = new Vector2(
                r.width > 0.001f ? stock.pivot.x / r.width : 0.5f,
                r.height > 0.001f ? stock.pivot.y / r.height : 0.5f);
            float ppu = stock.pixelsPerUnit > 0.001f ? stock.pixelsPerUnit : 100f;

            Sprite sp = Sprite.Create(tex, r, normPivot, ppu, 0, SpriteMeshType.FullRect, stock.border);
            sp.name = stock.name + "_SkinSync";
            sp.hideFlags = HideFlags.HideAndDontSave;
            ownedTexture = tex;
            return sp;
        }

        internal static SkinPalette ExtractPalette(string skinId, int charType)
        {
            int ct = Mathf.Clamp(charType, 0, 2);
            if (string.IsNullOrEmpty(skinId)) return new SkinPalette();
            string key = skinId + "|" + ct;
            if (_paletteCache.TryGetValue(key, out var cached)) return cached;

            var pal = BuildPalette(skinId, ct);
            _paletteCache[key] = pal;
            return pal;
        }

        internal static HeadSilhouetteInfo ExtractHeadFeatures(string skinId, int charType)
        {
            int ct = Mathf.Clamp(charType, 0, 2);
            if (string.IsNullOrEmpty(skinId)) return new HeadSilhouetteInfo();
            string key = skinId + "|" + ct;
            if (_headFeatureCache.TryGetValue(key, out var cached)) return cached;

            var info = AnalyzeHeadSilhouette(skinId, ct);
            _headFeatureCache[key] = info;
            return info;
        }

        /// <summary>根据皮肤主色与点缀色一键推导高可读性的医疗终端面板配色（供游戏内“匹配当前皮肤”使用）。</summary>
        internal static void SuggestPanelColors(SkinPalette pal, out Color bg, out Color accent, out Color text, out Color crit)
        {
            crit = new Color(1f, 0.24f, 0.36f, 1f);
            if (pal == null || !pal.HasValidPalette)
            {
                bg = new Color(0.18f, 0.26f, 0.19f, 1f);
                accent = new Color(0.18f, 0.88f, 0.51f, 1f);
                text = new Color(0.09f, 0.73f, 0.23f, 1f);
                return;
            }

            Color.RGBToHSV(pal.PrimaryFur, out float h, out float s, out float v);
            float baseSat = Mathf.Clamp(s, 0.12f, 0.62f);
            // 暗屏背景保持低明度以确保亮色字清晰可读，色调呼应皮肤主毛色
            bg = Color.HSVToRGB(h, Mathf.Clamp(baseSat * 0.78f, 0.08f, 0.52f), 0.24f);
            // 图标线条采用皮肤高饱和亮色
            accent = Color.HSVToRGB(h, Mathf.Clamp(Mathf.Max(s, 0.45f), 0.25f, 0.85f), 0.94f);
            // 文字稍微提亮降饱和，在暗屏上阅读最省眼
            text = Color.HSVToRGB(h, Mathf.Clamp(s * 0.58f, 0.12f, 0.65f), 0.96f);

            // 若皮肤本身偏红，将危急闪烁色切换为醒目亮黄避免同色吞没警告
            if (s > 0.35f && (h < 0.06f || h > 0.92f))
            {
                crit = new Color(1f, 0.86f, 0.25f, 1f);
            }
        }

        private static SkinPalette BuildPalette(string skinId, int charType)
        {
            var pal = new SkinPalette
            {
                PrimaryFur = new Color(0.35f, 0.45f, 0.65f, 1f),
                ShadowFur = new Color(0.16f, 0.22f, 0.36f, 1f),
                SecondaryFur = new Color(0.88f, 0.88f, 0.90f, 1f),
                AccentColor = new Color(0.95f, 0.55f, 0.25f, 1f),
                EyeColor = new Color(0.95f, 0.68f, 0.22f, 1f),
                HasWings = HasSkinWingTexture(skinId),
            };

            var bodyColors = new List<Color32>(512);
            CollectTexturePixels(skinId, HeadCandidatesBySpecies[charType], bodyColors, 3);
            CollectTexturePixels(skinId, BodyCandidatesBySpecies[charType], bodyColors, 2);

            if (bodyColors.Count < 8)
            {
                return pal;
            }

            pal.HasValidPalette = true;

            var tailColors = new List<Color32>(256);
            CollectTexturePixels(skinId, TailCandidatesBySpecies[charType], tailColors, 2);

            var eyeColors = new List<Color32>(64);
            CollectTexturePixels(skinId, EyeCandidatesBySpecies[charType], eyeColors, 1);

            // 1. 按量化色桶统计主毛色（优先高饱和中亮像素，全黑白皮肤则回退最高频非纯黑像素）
            var furBuckets = BuildColorBuckets(bodyColors);
            Color? bestChromatic = PickDominantBucket(furBuckets, minSat: 0.22f, minVal: 0.18f, maxVal: 0.99f, excludeHue: -1f, minHueDiff: 0f);
            Color? bestAny = PickDominantBucket(furBuckets, minSat: 0f, minVal: 0.14f, maxVal: 0.99f, excludeHue: -1f, minHueDiff: 0f);
            pal.PrimaryFur = bestChromatic ?? bestAny ?? pal.PrimaryFur;

            Color.RGBToHSV(pal.PrimaryFur, out float pH, out float pS, out float pV);

            // 2. 阴影毛色：优先从同色相暗桶拾取，否则由主毛色压暗微调冷偏
            Color? sameHueDark = PickDarkerSameHue(furBuckets, pH, pS, pV);
            if (sameHueDark.HasValue)
            {
                pal.ShadowFur = sameHueDark.Value;
            }
            else
            {
                float shH = (pH + 0.03f) % 1f;
                pal.ShadowFur = Color.HSVToRGB(shH, Mathf.Clamp01(pS * 1.12f), Mathf.Clamp(pV * 0.54f, 0.10f, 0.65f));
            }

            // 3. 腹毛/亮部辅色：优先高频低饱和浅色（白/浅灰/奶油色）或更亮的次要桶
            Color? lightNeutral = PickDominantBucket(furBuckets, minSat: 0f, minVal: 0.72f, maxVal: 1f, excludeHue: -1f, minHueDiff: 0f, maxSat: 0.28f);
            if (lightNeutral.HasValue)
            {
                pal.SecondaryFur = lightNeutral.Value;
            }
            else
            {
                pal.SecondaryFur = Color.HSVToRGB(pH, Mathf.Clamp01(pS * 0.28f), Mathf.Clamp(Mathf.Max(pV + 0.18f, 0.80f), 0.55f, 0.96f));
            }

            // 4. 点缀色（角/尾尖/围巾/花纹）：汇总头+躯干+尾巴，挑选与主毛色相距 >= 35° 的最高频高饱和色
            var accentPool = new List<Color32>(bodyColors.Count + tailColors.Count);
            accentPool.AddRange(bodyColors);
            accentPool.AddRange(tailColors);
            var accentBuckets = BuildColorBuckets(accentPool);
            Color? distinctAccent = PickDominantBucket(accentBuckets, minSat: 0.38f, minVal: 0.30f, maxVal: 1f, excludeHue: pH, minHueDiff: 0.10f);
            if (distinctAccent.HasValue)
            {
                pal.AccentColor = distinctAccent.Value;
            }
            else
            {
                pal.AccentColor = Color.HSVToRGB((pH + 0.08f) % 1f, Mathf.Clamp01(Mathf.Max(pS, 0.45f)), Mathf.Clamp(pV * 1.05f, 0.55f, 0.96f));
            }

            // 5. 瞳色：从眼部贴图剔除纯白眼白与纯黑瞳孔后取最高饱和色，找不到则沿用点缀色
            if (eyeColors.Count > 0)
            {
                var eyeBuckets = BuildColorBuckets(eyeColors);
                Color? eyePick = PickDominantBucket(eyeBuckets, minSat: 0.35f, minVal: 0.20f, maxVal: 0.98f, excludeHue: -1f, minHueDiff: 0f);
                if (eyePick.HasValue)
                {
                    Color.RGBToHSV(eyePick.Value, out float eH, out float eS, out float eV);
                    pal.EyeColor = Color.HSVToRGB(eH, Mathf.Clamp(eS, 0.55f, 1f), Mathf.Clamp(Mathf.Max(eV, 0.65f), 0.55f, 0.98f));
                }
                else
                {
                    pal.EyeColor = pal.AccentColor;
                }
            }
            else
            {
                pal.EyeColor = pal.AccentColor;
            }

            return pal;
        }

        private static HeadSilhouetteInfo AnalyzeHeadSilhouette(string skinId, int charType)
        {
            var info = new HeadSilhouetteInfo
            {
                HasWings = HasSkinWingTexture(skinId),
                EarHeightRatio = 0.22f,
                EarTipSharpness = 0.55f,
                EarWidthRatio = 0.28f,
                CheekFlare = 0f,
                EarProfile = new[] { 1.0f, 0.96f, 0.90f, 0.82f, 0.72f, 0.58f, 0.40f, 0.20f },
            };

            byte[] headBytes = TryReadFirstPartBytes(skinId, HeadCandidatesBySpecies[charType]);
            if (headBytes == null || headBytes.Length == 0 || !SkinPackCodec.IsPngDimensionsSafe(headBytes, "head"))
                return info;

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(tex, headBytes, markNonReadable: false)) return info;
                int w = tex.width;
                int h = tex.height;
                if (w < 6 || h < 6) return info;

                Color32[] px = tex.GetPixels32();
                int minX = w, maxX = -1, minY = h, maxY = -1;
                // Unity 像素坐标 y=0 在底部，y=h-1 在顶部
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        if (px[row + x].a < 100) continue;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
                if (maxX <= minX + 3 || maxY <= minY + 3) return info;

                int bw = maxX - minX + 1;
                int bh = maxY - minY + 1;
                info.Valid = true;

                // 统计从头顶向下每一行的像素跨度与独立连通段数量
                int[] rowWidths = new int[bh];
                int[] rowSegments = new int[bh];
                int[] segMaxWidth = new int[bh];
                for (int dy = 0; dy < bh; dy++)
                {
                    int y = maxY - dy; // dy=0 为最顶行
                    int row = y * w;
                    int segs = 0;
                    int curSeg = 0;
                    int bestSeg = 0;
                    int firstX = -1, lastX = -1;
                    for (int x = minX; x <= maxX; x++)
                    {
                        bool solid = px[row + x].a >= 100;
                        if (solid)
                        {
                            if (firstX < 0) firstX = x;
                            lastX = x;
                            if (curSeg == 0) segs++;
                            curSeg++;
                            if (curSeg > bestSeg) bestSeg = curSeg;
                        }
                        else
                        {
                            curSeg = 0;
                        }
                    }
                    rowWidths[dy] = firstX >= 0 ? (lastX - firstX + 1) : 0;
                    rowSegments[dy] = segs;
                    segMaxWidth[dy] = bestSeg;
                }

                // 识别顶部耳/角区高度：找到连续 2+ 分离峰或行宽低于中部脸宽 72% 的区域
                int midFaceW = 0;
                int midStart = bh * 45 / 100;
                int midEnd = Math.Min(bh - 1, bh * 75 / 100);
                int maxMidW = 0;
                int midCount = 0;
                for (int dy = midStart; dy <= midEnd; dy++)
                {
                    midFaceW += rowWidths[dy];
                    if (rowWidths[dy] > maxMidW) maxMidW = rowWidths[dy];
                    midCount++;
                }
                float avgMidW = midCount > 0 ? (float)midFaceW / midCount : bw * 0.65f;

                int earEndDy = Math.Max(2, bh * 28 / 100);
                int multiPeakRows = 0;
                for (int dy = 0; dy < bh * 45 / 100; dy++)
                {
                    if (rowSegments[dy] >= 2)
                    {
                        multiPeakRows++;
                        earEndDy = Math.Max(earEndDy, dy + 1);
                    }
                    else if (rowWidths[dy] < avgMidW * 0.72f)
                    {
                        earEndDy = Math.Max(earEndDy, dy + 1);
                    }
                }
                earEndDy = Mathf.Clamp(earEndDy, 2, Math.Max(3, bh * 44 / 100));
                info.EarHeightRatio = Mathf.Clamp((float)earEndDy / bh, 0.14f, 0.44f);
                info.HasDistinctHorn = multiPeakRows >= Math.Max(2, bh / 8);

                // 耳尖尖锐度与宽度轮廓（使用每行最大独立段宽度来消除多峰间隙干扰）
                float baseEarW = Math.Max(1f, segMaxWidth[Math.Min(earEndDy, bh - 1)]);
                float tipEarW = segMaxWidth[Math.Min(Math.Max(0, earEndDy / 6), bh - 1)];
                info.EarTipSharpness = Mathf.Clamp(tipEarW / baseEarW, 0.12f, 0.90f);
                info.EarWidthRatio = Mathf.Clamp(baseEarW / Math.Max(1f, avgMidW), 0.18f, 0.52f);

                // 采样 8 档耳部归一化轮廓（index 0 = 耳根，index 7 = 耳尖）
                var profile = new float[8];
                for (int k = 0; k < 8; k++)
                {
                    float t = k / 7f;
                    int dy = Mathf.Clamp(Mathf.RoundToInt((1f - t) * earEndDy), 0, bh - 1);
                    float norm = segMaxWidth[dy] / baseEarW;
                    profile[k] = Mathf.Clamp(norm, 0.12f, 1.05f);
                }
                // 单调平滑，防止像素噪点让耳轮廓锯齿断裂
                for (int k = 1; k < 8; k++)
                {
                    if (profile[k] > profile[k - 1] + 0.08f) profile[k] = profile[k - 1];
                }
                info.EarProfile = profile;

                // 颊毛外扩：比较中下脸最宽行与平均脸宽的超出比例
                float flare = avgMidW > 1f ? (maxMidW - avgMidW) / avgMidW : 0f;
                info.CheekFlare = Mathf.Clamp(flare, 0f, 0.35f);
                return info;
            }
            catch
            {
                return info;
            }
            finally
            {
                UnityEngine.Object.Destroy(tex);
            }
        }

        private static bool HasSkinWingTexture(string skinId)
        {
            string skinDir = SkinPathResolver.GetSkinDir(skinId);
            if (!string.IsNullOrEmpty(skinDir) && Directory.Exists(skinDir))
            {
                IReadOnlyList<string> files = SkinPathResolver.GetSkinFiles(skinDir);
                if (files != null)
                {
                    for (int i = 0; i < files.Count; i++)
                    {
                        string f = files[i];
                        if (string.IsNullOrEmpty(f) || !f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                        string name = Path.GetFileNameWithoutExtension(f);
                        if (name.Equals("wingUL", StringComparison.OrdinalIgnoreCase)
                            || name.Equals("wingDL", StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }

            var pack = SkinPackCodec.GetInMemory(skinId);
            if (pack != null)
            {
                foreach (var kv in pack)
                {
                    if (!kv.Key.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                    string name = Path.GetFileNameWithoutExtension(kv.Key);
                    if (name.Equals("wingUL", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("wingDL", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static void CollectTexturePixels(string skinId, string[] candidateNames, List<Color32> dst, int weight)
        {
            byte[] bytes = TryReadFirstPartBytes(skinId, candidateNames);
            if (bytes == null || bytes.Length == 0 || !SkinPackCodec.IsPngDimensionsSafe(bytes, "palette")) return;

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(tex, bytes, markNonReadable: false)) return;
                Color32[] px = tex.GetPixels32();
                int step = Math.Max(1, px.Length / 1500);
                for (int i = 0; i < px.Length; i += step)
                {
                    if (px[i].a < 160) continue;
                    for (int w = 0; w < weight; w++) dst.Add(px[i]);
                }
            }
            catch { }
            finally
            {
                UnityEngine.Object.Destroy(tex);
            }
        }

        private static byte[] TryReadFirstPartBytes(string skinId, string[] candidateNames)
        {
            if (string.IsNullOrEmpty(skinId) || candidateNames == null) return null;

            string skinDir = SkinPathResolver.GetSkinDir(skinId);
            if (!string.IsNullOrEmpty(skinDir) && Directory.Exists(skinDir))
            {
                IReadOnlyList<string> files = SkinPathResolver.GetSkinFiles(skinDir);
                if (files != null)
                {
                    for (int c = 0; c < candidateNames.Length; c++)
                    {
                        string want = candidateNames[c];
                        for (int i = 0; i < files.Count; i++)
                        {
                            string f = files[i];
                            if (string.IsNullOrEmpty(f) || !f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                            if (f.EndsWith(".zones.png", StringComparison.OrdinalIgnoreCase)) continue;
                            if (MenuPortraitConfigLoader.IsInsideMenuSubdir(skinDir, f)) continue;
                            if (WoundViewAttacher.IsInsideWoundViewSubdir(skinDir, f)) continue;
                            string stem = Path.GetFileNameWithoutExtension(f);
                            if (stem.Equals(want, StringComparison.OrdinalIgnoreCase))
                            {
                                try { return File.ReadAllBytes(f); }
                                catch { }
                            }
                        }
                    }
                }
            }

            var pack = SkinPackCodec.GetInMemory(skinId);
            if (pack != null)
            {
                for (int c = 0; c < candidateNames.Length; c++)
                {
                    string want = candidateNames[c];
                    foreach (var kv in pack)
                    {
                        if (kv.Value == null || kv.Value.Length == 0) continue;
                        if (!kv.Key.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                        if (kv.Key.EndsWith(".zones.png", StringComparison.OrdinalIgnoreCase)) continue;
                        if (MenuPortraitConfigLoader.IsMenuRelPath(kv.Key)) continue;
                        if (WoundViewAttacher.IsWoundViewRelPath(kv.Key)) continue;
                        string stem = Path.GetFileNameWithoutExtension(kv.Key);
                        if (stem.Equals(want, StringComparison.OrdinalIgnoreCase))
                            return kv.Value;
                    }
                }
            }
            return null;
        }

        private struct BucketAcc
        {
            public long SumR, SumG, SumB;
            public int Count;
        }

        private static Dictionary<int, BucketAcc> BuildColorBuckets(List<Color32> colors)
        {
            var map = new Dictionary<int, BucketAcc>(64);
            for (int i = 0; i < colors.Count; i++)
            {
                Color32 c = colors[i];
                int key = ((c.r >> 4) << 8) | ((c.g >> 4) << 4) | (c.b >> 4);
                map.TryGetValue(key, out BucketAcc acc);
                acc.SumR += c.r;
                acc.SumG += c.g;
                acc.SumB += c.b;
                acc.Count++;
                map[key] = acc;
            }
            return map;
        }

        private static Color? PickDominantBucket(
            Dictionary<int, BucketAcc> buckets,
            float minSat,
            float minVal,
            float maxVal,
            float excludeHue,
            float minHueDiff,
            float maxSat = 1.01f)
        {
            float bestScore = -1f;
            Color bestColor = Color.white;
            foreach (var kv in buckets)
            {
                BucketAcc acc = kv.Value;
                if (acc.Count <= 0) continue;
                Color col = new Color(
                    (float)acc.SumR / (acc.Count * 255f),
                    (float)acc.SumG / (acc.Count * 255f),
                    (float)acc.SumB / (acc.Count * 255f),
                    1f);
                Color.RGBToHSV(col, out float h, out float s, out float v);
                if (s < minSat || s > maxSat || v < minVal || v > maxVal) continue;
                if (excludeHue >= 0f && HueDistance(h, excludeHue) < minHueDiff) continue;

                float score = acc.Count * (0.65f + s * 0.7f);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestColor = col;
                }
            }
            return bestScore > 0f ? bestColor : (Color?)null;
        }

        private static Color? PickDarkerSameHue(Dictionary<int, BucketAcc> buckets, float primaryH, float primaryS, float primaryV)
        {
            float bestScore = -1f;
            Color bestColor = Color.black;
            foreach (var kv in buckets)
            {
                BucketAcc acc = kv.Value;
                if (acc.Count <= 0) continue;
                Color col = new Color(
                    (float)acc.SumR / (acc.Count * 255f),
                    (float)acc.SumG / (acc.Count * 255f),
                    (float)acc.SumB / (acc.Count * 255f),
                    1f);
                Color.RGBToHSV(col, out float h, out float s, out float v);
                if (v < 0.10f || v > primaryV - 0.12f) continue;
                if (primaryS > 0.20f && (s < 0.20f || HueDistance(h, primaryH) > 0.11f)) continue;
                if (acc.Count > bestScore)
                {
                    bestScore = acc.Count;
                    bestColor = col;
                }
            }
            return bestScore > 0f ? bestColor : (Color?)null;
        }

        internal static float HueDistance(float h1, float h2)
        {
            float d = Mathf.Abs(h1 - h2);
            return d > 0.5f ? 1f - d : d;
        }
    }
}
