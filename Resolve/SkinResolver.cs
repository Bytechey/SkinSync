using System;
using System.Collections.Generic;
using SkinSyncMod.Character;
using UnityEngine;

namespace SkinSyncMod.Resolve
{
    /// <summary>按当前角色原名、去前缀通用名、部位语义键与跨角色同名部位四层顺序解析皮肤贴图。</summary>
    internal static class SkinResolver
    {
        // 长前缀优先，避免 mil 抢先截断 milky；用于处理 Milky 全小写及 Dune 非驼峰原生贴图名。
        private static readonly string[] LowerSpeciesPrefixes = { "experiment", "milky", "dune", "mil" };

        /// <summary>保持 5 参旧签名兼容，内部转发至带部位键提示的 6 参重载。</summary>
        internal static ResolveOutcome ResolveByName(
            string gameSpriteName,
            Dictionary<string, Sprite> skin,
            int currentCharType,
            char side,
            bool isRight)
        {
            return ResolveByName(gameSpriteName, skin, currentCharType, side, isRight, null);
        }

        /// <summary>根据游戏原贴图名与可选部位键提示在皮肤字典中查找替代贴图，未命中返回 Miss。</summary>
        internal static ResolveOutcome ResolveByName(
            string gameSpriteName,
            Dictionary<string, Sprite> skin,
            int currentCharType,
            char side,
            bool isRight,
            string partKeyHint)
        {
            if (string.IsNullOrEmpty(gameSpriteName) || skin == null || skin.Count == 0)
                return ResolveOutcome.Miss();

            // Layer 1 (Native)：原生贴图名、Dune *Alt 去 Alt 回退与 Milky 非常规原生别名。
            if (TryFindNativeOrAlias(skin, gameSpriteName, side, isRight, out Sprite hit, out string hitKey))
                return Make(hit, hitKey, ResolveOrigin.Native, currentCharType);

            // Layer 2 (GenericStripped)：剥掉角色前缀（兼容驼峰与 Milky/Dune 全小写），
            // 让无前缀通用名（如 UpArm / Hand / UpTorso / HeadBack）在原生名未命中时适配全部角色。
            if (TryFindStrippedGeneric(skin, gameSpriteName, side, isRight, out hit, out hitKey))
                return Make(hit, hitKey, ResolveOrigin.GenericStripped, currentCharType);

            // Layer 3 (Generic)：按部位语义键（优先采用调用方提供的精确肢体名，如 UpArmB / HandB）查通用名。
            bool foundInCatalog = CharacterCatalog.TryFindPartBySpriteName(gameSpriteName, out string catalogPartKey, out int ownerCharType);
            string partKey = !string.IsNullOrEmpty(partKeyHint) ? partKeyHint : catalogPartKey;
            if (!foundInCatalog) ownerCharType = currentCharType;
            if (string.IsNullOrEmpty(partKey)) return ResolveOutcome.Miss();

            string genericPartBase = StripTrailingSideIfMatching(partKey, side);
            if (SidedSpriteLookup.TryFind(skin, genericPartBase, side, isRight, out hit, out hitKey))
                return Make(hit, hitKey, ResolveOrigin.Generic, currentCharType);

            // Layer 4 (CrossCharacter)：两遍分离，确保精确跨角色原生名优先于另一角色的去前缀通用名。
            var profiles = CharacterCatalog.All;
            for (int i = 0; i < profiles.Count; i++)
            {
                CharacterProfile other = profiles[i];
                if (other == null || other.CharType == ownerCharType) continue;

                PartBinding binding = other.Find(partKey);
                if (binding == null || string.IsNullOrEmpty(binding.SpriteName) || binding.SpriteName == gameSpriteName)
                    continue;

                if (TryFindNativeOrAlias(skin, binding.SpriteName, side, isRight, out hit, out hitKey))
                    return Make(hit, hitKey, ResolveOrigin.CrossCharacter, other.CharType);
            }

            for (int i = 0; i < profiles.Count; i++)
            {
                CharacterProfile other = profiles[i];
                if (other == null || other.CharType == ownerCharType) continue;

                PartBinding binding = other.Find(partKey);
                if (binding == null || string.IsNullOrEmpty(binding.SpriteName) || binding.SpriteName == gameSpriteName)
                    continue;

                if (TryFindStrippedGeneric(skin, binding.SpriteName, side, isRight, out hit, out hitKey))
                    return Make(hit, hitKey, ResolveOrigin.GenericStripped, currentCharType);
            }

            return ResolveOutcome.Miss();
        }

