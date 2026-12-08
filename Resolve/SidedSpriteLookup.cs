using System.Collections.Generic;
using UnityEngine;

namespace SkinSyncMod.Resolve
{
    /// <summary>按角色左右朝向（R_ 前缀）与前后侧（F/B 后缀）优先级查找贴图。</summary>
    internal static class SidedSpriteLookup
    {
        internal static Sprite Find(Dictionary<string, Sprite> dict, string baseName, char side, bool isRight)
            => TryFind(dict, baseName, side, isRight, out Sprite hit, out _) ? hit : null;

        /// <summary>按左右朝向与前后侧优先级查找贴图并返回命中的字典键，避免额外触发 Unity 原生属性调用。</summary>
        internal static bool TryFind(
            Dictionary<string, Sprite> dict,
            string baseName,
            char side,
            bool isRight,
            out Sprite sprite,
            out string matchedKey)
        {
            sprite = null;
            matchedKey = null;
            if (dict == null || string.IsNullOrEmpty(baseName)) return false;

            bool hasSide = side == 'F' || side == 'B';

            if (isRight)
            {
                if (hasSide && TryHit(dict, "R_" + baseName + side, out sprite, out matchedKey)) return true;
                if (TryHit(dict, "R_" + baseName, out sprite, out matchedKey)) return true;
            }
            if (hasSide && TryHit(dict, baseName + side, out sprite, out matchedKey)) return true;
            if (TryHit(dict, baseName, out sprite, out matchedKey)) return true;

            if (hasSide)
            {
                char opposite = side == 'F' ? 'B' : 'F';
                if (isRight && TryHit(dict, "R_" + baseName + opposite, out sprite, out matchedKey)) return true;
                if (TryHit(dict, baseName + opposite, out sprite, out matchedKey)) return true;
            }
            return false;
        }

        private static bool TryHit(Dictionary<string, Sprite> dict, string key, out Sprite sprite, out string matchedKey)
        {
            // 使用 Unity 重载判活（sprite != null），防止已 Destroy 的悬空引用提前截断低优先级回退。
            if (dict.TryGetValue(key, out sprite) && sprite != null)
            {
                matchedKey = key;
                return true;
            }
            sprite = null;
            matchedKey = null;
            return false;
        }
    }
}
