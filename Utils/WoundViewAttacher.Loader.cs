using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace SkinSyncMod
{
    internal static partial class WoundViewAttacher
    {
        private static WoundSkinData GetOrLoad(string skinID)
        {
            if (string.IsNullOrEmpty(skinID) || _emptySkins.Contains(skinID)) return null;
            if (_skinCache.TryGetValue(skinID, out WoundSkinData cached)) return cached;

            var data = new WoundSkinData();
            string skinDir = SkinPathResolver.GetSkinDir(skinID);
            if (!string.IsNullOrEmpty(skinDir) && Directory.Exists(skinDir))
            {
                data.BaseSizes = BaseSizesLoader.Load(skinID);
                LoadFromDisk(skinDir, data);
            }
            else
            {
                LoadFromMemoryPack(skinID, data);
            }

            if (data.OwnedSprites.Count == 0)
            {
                _emptySkins.Add(skinID);
                return null;
            }

            _skinCache[skinID] = data;
            return data;
        }

        private static void LoadFromDisk(string skinDir, WoundSkinData data)
        {
            IReadOnlyList<string> files = SkinPathResolver.GetSkinFiles(skinDir);
            if (files == null || files.Count == 0) return;

            for (int i = 0; i < files.Count; i++)
            {
                string file = files[i];
                if (!IsPngSpriteCandidate(file)) continue;
                string rel = MakeRelativePath(skinDir, file);
                if (!IsWoundViewRelPath(rel)) continue;
                TryBuildSprite(rel, file, null, data);
            }

            for (int i = 0; i < files.Count; i++)
            {
                string file = files[i];
                if (!IsPngSpriteCandidate(file)) continue;
                string rel = MakeRelativePath(skinDir, file);
                if (IsWoundViewRelPath(rel)) continue;
                string name = Path.GetFileNameWithoutExtension(file);
                if (!KnownWoundSpriteNames.Contains(name)) continue;
                TryBuildSprite(rel, file, null, data);
            }
        }

        private static bool IsPngSpriteCandidate(string path)
            => !string.IsNullOrEmpty(path)
            && path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            && !path.EndsWith(".zones.png", StringComparison.OrdinalIgnoreCase);

        private static string MakeRelativePath(string baseDir, string fullPath)
            => WoundViewThemeApplier.MakeRelativePath(baseDir, fullPath);

        private static int DetectSpeciesSubdir(string relPath)
            => WoundViewThemeApplier.DetectSpeciesSubdir(relPath);

        private static void LoadFromMemoryPack(string skinID, WoundSkinData data)
        {
            var pack = SkinPackCodec.GetInMemory(skinID);
            if (pack == null) return;

            foreach (var kv in pack)
            {
                if (kv.Key.EndsWith("baseSizes.json", StringComparison.OrdinalIgnoreCase))
                {
                    data.BaseSizes = BaseSizesLoader.ParseContent(Encoding.UTF8.GetString(kv.Value));
                }
            }

            foreach (var kv in pack)
            {
                if (!IsPngSpriteCandidate(kv.Key) || !IsWoundViewRelPath(kv.Key)) continue;
                TryBuildSprite(kv.Key, null, kv.Value, data);
            }

            foreach (var kv in pack)
            {
                if (!IsPngSpriteCandidate(kv.Key) || IsWoundViewRelPath(kv.Key)) continue;
                string name = Path.GetFileNameWithoutExtension(kv.Key);
                if (!KnownWoundSpriteNames.Contains(name)) continue;
                TryBuildSprite(kv.Key, null, kv.Value, data);
            }
        }

        internal static bool IsInsideWoundViewSubdir(string baseDir, string fullPath)
        {
            string rel = MakeRelativePath(baseDir, fullPath);
            return IsWoundViewRelPath(rel);
        }

        internal static bool IsWoundViewRelPath(string relPath)
        {
            if (string.IsNullOrEmpty(relPath)) return false;
            string norm = relPath.Replace('\\', '/');
            return norm.StartsWith("WoundView/", StringComparison.OrdinalIgnoreCase)
                || norm.IndexOf("/WoundView/", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void TryBuildSprite(string relPath, string diskPath, byte[] rawBytes, WoundSkinData data)
        {
            string spriteName = Path.GetFileNameWithoutExtension(relPath);
            if (string.IsNullOrEmpty(spriteName)) return;

            int species = DetectSpeciesSubdir(relPath);
            Dictionary<string, Sprite> targetDict = species >= 0 ? data.SpeciesSprites[species] : data.Sprites;
            if (targetDict.ContainsKey(spriteName)) return;

            byte[] bytes = rawBytes;
            if (bytes == null)
            {
                try { bytes = File.ReadAllBytes(diskPath); }
                catch { return; }
            }
            if (bytes == null || bytes.Length == 0) return;
            if (!SkinPackCodec.IsPngDimensionsSafe(bytes, spriteName)) return;

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                hideFlags = HideFlags.HideAndDontSave,
            };
            try
            {
                if (!ImageConversion.LoadImage(tex, bytes))
                {
                    UnityEngine.Object.Destroy(tex);
                    return;
                }
            }
            catch
            {
                UnityEngine.Object.Destroy(tex);
                return;
            }

            var sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), PIXELS_PER_UNIT);
            sprite.name = spriteName;
            sprite.hideFlags = HideFlags.HideAndDontSave;

            targetDict[spriteName] = sprite;
            data.OwnedSprites.Add(sprite);
            _customSprites.Add(sprite);
            if (HasColorPixels(tex))
            {
                data.ColoredSprites.Add(sprite);
            }
            // 必须在完成彩色像素扫描后再释放 CPU 可读副本，否则 GetPixels32 会因不可读失败。
            tex.Apply(false, makeNoLongerReadable: true);
        }

        private static bool HasColorPixels(Texture2D tex)
        {
            Color32[] pixels = tex.GetPixels32();
            for (int i = 0; i < pixels.Length; i++)
            {
                Color32 p = pixels[i];
                if (p.a < 128) continue;
                if (p.r != p.g || p.g != p.b) return true;
            }
            return false;
        }

        private static void RestoreViewsUsing(WoundSkinData retired)
        {
            if (retired == null || retired.OwnedSprites.Count == 0) return;
            var set = new HashSet<Sprite>(retired.OwnedSprites);
            List<WoundView> views = CollectActiveViews();
            for (int i = 0; i < views.Count; i++)
            {
                WoundView view = views[i];
                if (view == null) continue;
                bool touched = false;
                foreach (Image img in view.GetComponentsInChildren<Image>(true))
                {
                    if (img != null && img.sprite != null && set.Contains(img.sprite)) { touched = true; break; }
                }
                if (!touched)
                {
                    foreach (SpriteRenderer sr in view.GetComponentsInChildren<SpriteRenderer>(true))
                    {
                        if (sr != null && sr.sprite != null && set.Contains(sr.sprite)) { touched = true; break; }
                    }
                }
                if (touched) ApplyWithData(view, view.body, null, null, false, out _, out _);
            }
        }

        private static void DestroyData(WoundSkinData data)
        {
            if (data == null) return;
            for (int i = 0; i < data.OwnedSprites.Count; i++)
            {
                Sprite sp = data.OwnedSprites[i];
                if (sp == null) continue;
                _customSprites.Remove(sp);
                if (sp.texture != null) UnityEngine.Object.Destroy(sp.texture);
                UnityEngine.Object.Destroy(sp);
            }
        }
    }
}
