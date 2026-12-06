using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SkinSyncMod
{
    /// <summary>
    /// 从皮肤包的 experimentHeadBack / experimentUpTorso 两张贴图里提取毛色色盘，供爆毛粒子随机取色。
    /// </summary>
    /// <remarks>
    /// 取色流程：跳过半透明与近白/近黑像素（描边、高光、透明留白），
    /// 余下像素按每通道保留 3 位做桶化统计，取出现次数最多的若干桶，用桶内均值作为代表色。
    ///
    /// 贴图查找是容错的：字典 key 可能是 `experimentHeadBack`、`experimentHeadBack.png`
    /// 或 `Head/experimentHeadBack.png`，依次尝试精确、忽略大小写、按文件名主干匹配。
    /// 两张指定贴图都缺失时退回"对该皮肤字典里其余贴图采样"，保证小体量皮肤也能染色。
    ///
    /// 每个皮肤第一次构建时会打一组完整日志（字典规模、每张图命中情况、最终色盘），
    /// 之后走缓存不再刷屏；缓存 key 带 charType，<see cref="Invalidate"/> 会按皮肤前缀整体清掉。
    /// </remarks>
    internal static class FurPaletteExtractor
    {
        /// <summary>色盘最多返回几种颜色。</summary>
        internal const int MaxColors = 6;

        /// <summary>调试开关：排查结束后置 false 即静音，不影响染色逻辑。</summary>
        internal static bool DebugEnabled = false;

        private const byte MinAlpha = 160;
        private const int BucketShift = 5;
        private const int MinValidPixels = 32;

        /// <summary>兜底采样时最多读取多少张贴图，避免大皮肤包卡顿。</summary>
        private const int FallbackSpriteLimit = 12;

        /// <summary>角色档案解析失败时退回的默认源贴图（实验体命名）。</summary>
        private static readonly string[] DefaultSources = { "experimentHeadBack", "experimentUpTorso" };

        private static readonly Dictionary<string, Color[]> _cache = new Dictionary<string, Color[]>(StringComparer.Ordinal);

        /// <summary>清空缓存；传 skinId 时只清该皮肤。</summary>
        internal static void Invalidate(string skinId = null)
        {
            if (string.IsNullOrEmpty(skinId)) _cache.Clear();
            else _cache.Remove(skinId);
        }

        /// <summary>
        /// 在皮肤应用完成时预先算好色盘并缓存，避免等到爆毛那一刻才做 GPU 回读。
        /// </summary>
        /// <remarks>
        /// 回读需要临时 RenderTexture 与 ReadPixels，本质是一次同步 GPU 停顿。
        /// 放在"换皮肤"这种低频且用户已经预期有加载的时刻，比放在爆毛瞬间安全得多
        /// —— 后者可能正好落在渲染流程中间，既可能干扰 RenderTexture.active，也会造成掉帧。
        /// 缓存未命中时补丁仍会走即时计算兜底，所以这里失败不影响功能。
        /// </remarks>
        internal static void Warm(string skinId, int charType = -1)
        {
            if (string.IsNullOrEmpty(skinId)) return;
            if (_cache.ContainsKey(skinId)) return;

            Color[] palette = TryGetPalette(skinId, charType);
            if (palette != null) Log($"预热完成 {skinId}：{palette.Length} 色");
        }

        /// <summary>取指定皮肤的毛色色盘；取不到返回 null。</summary>
        internal static Color[] TryGetPalette(string skinId, int charType = -1)
        {
            if (string.IsNullOrEmpty(skinId))
            {
                Log("TryGetPalette: skinId 为空，跳过");
                return null;
            }

            // 缓存按皮肤名索引：一张皮肤只属于一个角色，charType 只影响源贴图选择，不进 key，
            // 这样"预热时用默认源、使用时带 charType"也能命中同一份结果。
            if (_cache.TryGetValue(skinId, out Color[] cached))
            {
                Verbose($"TryGetPalette: {skinId} 命中缓存（{(cached == null ? "null，已知不可用" : cached.Length + " 色")}）");
                return cached;
            }

            Color[] palette = null;
            try { palette = Build(skinId, charType); }
            catch (Exception ex) { ModLog.Warning("FurPaletteExtractor: 提取毛色失败：" + ex); }

            _cache[skinId] = palette;
            return palette;
        }

        private static Color[] Build(string skinId, int charType)
        {
            Dictionary<string, Sprite> sprites = SkinApplier.GetSpriteDict(skinId);
            if (sprites == null || sprites.Count == 0)
            {
                Log($"Build({skinId}): 取不到 sprite 字典 —— 该皮肤可能尚未应用，或 SkinApplier 缓存里没有叫 {skinId} 的条目");
                return null;
            }

            string[] wanted = ResolveSourceNames(charType);
            if (wanted == null || wanted.Length == 0)
            {
                Log($"Build({skinId}): charType={charType} 未能从角色档案解析出部位贴图，退回默认实验体命名");
                wanted = DefaultSources;
            }
            else
            {
                Log($"Build({skinId}): charType={charType} 由角色档案解析出源贴图 {string.Join(", ", wanted)}");
            }

            var counts = new Dictionary<int, int>();
            var sums = new Dictionary<int, long[]>();
            int valid = 0;
            int matched = 0;

            for (int i = 0; i < wanted.Length; i++)
            {
                if (!TryFindSprite(sprites, wanted[i], out Sprite sprite, out string matchedKey))
                {
                    Log($"Build({skinId}): 未找到贴图 {wanted[i]}");
                    continue;
                }

                matched++;
                Accumulate(sprites, sprite, wanted[i], matchedKey, counts, sums, ref valid);
            }

            // 兜底一：跨角色使用时（如 dune 皮肤穿在 experiment 身上），按身体 charType 解析出的
            // 名字在皮肤字典里并不存在。此时直接在字典键里按关键词找，效果等价且与角色无关。
            if (matched == 0)
            {
                string headKey = FindDictKeyByKeyword(sprites, "HeadBack") ?? FindDictKeyByKeyword(sprites, "Head");
                string torsoKey = FindDictKeyByKeyword(sprites, "UpTorso") ?? FindDictKeyByKeyword(sprites, "Torso");

                if (headKey != null)
                {
                    Log($"Build({skinId}): 按角色档案未命中，改在皮肤字典里按关键词找到 {headKey}");
                    matched++;
                    Accumulate(sprites, sprites[headKey], headKey, headKey, counts, sums, ref valid);
                }
                if (torsoKey != null && torsoKey != headKey)
                {
                    matched++;
                    Accumulate(sprites, sprites[torsoKey], torsoKey, torsoKey, counts, sums, ref valid);
                }
            }

            // 兜底二：连关键词也没有，就对整皮肤采样。
            if (matched == 0)
            {
                Log($"Build({skinId}): 指定贴图都缺失，改用整皮肤采样兜底；字典共 {sprites.Count} 个 sprite");
                int used = 0;
                foreach (var kv in sprites)
                {
                    if (kv.Value == null) continue;
                    if (used++ >= FallbackSpriteLimit) break;
                    Accumulate(sprites, kv.Value, kv.Key, kv.Key, counts, sums, ref valid);
                }
                matched = 1;
            }

            if (valid < MinValidPixels || counts.Count == 0)
            {
                Log($"Build({skinId}): 有效像素 {valid} 不足（阈值 {MinValidPixels}），认为没有可用毛色。"
                    + "若接近阈值说明贴图大量透明或接近纯白/纯黑，可调低 MinValidPixels / MinAlpha。");
                return null;
            }

            var buckets = new List<KeyValuePair<int, int>>(counts);
            buckets.Sort((a, b) => b.Value.CompareTo(a.Value));

            int take = Mathf.Min(MaxColors, buckets.Count);
            var result = new List<Color>(take);
            var hex = new StringBuilder();
            for (int i = 0; i < take; i++)
            {
                int bucket = buckets[i].Key;
                int n = buckets[i].Value;
                long[] acc = sums[bucket];
                var color = new Color(acc[0] / (float)n / 255f, acc[1] / (float)n / 255f, acc[2] / (float)n / 255f, 1f);
                result.Add(color);
                hex.Append(ColorUtility.ToHtmlStringRGB(color)).Append('(').Append(n).Append(") ");
            }

            Log($"Build({skinId}): 有效像素 {valid}，桶 {counts.Count} 个，取前 {take} 色 → {hex}");
            return result.Count >= 2 ? result.ToArray() : null;
        }

        /// <summary>按 charType 从角色档案里反查"后脑"与"上躯干"的真实贴图名。</summary>
        /// <remarks>
        /// 不写死 experiment / dune / milky 三张表：CharacterCatalog 在运行时扫描游戏 prefab，
        /// 每个角色同一部位的真实 sprite 名各不相同（experimentHeadBack / duneHeadBack / …），
        /// 用关键词在档案里查比手工维护更稳，游戏新增角色也不用改代码。
        /// 优先取"以关键词结尾"的条目（如 experimentHeadBack 之于 HeadBack），再退化为包含匹配。
        /// </remarks>
        private static string[] ResolveSourceNames(int charType)
        {
            Character.CharacterProfile profile;
            try { profile = Character.CharacterCatalog.ForCharType(charType); }
            catch (Exception ex)
            {
                Log($"ResolveSourceNames: 读取角色档案失败 {ex.Message}");
                return null;
            }

            if (profile == null)
            {
                Log($"ResolveSourceNames: 没有 charType={charType} 的角色档案");
                return null;
            }

            string head = FindNameByKeyword(profile, "HeadBack") ?? FindNameByKeyword(profile, "Head");
            string torso = FindNameByKeyword(profile, "UpTorso") ?? FindNameByKeyword(profile, "Torso");

            var names = new List<string>(2);
            if (!string.IsNullOrEmpty(head)) names.Add(head);
            if (!string.IsNullOrEmpty(torso) && torso != head) names.Add(torso);

            return names.Count > 0 ? names.ToArray() : null;
        }

        /// <summary>在角色的肢体与表情绑定里按关键词找 sprite 名：先找结尾匹配，再找包含匹配。</summary>
        private static string FindNameByKeyword(Character.CharacterProfile profile, string keyword)
        {
            string contains = null;

            foreach (var kv in profile.Limbs)
            {
                string name = kv.Value != null ? kv.Value.SpriteName : null;
                if (string.IsNullOrEmpty(name)) continue;
                if (name.EndsWith(keyword, StringComparison.OrdinalIgnoreCase)) return name;
                if (contains == null && name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0) contains = name;
            }

            foreach (var kv in profile.Faces)
            {
                string name = kv.Value != null ? kv.Value.SpriteName : null;
                if (string.IsNullOrEmpty(name)) continue;
                if (name.EndsWith(keyword, StringComparison.OrdinalIgnoreCase)) return name;
                if (contains == null && name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0) contains = name;
            }

            return contains;
        }

        /// <summary>在皮肤字典的键里按关键词找：先找结尾匹配，再找包含匹配。</summary>
        private static string FindDictKeyByKeyword(Dictionary<string, Sprite> sprites, string keyword)
        {
            string contains = null;
            foreach (var kv in sprites)
            {
                if (kv.Value == null) continue;
                string stem = System.IO.Path.GetFileNameWithoutExtension(kv.Key);
                if (stem.EndsWith(keyword, StringComparison.OrdinalIgnoreCase)) return kv.Key;
                if (contains == null && stem.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0) contains = kv.Key;
            }
            return contains;
        }

        /// <summary>把一张贴图的可读像素累加进桶统计。</summary>
        private static void Accumulate(Dictionary<string, Sprite> sprites, Sprite sprite, string label, string matchedKey,
            Dictionary<int, int> counts, Dictionary<int, long[]> sums, ref int valid)
        {
            if (sprite == null)
            {
                Log($"  {label}：sprite 为 null");
                return;
            }

            Texture2D tex = sprite.texture;
            if (tex == null)
            {
                Log($"  {label}（key={matchedKey}）：texture 为 null");
                return;
            }
            if (!TryReadPixels(tex, out Color32[] pixels, out string how))
            {
                Log($"  {label}（key={matchedKey}）：无法读取像素 —— {how}");
                return;
            }
            if (pixels == null || pixels.Length == 0)
            {
                Log($"  {label}（key={matchedKey}）：像素为空");
                return;
            }

            // 精灵可能来自图集，只取它自己那一块；非图集时就是整张图。
            int tw = tex.width, th = tex.height;
            int x0 = 0, y0 = 0, x1 = tw, y1 = th;
            try
            {
                Rect tr = sprite.textureRect;
                x0 = Mathf.Clamp(Mathf.RoundToInt(tr.x), 0, tw - 1);
                y0 = Mathf.Clamp(Mathf.RoundToInt(tr.y), 0, th - 1);
                x1 = Mathf.Clamp(Mathf.RoundToInt(tr.xMax), x0 + 1, tw);
                y1 = Mathf.Clamp(Mathf.RoundToInt(tr.yMax), y0 + 1, th);
            }
            catch { x0 = 0; y0 = 0; x1 = tw; y1 = th; }

            int before = valid;
            int transparent = 0, neutral = 0;
            for (int y = y0; y < y1; y++)
            {
                int row = y * tw;
                for (int x = x0; x < x1; x++)
                {
                    Color32 c = pixels[row + x];
                    if (c.a < MinAlpha) { transparent++; continue; }
                    if (IsNearNeutral(c)) { neutral++; continue; }

                    int bucket = ((c.r >> BucketShift) << 6) | ((c.g >> BucketShift) << 3) | (c.b >> BucketShift);
                    counts.TryGetValue(bucket, out int n);
                    counts[bucket] = n + 1;

                    if (!sums.TryGetValue(bucket, out long[] acc))
                    {
                        acc = new long[3];
                        sums[bucket] = acc;
                    }
                    acc[0] += c.r;
                    acc[1] += c.g;
                    acc[2] += c.b;
                    valid++;
                }
            }

            Log($"  {label}（key={matchedKey}）{tex.width}x{tex.height}，取像素方式 {how}：有效 {valid - before}，透明 {transparent}，近白/近黑 {neutral}");
        }

        /// <summary>
        /// 读取纹理像素；纹理不可读时通过 RenderTexture 做一次 GPU 回读。
        /// </summary>
        /// <remarks>
        /// 皮肤 PNG 通常以 <c>Apply(updateMipmaps, makeNoLongerReadable: true)</c> 上传，
        /// 上传后 CPU 侧副本被释放，isReadable 为 false，GetPixels32 会直接失败。
        /// 因此这里退化为：Blit 到临时 RenderTexture → ReadPixels 到临时 Texture2D → 取像素 → 销毁临时对象。
        /// 这是唯一能在不修改贴图导入设置的前提下拿到颜色的办法。
        /// </remarks>
        private static bool TryReadPixels(Texture2D tex, out Color32[] pixels, out string how)
        {
            pixels = null;

            if (tex.isReadable)
            {
                try
                {
                    pixels = tex.GetPixels32();
                    how = "直接读取";
                    return pixels != null && pixels.Length > 0;
                }
                catch (Exception ex)
                {
                    how = "直接读取失败：" + ex.Message;
                    return false;
                }
            }

            RenderTexture previous = RenderTexture.active;
            RenderTexture rt = null;
            Texture2D copy = null;
            try
            {
                rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;

                copy = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0f, 0f, tex.width, tex.height), 0, 0);
                copy.Apply(false, false);

                pixels = copy.GetPixels32();
                how = "RenderTexture 回读";
                return pixels != null && pixels.Length > 0;
            }
            catch (Exception ex)
            {
                how = "RenderTexture 回读失败：" + ex.Message;
                return false;
            }
            finally
            {
                RenderTexture.active = previous;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (copy != null) UnityEngine.Object.Destroy(copy);
            }
        }

        /// <summary>容错查找 sprite：精确 → 忽略大小写 → 按文件名主干。</summary>
        private static bool TryFindSprite(Dictionary<string, Sprite> sprites, string want, out Sprite sprite, out string matchedKey)
        {
            sprite = null;
            matchedKey = null;

            if (sprites.TryGetValue(want, out sprite) && sprite != null)
            {
                matchedKey = want;
                return true;
            }

            foreach (var kv in sprites)
            {
                if (string.Equals(kv.Key, want, StringComparison.OrdinalIgnoreCase) && kv.Value != null)
                {
                    sprite = kv.Value;
                    matchedKey = kv.Key;
                    return true;
                }
            }

            foreach (var kv in sprites)
            {
                if (kv.Value == null) continue;
                string stem = System.IO.Path.GetFileNameWithoutExtension(kv.Key);
                if (string.Equals(stem, want, StringComparison.OrdinalIgnoreCase))
                {
                    sprite = kv.Value;
                    matchedKey = kv.Key;
                    return true;
                }
            }

            Log($"  未命中 {want}；字典候选：" + DescribeKeys(sprites));
            return false;
        }

        /// <summary>列出与 experiment/head/torso 相关的 key，便于确认真实命名格式。</summary>
        private static string DescribeKeys(Dictionary<string, Sprite> sprites)
        {
            var sb = new StringBuilder();
            int shown = 0;
            foreach (string key in sprites.Keys)
            {
                string lower = key.ToLowerInvariant();
                if (lower.IndexOf("experiment", StringComparison.Ordinal) < 0
                    && lower.IndexOf("head", StringComparison.Ordinal) < 0
                    && lower.IndexOf("torso", StringComparison.Ordinal) < 0)
                {
                    continue;
                }

                if (shown > 0) sb.Append(", ");
                sb.Append(key);
                if (++shown >= 10) break;
            }

            if (shown == 0)
            {
                int n = 0;
                foreach (string key in sprites.Keys)
                {
                    if (n > 0) sb.Append(", ");
                    sb.Append(key);
                    if (++n >= 10) break;
                }
                sb.Append($"（无实验体关键词，以上为前 {n} 个 key，共 {sprites.Count} 个）");
            }

            return sb.ToString();
        }

        private static bool IsNearNeutral(Color32 c)
        {
            if (c.r > 235 && c.g > 235 && c.b > 235) return true;
            if (c.r < 20 && c.g < 20 && c.b < 20) return true;
            return false;
        }

        internal static void Log(string message)
        {
            if (!DebugEnabled) return;
            ModLog.Info("[FurTuft] " + message);
        }

        /// <summary>重复调用才用的低价值日志；只在 DebugEnabled 下输出，Release 构建会被整体移除。</summary>
        internal static void Verbose(string message)
        {
            if (!DebugEnabled) return;
            ModLog.Debug("[FurTuft] " + message);
        }

        /// <summary>强制重建并打全日志（每次调用都会真正重算，不走缓存）。</summary>
        internal static void DumpDiagnostics(string skinId, int charType = -1)
        {
            Log($"=== 诊断 {skinId} (charType={charType}) ===");
            _cache.Clear();
            Color[] palette = TryGetPalette(skinId, charType);
            Log(palette == null ? "结果：null（不会染色）" : $"结果：{palette.Length} 色");
        }
    }
}
