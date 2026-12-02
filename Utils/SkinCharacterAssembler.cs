using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace SkinSyncMod
{
    /// <summary>按指定姿态与眨眼/表情帧，使用皮肤真实身体部件、头部眼睛、翅膀与配件组装高清晰像素角色图。</summary>
    internal static class SkinCharacterAssembler
    {
        internal enum PoseKind
        {
            MenuExperiment = 0,
            MenuMilky = 1,
            MenuDune = 2,
            SelectExperiment = 3,
            SelectMilky = 4,
            SelectDune = 5,
        }

        private struct FkPoseSpec
        {
            public float HipX, HipY;
            public float DownTorsoRot, UpTorsoRot, HeadRot, TailRot;
            public float ThighFRot, CrusFRot, FootFRot;
            public float ThighBRot, CrusBRot, FootBRot;
            public float UpArmFRot, DownArmFRot, HandFRot;
            public float UpArmBRot, DownArmBRot, HandBRot;
            public float WingRotOffset;
            public bool FlipWhole;
        }

        internal struct AssembledBuffer
        {
            public int W;
            public int H;
            public byte[] Rgba;
            public int MinX;
            public int MinY;
            public int MaxX;
            public int MaxY;
            public bool HasPixels => Rgba != null && MaxX >= MinX && MaxY >= MinY;
        }

        private const int LogicalCanvasW = 148;
        private const int LogicalCanvasH = 148;

        private static readonly string[] SpeciesPrefixes = { "experiment", "milky", "dune" };

        // 0: UpArmB, 1: DownArmB, 2: HandB, 3: ThighB, 4: CrusB, 5: FootB,
        // 6: DownTorso, 7: UpTorso, 8: Tail, 9: ThighF, 10: CrusF, 11: FootF,
        // 12: UpArmF, 13: DownArmF, 14: HandF, 15..18: Wings, 19: HeadBack, 20: Eye
        private static SkinPreviewRenderer.Entry[] BuildPoseEntries(PoseKind pose, string eyePartName, out float wingRotOffset, out bool flipWhole)
        {
            var src = SkinPreviewRenderer.DefaultAssembly;
            var arr = new SkinPreviewRenderer.Entry[src.Length];
            Array.Copy(src, arr, src.Length);
            arr[20].PartName = string.IsNullOrEmpty(eyePartName) ? "experimentEyeOpen" : eyePartName;

            FkPoseSpec spec = GetPoseSpec(pose);
            wingRotOffset = spec.WingRotOffset;
            flipWhole = spec.FlipWhole;

            // 使用各部位贴图实测局部关节坐标做 2D 正向运动学求解，保证颈/肩/肘/腕/髋/膝/踝 100% 严丝合缝且无反关节
            Vector2 dt = new Vector2(spec.HipX, spec.HipY);
            Vector2 waist = dt + LocalToWorld(spec.DownTorsoRot, 0.0f, -4.6f);
            Vector2 ut = PlaceSegment(waist, spec.UpTorsoRot, -1.5f, 5.2f, -1.2f, -4.2f, out Vector2 neck);
            Vector2 head = PlaceSegmentEnd(neck, spec.HeadRot, -1.2f, 4.6f);
            Vector2 tail = dt + LocalToWorld(spec.DownTorsoRot, -2.6f, 3.6f);

            Vector2 hipF = dt + LocalToWorld(spec.DownTorsoRot, 0.8f, 2.2f);
            Vector2 thighF = PlaceSegment(hipF, spec.ThighFRot, 0.0f, -4.8f, 0.4f, 3.2f, out Vector2 kneeF);
            Vector2 crusF = PlaceSegment(kneeF, spec.CrusFRot, -1.0f, -3.5f, -0.6f, 2.4f, out Vector2 ankleF);
            Vector2 footF = PlaceSegmentEnd(ankleF, spec.FootFRot, 0.4f, -4.4f);

            Vector2 hipB = dt + LocalToWorld(spec.DownTorsoRot, -1.4f, 2.2f);
            Vector2 thighB = PlaceSegment(hipB, spec.ThighBRot, 0.0f, -4.8f, 0.4f, 3.2f, out Vector2 kneeB);
            Vector2 crusB = PlaceSegment(kneeB, spec.CrusBRot, -1.0f, -3.5f, -0.6f, 2.4f, out Vector2 ankleB);
            Vector2 footB = PlaceSegmentEnd(ankleB, spec.FootBRot, 0.4f, -4.4f);

            Vector2 shF = ut + LocalToWorld(spec.UpTorsoRot, -1.2f, -2.4f);
            Vector2 upArmF = PlaceSegment(shF, spec.UpArmFRot, -0.5f, -3.6f, -0.5f, 3.6f, out Vector2 elbowF);
            Vector2 dnArmF = PlaceSegment(elbowF, spec.DownArmFRot, -0.8f, -5.2f, -0.5f, 3.6f, out Vector2 wristF);
            Vector2 handF = PlaceSegmentEnd(wristF, spec.HandFRot, -0.6f, -3.4f);

            Vector2 shB = ut + LocalToWorld(spec.UpTorsoRot, 0.8f, -2.6f);
            Vector2 upArmB = PlaceSegment(shB, spec.UpArmBRot, -0.5f, -3.6f, -0.5f, 3.6f, out Vector2 elbowB);
            Vector2 dnArmB = PlaceSegment(elbowB, spec.DownArmBRot, -0.8f, -5.2f, -0.5f, 3.6f, out Vector2 wristB);
            Vector2 handB = PlaceSegmentEnd(wristB, spec.HandBRot, -0.4f, -3.4f);

            arr[0]  = Move(arr[0],  upArmB, spec.UpArmBRot);
            arr[1]  = Move(arr[1],  dnArmB, spec.DownArmBRot);
            arr[2]  = Move(arr[2],  handB,  spec.HandBRot);
            arr[3]  = Move(arr[3],  thighB, spec.ThighBRot);
            arr[4]  = Move(arr[4],  crusB,  spec.CrusBRot);
            arr[5]  = Move(arr[5],  footB,  spec.FootBRot);
            arr[6]  = Move(arr[6],  dt,     spec.DownTorsoRot);
            arr[7]  = Move(arr[7],  ut,     spec.UpTorsoRot);
            arr[8]  = Move(arr[8],  tail,   spec.TailRot);
            arr[9]  = Move(arr[9],  thighF, spec.ThighFRot);
            arr[10] = Move(arr[10], crusF,  spec.CrusFRot);
            arr[11] = Move(arr[11], footF,  spec.FootFRot);
            arr[12] = Move(arr[12], upArmF, spec.UpArmFRot);
            arr[13] = Move(arr[13], dnArmF, spec.DownArmFRot);
            arr[14] = Move(arr[14], handF,  spec.HandFRot);
            arr[19] = Move(arr[19], head,   spec.HeadRot);
            arr[20] = Move(arr[20], head,   spec.HeadRot);
            return arr;
        }

        private static FkPoseSpec GetPoseSpec(PoseKind pose)
        {
            switch (pose)
            {
                case PoseKind.MenuMilky:
                    // 原版 back15milky：端坐低头、双手水平前捧电台、大尾高翘
                    return new FkPoseSpec
                    {
                        HipX = -3f, HipY = 5f,
                        DownTorsoRot = -2f, UpTorsoRot = -6f, HeadRot = -22f, TailRot = -28f,
                        ThighFRot = 96f, CrusFRot = -16f, FootFRot = 58f,
                        ThighBRot = 88f, CrusBRot = -20f, FootBRot = 54f,
                        UpArmFRot = -16f, DownArmFRot = 88f, HandFRot = 96f,
                        UpArmBRot = 8f, DownArmBRot = 96f, HandBRot = 102f,
                        WingRotOffset = 18f, FlipWhole = false,
                    };
                case PoseKind.MenuDune:
                    // 原版 back15dune：对称深蹲前倾、双爪自然抬至胸前下巴处
                    return new FkPoseSpec
                    {
                        HipX = -2f, HipY = 6f,
                        DownTorsoRot = -16f, UpTorsoRot = -20f, HeadRot = -4f, TailRot = 10f,
                        ThighFRot = 108f, CrusFRot = -22f, FootFRot = 26f,
                        ThighBRot = 92f, CrusBRot = -30f, FootBRot = 20f,
                        UpArmFRot = 10f, DownArmFRot = 122f, HandFRot = 130f,
                        UpArmBRot = 22f, DownArmBRot = 128f, HandBRot = 134f,
                        WingRotOffset = 10f, FlipWhole = false,
                    };
                case PoseKind.SelectExperiment:
                    // 原版 Char1：整身镜像面向左侧、微躬身双手前探、双脚齐平站稳
                    return new FkPoseSpec
                    {
                        HipX = 0f, HipY = -2f,
                        DownTorsoRot = -16f, UpTorsoRot = -24f, HeadRot = -10f, TailRot = 12f,
                        ThighFRot = 42f, CrusFRot = -32f, FootFRot = 14f,
                        ThighBRot = -22f, CrusBRot = -58f, FootBRot = -6f,
                        UpArmFRot = -4f, DownArmFRot = 76f, HandFRot = 80f,
                        UpArmBRot = 22f, DownArmBRot = 90f, HandBRot = 92f,
                        WingRotOffset = 0f, FlipWhole = true,
                    };
                case PoseKind.SelectMilky:
                    // 原版 Char2：面向右侧、挺拔优雅立姿、前手轻抬近下巴、大尾高翘
                    return new FkPoseSpec
                    {
                        HipX = 0f, HipY = -3f,
                        DownTorsoRot = -6f, UpTorsoRot = -10f, HeadRot = -4f, TailRot = -32f,
                        ThighFRot = 28f, CrusFRot = -24f, FootFRot = 12f,
                        ThighBRot = -12f, CrusBRot = -44f, FootBRot = 2f,
                        UpArmFRot = 4f, DownArmFRot = 114f, HandFRot = 122f,
                        UpArmBRot = -20f, DownArmBRot = 46f, HandBRot = 56f,
                        WingRotOffset = 16f, FlipWhole = false,
                    };
                case PoseKind.SelectDune:
                    // 原版 Char3：面向右侧、高大挺胸宽步、双臂自然低垂微曲前探
                    return new FkPoseSpec
                    {
                        HipX = 0f, HipY = -4f,
                        DownTorsoRot = -16f, UpTorsoRot = -22f, HeadRot = 4f, TailRot = 6f,
                        ThighFRot = 48f, CrusFRot = -26f, FootFRot = 14f,
                        ThighBRot = -30f, CrusBRot = -64f, FootBRot = -8f,
                        UpArmFRot = -16f, DownArmFRot = 18f, HandFRot = 10f,
                        UpArmBRot = 10f, DownArmBRot = 36f, HandBRot = 24f,
                        WingRotOffset = -4f, FlipWhole = false,
                    };
                case PoseKind.MenuExperiment:
                default:
                    // 原版 back15：低坐抱膝、双脚平放岩面、温和仰望洞口
                    return new FkPoseSpec
                    {
                        HipX = -3f, HipY = 6f,
                        DownTorsoRot = -8f, UpTorsoRot = -14f, HeadRot = 20f, TailRot = 4f,
                        ThighFRot = 126f, CrusFRot = -18f, FootFRot = 58f,
                        ThighBRot = 116f, CrusBRot = -22f, FootBRot = 54f,
                        UpArmFRot = -18f, DownArmFRot = 54f, HandFRot = 42f,
                        UpArmBRot = -2f, DownArmBRot = 68f, HandBRot = 56f,
                        WingRotOffset = 14f, FlipWhole = false,
                    };
            }
        }

        private static Vector2 LocalToWorld(float rotDeg, float lx, float ly)
        {
            float rad = -rotDeg * Mathf.Deg2Rad;
            float c = Mathf.Cos(rad);
            float s = Mathf.Sin(rad);
            return new Vector2(lx * c - ly * s, lx * s + ly * c);
        }

        private static Vector2 PlaceSegment(Vector2 joint, float rotDeg, float proxX, float proxY, float distX, float distY, out Vector2 endJoint)
        {
            Vector2 center = joint - LocalToWorld(rotDeg, proxX, proxY);
            endJoint = center + LocalToWorld(rotDeg, distX, distY);
            return center;
        }

        private static Vector2 PlaceSegmentEnd(Vector2 joint, float rotDeg, float proxX, float proxY)
        {
            return joint - LocalToWorld(rotDeg, proxX, proxY);
        }

        private static float NormalizeDeg(float deg)
        {
            float r = deg % 360f;
            return r < 0f ? r + 360f : r;
        }

        private static SkinPreviewRenderer.Entry Move(SkinPreviewRenderer.Entry e, Vector2 pos, float rot)
        {
            e.X = Mathf.RoundToInt(pos.x);
            e.Y = Mathf.RoundToInt(pos.y);
            e.Rotation = NormalizeDeg(rot);
            return e;
        }

        /// <summary>按指定姿态、物种与眼睛帧组装角色 RGBA8（左上原点），自动兼容 baseSizes.json 高清比例与翅膀/配件配置。</summary>
        internal static AssembledBuffer Assemble(
            string skinId,
            int charType,
            PoseKind pose,
            string eyeLemma,
            SkinSyncSettings settings)
        {
            var result = new AssembledBuffer { MinX = int.MaxValue, MinY = int.MaxValue, MaxX = -1, MaxY = -1 };
            string skinDir = SkinPathResolver.GetSkinDir(skinId);
            if (string.IsNullOrEmpty(skinDir) || !Directory.Exists(skinDir)) return result;

            int ct = Mathf.Clamp(charType, 0, 2);
            Dictionary<string, Vector2Int> baseSizes = BaseSizesLoader.Load(skinId);
            var pixelCache = new Dictionary<string, SkinPreviewRenderer.Pixels>(StringComparer.OrdinalIgnoreCase);

            // 若皮肤含高清部位（实图尺寸 >= 基准尺寸 1.5 倍），升采样到 2x 画布以保留高清像素细节
            int canvasScale = DetectHdSkin(skinDir, baseSizes, pixelCache) ? 2 : 1;
            int cw = LogicalCanvasW * canvasScale;
            int ch = LogicalCanvasH * canvasScale;
            var canvas = new byte[cw * ch * 4];

            var poseEntries = BuildPoseEntries(pose, "experiment" + (string.IsNullOrEmpty(eyeLemma) ? "EyeOpen" : eyeLemma),
                out float wingRotOffset, out bool flipWhole);
            var wings = SkinPreviewRenderer.LoadWings(skinDir);
            var entries = new List<SkinPreviewRenderer.Entry>(poseEntries);

            // 计算 UpTorso 相对默认站姿的位移，确保所有姿态下翅膀都紧贴背部
            int torsoDx = poseEntries[7].X - SkinPreviewRenderer.DefaultAssembly[7].X;
            int torsoDy = poseEntries[7].Y - SkinPreviewRenderer.DefaultAssembly[7].Y;

            string accPath = Path.Combine(skinDir, "accessories.json");
            var accList = AccessoryConfigLoader.Load(accPath);
            var accById = new Dictionary<string, AccessoryConfigLoader.Entry>(StringComparer.Ordinal);
            foreach (var a in accList)
            {
                if (a == null || string.IsNullOrEmpty(a.Id)) continue;
                var ov = settings != null ? settings.GetAccessoryOverride(skinId, a.Id) : null;
                if (!(ov?.Enabled ?? a.Enabled)) continue;
                accById[a.Id] = a;

                if (SkinPreviewRenderer.AccessoryParentByLimb.TryGetValue(a.Limb ?? "", out int pIdx) && pIdx < poseEntries.Length)
                {
                    var parent = poseEntries[pIdx];
                    entries.Add(new SkinPreviewRenderer.Entry
                    {
                        PartName = "__acc:" + a.Id,
                        Cat = SkinPreviewRenderer.Category.Accessories,
                        X = parent.X,
                        Y = parent.Y,
                        Rotation = parent.Rotation + (ov?.Rotation ?? a.Rotation),
                        ZOrder = parent.ZOrder + (ov?.ZOrder ?? a.ZOrder),
                        FlipX = parent.FlipX,
                    });
                }

                if (a.SecondaryLimbs != null)
                {
                    for (int i = 0; i < a.SecondaryLimbs.Count; i++)
                    {
                        var sec = a.SecondaryLimbs[i];
                        if (sec == null) continue;
                        if (!SkinPreviewRenderer.AccessoryParentByLimb.TryGetValue(sec.Limb ?? "", out int sIdx) || sIdx >= poseEntries.Length) continue;
                        var sp = poseEntries[sIdx];
                        entries.Add(new SkinPreviewRenderer.Entry
                        {
                            PartName = "__acc:" + a.Id + "#" + i.ToString(CultureInfo.InvariantCulture),
                            Cat = SkinPreviewRenderer.Category.Accessories,
                            X = sp.X,
                            Y = sp.Y,
                            Rotation = sp.Rotation + sec.Rotation,
                            ZOrder = sp.ZOrder + sec.ZOrder,
                            FlipX = sp.FlipX,
                        });
                    }
                }
            }

            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e.Cat != SkinPreviewRenderer.Category.Wings) continue;
                if (!wings.TryGetValue(e.PartName, out var wp)) continue;
                bool isUpper = e.PartName == "wingUL" || e.PartName == "wingUR";
                e.X = isUpper ? wp.X + torsoDx : wp.X;
                e.Y = isUpper ? wp.Y + torsoDy : wp.Y;
                e.Rotation = isUpper ? wp.Rotation + wingRotOffset : wp.Rotation;
                e.ZOrder = wp.ZOrder;
                entries[i] = e;
            }

            (int rootX, int rootY, float rootRot, float halfH)? upL = null;
            (int rootX, int rootY, float rootRot, float halfH)? upR = null;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e.Cat != SkinPreviewRenderer.Category.Wings) continue;
                if (e.PartName != "wingUL" && e.PartName != "wingUR") continue;
                var px = LoadNormalizedPart(skinDir, "Wings", e.PartName, baseSizes, canvasScale, pixelCache);
                if (px.W == 0) continue;
                float logicalHalfH = (px.H / (float)canvasScale) * 0.5f;
                var anchor = (e.X, e.Y, e.Rotation, logicalHalfH);
                if (e.PartName == "wingUL") upL = anchor;
                else upR = anchor;
            }

            entries.Sort((a, b) => a.ZOrder.CompareTo(b.ZOrder));

            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry.Cat == SkinPreviewRenderer.Category.Accessories)
                {
                    DrawAccessory(canvas, cw, ch, canvasScale, entry, poseEntries, accById, skinId, skinDir, settings, baseSizes, pixelCache);
                    continue;
                }

                int effX = entry.X;
                int effY = entry.Y;
                float effRot = entry.Rotation;

                if (entry.Cat == SkinPreviewRenderer.Category.Wings && (entry.PartName == "wingDL" || entry.PartName == "wingDR"))
                {
                    var anchor = entry.PartName == "wingDL" ? upL : upR;
                    if (anchor.HasValue)
                    {
                        var a = anchor.Value;
                        float localX = entry.X;
                        float localY = a.halfH + entry.Y;
                        float rad = -a.rootRot * Mathf.Deg2Rad;
                        float c = Mathf.Cos(rad), s = Mathf.Sin(rad);
                        effX = a.rootX + Mathf.RoundToInt(localX * c - localY * s);
                        effY = a.rootY + Mathf.RoundToInt(localX * s + localY * c);
                        effRot = a.rootRot + entry.Rotation;
                    }
                }

                char side = entry.ZOrder >= 0 ? 'F' : 'B';
                string catDir = SkinPreviewRenderer.CategoryDir(entry.Cat);
                string resolvedName = ResolveSpeciesAwarePartName(skinDir, catDir, entry.PartName, ct, side);
                if (string.IsNullOrEmpty(resolvedName)) continue;

                var pix = LoadNormalizedPart(skinDir, catDir, resolvedName, baseSizes, canvasScale, pixelCache);
                if (pix.W == 0) continue;

                int cx = cw / 2 + effX * canvasScale;
                int cy = ch / 2 + effY * canvasScale;
                SkinPreviewRenderer.BlitWithRotation(canvas, cw, ch, pix.Rgba, pix.W, pix.H, cx, cy, effRot, entry.FlipX);

                if (canvasScale == 1)
                {
                    SkinPreviewZones.Render(canvas, cw, ch, skinDir, catDir, resolvedName,
                        pix.W, pix.H, cx, cy, effRot, entry.FlipX, 0f);
                }
            }

            if (flipWhole)
            {
                FlipHorizontal(canvas, cw, ch);
            }

            result.W = cw;
            result.H = ch;
            result.Rgba = canvas;
            ComputeOpaqueBounds(ref result);
            return result;
        }

        private static void FlipHorizontal(byte[] rgba, int w, int h)
        {
            int half = w / 2;
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < half; x++)
                {
                    int a = (row + x) * 4;
                    int b = (row + (w - 1 - x)) * 4;
                    for (int k = 0; k < 4; k++)
                    {
                        byte tmp = rgba[a + k];
                        rgba[a + k] = rgba[b + k];
                        rgba[b + k] = tmp;
                    }
                }
            }
        }

        private static void DrawAccessory(
            byte[] canvas, int cw, int ch, int canvasScale,
            SkinPreviewRenderer.Entry entry,
            SkinPreviewRenderer.Entry[] poseEntries,
            Dictionary<string, AccessoryConfigLoader.Entry> accById,
            string skinId, string skinDir,
            SkinSyncSettings settings,
            Dictionary<string, Vector2Int> baseSizes,
            Dictionary<string, SkinPreviewRenderer.Pixels> pixelCache)
        {
            string raw = entry.PartName;
            if (string.IsNullOrEmpty(raw) || !raw.StartsWith("__acc:", StringComparison.Ordinal)) return;
            raw = raw.Substring(6);

            AccessoryConfigLoader.Entry acc = null;
            int secIdx = -1;
            int hash = raw.LastIndexOf('#');
            if (hash > 0 && int.TryParse(raw.Substring(hash + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedIdx))
            {
                string cand = raw.Substring(0, hash);
                if (accById.TryGetValue(cand, out var candAcc)
                    && candAcc?.SecondaryLimbs != null
                    && parsedIdx >= 0 && parsedIdx < candAcc.SecondaryLimbs.Count)
                {
                    acc = candAcc;
                    secIdx = parsedIdx;
                }
            }
            if (acc == null && !accById.TryGetValue(raw, out acc)) return;
            if (acc == null) return;

            string sprite;
            int offX, offY;
            float parentRot = entry.Rotation;
            if (secIdx >= 0)
            {
                var sec = acc.SecondaryLimbs[secIdx];
                if (sec == null) return;
                sprite = sec.Sprite;
                offX = sec.OffX;
                offY = sec.OffY;
                if (SkinPreviewRenderer.AccessoryParentByLimb.TryGetValue(sec.Limb ?? "", out int spIdx) && spIdx < poseEntries.Length)
                    parentRot = poseEntries[spIdx].Rotation;
            }
            else
            {
                var ov = settings != null ? settings.GetAccessoryOverride(skinId, acc.Id) : null;
                sprite = acc.Sprite;
                offX = ov?.OffX ?? acc.OffX;
                offY = ov?.OffY ?? acc.OffY;
                if (SkinPreviewRenderer.AccessoryParentByLimb.TryGetValue(acc.Limb ?? "", out int pIdx) && pIdx < poseEntries.Length)
                    parentRot = poseEntries[pIdx].Rotation;
            }
            if (string.IsNullOrEmpty(sprite)) return;

            var pix = LoadNormalizedPart(skinDir, "Accessories", sprite, baseSizes, canvasScale, pixelCache);
            if (pix.W == 0) return;

            float rad = -parentRot * Mathf.Deg2Rad;
            float c = Mathf.Cos(rad), s = Mathf.Sin(rad);
            float dx = offX * c - offY * s;
            float dy = offX * s + offY * c;
            int cx = cw / 2 + Mathf.RoundToInt((entry.X + dx) * canvasScale);
            int cy = ch / 2 + Mathf.RoundToInt((entry.Y + dy) * canvasScale);
            SkinPreviewRenderer.BlitWithRotation(canvas, cw, ch, pix.Rgba, pix.W, pix.H, cx, cy, entry.Rotation, entry.FlipX);

            if (canvasScale == 1)
            {
                SkinPreviewZones.Render(canvas, cw, ch, skinDir, "Accessories", sprite,
                    pix.W, pix.H, cx, cy, entry.Rotation, entry.FlipX, 0f);
            }
        }

        private static string ResolveSpeciesAwarePartName(string skinDir, string catDir, string defaultName, int charType, char side)
        {
            string dir = Path.Combine(skinDir, catDir);
            if (!Directory.Exists(dir)) return null;

            string lemma = defaultName.StartsWith("experiment", StringComparison.Ordinal)
                ? defaultName.Substring("experiment".Length)
                : defaultName;

            var candidates = new List<string>(10);
            string pref = SpeciesPrefixes[Mathf.Clamp(charType, 0, 2)];

            // 1. 优先匹配目标物种（含前/后侧后缀与原版 Milky 特例名）
            AddSidedAndPlain(candidates, pref + lemma, lemma, side);
            if (charType == 1)
            {
                if (lemma == "UpTorso") AddSidedAndPlain(candidates, "milkytorso", lemma, side);
                else if (lemma == "DownArm") AddSidedAndPlain(candidates, "mildownarm", lemma, side);
            }

            // 2. 回退到默认 Experiment 与通用部位名
            if (charType != 0) AddSidedAndPlain(candidates, "experiment" + lemma, lemma, side);
            AddSidedAndPlain(candidates, lemma, lemma, side);

            // 3. 特殊眼部帧缺失时平滑回退到 EyeOpen，HeadBack 缺失回退 Head
            if (lemma.StartsWith("Eye", StringComparison.Ordinal) && lemma != "EyeOpen")
            {
                candidates.Add(pref + "EyeOpen");
                candidates.Add("experimentEyeOpen");
                candidates.Add("EyeOpen");
            }
            else if (lemma == "HeadBack")
            {
                candidates.Add(pref + "Head");
                candidates.Add("experimentHead");
                candidates.Add("Head");
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                string name = candidates[i];
                if (File.Exists(Path.Combine(dir, name + ".png"))) return name;
            }
            return null;
        }

        private static void AddSidedAndPlain(List<string> list, string baseName, string lemma, char side)
        {
            bool supportsSide = lemma == "UpArm" || lemma == "DownArm" || lemma == "Thigh" || lemma == "Crus" || lemma == "Foot";
            if (supportsSide && (side == 'F' || side == 'B'))
            {
                list.Add(baseName + side);
            }
            list.Add(baseName);
        }

        private static SkinPreviewRenderer.Pixels LoadNormalizedPart(
            string skinDir, string catDir, string partName,
            Dictionary<string, Vector2Int> baseSizes, int canvasScale,
            Dictionary<string, SkinPreviewRenderer.Pixels> cache)
        {
            string key = catDir + "/" + partName + "@" + canvasScale;
            if (cache.TryGetValue(key, out var cached)) return cached;

            string fullPath = Path.Combine(skinDir, catDir, partName + ".png");
            var raw = SkinPreviewRenderer.LoadPng(fullPath);
            if (raw.W == 0 || raw.H == 0)
            {
                cache[key] = raw;
                return raw;
            }

            int targetW = raw.W * canvasScale;
            int targetH = raw.H * canvasScale;
            if (TryLookupBaseSize(baseSizes, catDir, partName, out Vector2Int bs) && bs.x > 0 && bs.y > 0)
            {
                targetW = bs.x * canvasScale;
                targetH = bs.y * canvasScale;
            }

            SkinPreviewRenderer.Pixels finalPx = (raw.W == targetW && raw.H == targetH)
                ? raw
                : ResampleNearest(raw, targetW, targetH);
            cache[key] = finalPx;
            return finalPx;
        }

        private static bool DetectHdSkin(
            string skinDir,
            Dictionary<string, Vector2Int> baseSizes,
            Dictionary<string, SkinPreviewRenderer.Pixels> cache)
        {
            if (baseSizes == null || baseSizes.Count == 0) return false;
            string headPath = Path.Combine(skinDir, "Head", "experimentHeadBack.png");
            if (!File.Exists(headPath)) headPath = Path.Combine(skinDir, "Head", "experimentHead.png");
            if (!File.Exists(headPath)) return false;
            string name = Path.GetFileNameWithoutExtension(headPath);
            if (!TryLookupBaseSize(baseSizes, "Head", name, out Vector2Int bs) || bs.x <= 0) return false;

            var raw = SkinPreviewRenderer.LoadPng(headPath);
            if (raw.W == 0) return false;
            cache["Head/" + name + "@1"] = raw;
            return raw.W >= Mathf.RoundToInt(bs.x * 1.5f);
        }

        private static bool TryLookupBaseSize(Dictionary<string, Vector2Int> baseSizes, string catDir, string partName, out Vector2Int size)
        {
            size = default;
            if (baseSizes == null) return false;
            return baseSizes.TryGetValue(catDir + "/" + partName, out size)
                || baseSizes.TryGetValue(partName, out size);
        }

        private static SkinPreviewRenderer.Pixels ResampleNearest(SkinPreviewRenderer.Pixels src, int dstW, int dstH)
        {
            dstW = Math.Max(1, dstW);
            dstH = Math.Max(1, dstH);
            var dst = new byte[dstW * dstH * 4];
            for (int y = 0; y < dstH; y++)
            {
                int sy = Math.Min(src.H - 1, (y * src.H) / dstH);
                for (int x = 0; x < dstW; x++)
                {
                    int sx = Math.Min(src.W - 1, (x * src.W) / dstW);
                    int s = (sy * src.W + sx) * 4;
                    int d = (y * dstW + x) * 4;
                    dst[d] = src.Rgba[s];
                    dst[d + 1] = src.Rgba[s + 1];
                    dst[d + 2] = src.Rgba[s + 2];
                    dst[d + 3] = src.Rgba[s + 3];
                }
            }
            return new SkinPreviewRenderer.Pixels { W = dstW, H = dstH, Rgba = dst };
        }

        private static void ComputeOpaqueBounds(ref AssembledBuffer buf)
        {
            int minX = buf.W, minY = buf.H, maxX = -1, maxY = -1;
            for (int y = 0; y < buf.H; y++)
            {
                int row = y * buf.W;
                for (int x = 0; x < buf.W; x++)
                {
                    if (buf.Rgba[(row + x) * 4 + 3] < 24) continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
            buf.MinX = minX;
            buf.MinY = minY;
            buf.MaxX = maxX;
            buf.MaxY = maxY;
        }
    }
}