        /// <summary>尝试命中原生名、Dune *Alt 剥除 Alt 后的侧向基名，以及 Milky 非常规原生别名。</summary>
        private static bool TryFindNativeOrAlias(
            Dictionary<string, Sprite> skin,
            string spriteName,
            char side,
            bool isRight,
            out Sprite hit,
            out string hitKey)
        {
            if (SidedSpriteLookup.TryFind(skin, spriteName, side, isRight, out hit, out hitKey))
                return true;

            // Dune 后侧四肢原图为 *Alt（如 duneUpArmAlt），当皮肤包仅提供 duneUpArm 或 duneUpArmF/B 时剥 Alt 回退。
            if (spriteName.Length > 3 && spriteName.EndsWith("Alt", StringComparison.OrdinalIgnoreCase))
            {
                string withoutAlt = spriteName.Substring(0, spriteName.Length - 3);
                if (SidedSpriteLookup.TryFind(skin, withoutAlt, side, isRight, out hit, out hitKey))
                    return true;
            }

            if (spriteName.Equals("milkytorso", StringComparison.OrdinalIgnoreCase))
            {
                return SidedSpriteLookup.TryFind(skin, "milkyUpTorso", side, isRight, out hit, out hitKey);
            }
            if (spriteName.Equals("mildownarm", StringComparison.OrdinalIgnoreCase))
            {
                return SidedSpriteLookup.TryFind(skin, "milkyDownArm", side, isRight, out hit, out hitKey);
            }

            hit = null;
            hitKey = null;
            return false;
        }

        /// <summary>先走驼峰前缀剥离，未触发时回退全小写物种前缀剥离，并补齐 Alt 与末尾 F/B 回退。</summary>
        private static bool TryFindStrippedGeneric(
            Dictionary<string, Sprite> skin,
            string spriteName,
            char side,
            bool isRight,
            out Sprite hit,
            out string hitKey)
        {
            if (TryStripCharacterPrefix(spriteName, out string camelStripped))
            {
                return TryFindStrippedCandidate(skin, camelStripped, side, isRight, out hit, out hitKey);
            }

            if (TryStripLowerSpeciesPrefix(spriteName, out string lowerStripped))
            {
                if (TryFindStrippedCandidate(skin, lowerStripped, side, isRight, out hit, out hitKey))
                    return true;

                // milkytorso 剥去 milky 后仅剩 torso，无前缀通用包里上躯干通常命名为 UpTorso。
                if (spriteName.Equals("milkytorso", StringComparison.OrdinalIgnoreCase))
                {
                    return SidedSpriteLookup.TryFind(skin, "UpTorso", side, isRight, out hit, out hitKey);
                }
            }

            hit = null;
            hitKey = null;
            return false;
        }

        private static bool TryFindStrippedCandidate(
            Dictionary<string, Sprite> skin,
            string candidate,
            char side,
            bool isRight,
            out Sprite hit,
            out string hitKey)
        {
            // 与 Layer 3 一致：先剥去与 side 一致的末尾 F/B，确保朝右时 R_Hand 优先于 HandF 且不拼出 HandFF/HandBB。
            string lookupBase = StripTrailingSideIfMatching(candidate, side);
            if (SidedSpriteLookup.TryFind(skin, lookupBase, side, isRight, out hit, out hitKey))
                return true;

            if (lookupBase.Length > 3 && lookupBase.EndsWith("Alt", StringComparison.OrdinalIgnoreCase))
            {
                string noAlt = lookupBase.Substring(0, lookupBase.Length - 3);
                if (SidedSpriteLookup.TryFind(skin, noAlt, side, isRight, out hit, out hitKey))
                    return true;
            }

            hit = null;
            hitKey = null;
            return false;
        }

        /// <summary>若名称末尾已带与 side 一致的 F/B 侧向后缀（长度至少 4，避免误伤短词），剥去后缀以防拼出 UpArmFF/HandBB。</summary>
        private static string StripTrailingSideIfMatching(string name, char side)
        {
            if ((side == 'F' || side == 'B')
                && name.Length >= 4
                && char.ToUpperInvariant(name[name.Length - 1]) == side)
            {
                return name.Substring(0, name.Length - 1);
            }
            return name;
        }

        /// <summary>
        /// 剥离原生 sprite 名前面的小写角色前缀：<c>experimentHeadBack</c> → <c>HeadBack</c>。
        /// 只剥"开头连续小写字母、且剥完以大写字母开头"的前缀，不写死具体角色名。
        /// </summary>
        private static bool TryStripCharacterPrefix(string spriteName, out string stripped)
        {
            stripped = null;

            int i = 0;
            while (i < spriteName.Length && char.IsLower(spriteName[i])) i++;
            if (i == 0 || i >= spriteName.Length) return false;
            if (!char.IsUpper(spriteName[i])) return false;

            stripped = spriteName.Substring(i);
            return stripped.Length >= 3;
        }

        /// <summary>当原图名全小写（如 Milky 的 milkyuparm/mildownarm 或 Dune 的 duneeyelockedin）时按已知物种前缀剥离。</summary>
        private static bool TryStripLowerSpeciesPrefix(string spriteName, out string stripped)
        {
            stripped = null;
            for (int i = 0; i < LowerSpeciesPrefixes.Length; i++)
            {
                string prefix = LowerSpeciesPrefixes[i];
                if (spriteName.Length - prefix.Length >= 3
                    && spriteName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    stripped = spriteName.Substring(prefix.Length);
                    return true;
                }
            }
            return false;
        }

        private static ResolveOutcome Make(Sprite sprite, string matchedKey, ResolveOrigin origin, int ownerCharType)
        {
            return new ResolveOutcome
            {
                Sprite = sprite,
                SpriteName = matchedKey,
                Origin = origin,
                OwnerCharType = origin == ResolveOrigin.CrossCharacter ? ownerCharType : -1,
            };
        }
    }
}
