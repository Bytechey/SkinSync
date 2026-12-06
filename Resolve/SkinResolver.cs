using System.Collections.Generic;
using SkinSyncMod.Character;
using UnityEngine;

namespace SkinSyncMod.Resolve
{
    /// <summary>按当前角色名、通用部位键与其他角色同名部位三层顺序解析皮肤贴图。</summary>
    internal static class SkinResolver
    {
        /// <summary>根据游戏原贴图名在皮肤字典中查找替代贴图，未命中返回 Miss。</summary>
        internal static ResolveOutcome ResolveByName(
            string gameSpriteName,
            Dictionary<string, Sprite> skin,
            int currentCharType,
            char side,
            bool isRight)
        {
            if (string.IsNullOrEmpty(gameSpriteName) || skin == null || skin.Count == 0)
                return ResolveOutcome.Miss();

            Sprite hit = SidedSpriteLookup.Find(skin, gameSpriteName, side, isRight);
            if (hit != null) return Make(hit, ResolveOrigin.Native, currentCharType);

            // 通用名回退：剥掉角色名前缀（experiment / dune / milky …），
            // 让 "HeadBack.png" 这类角色无关命名也能命中，一套图适配全部角色。
            // 排在原生名之后，所以包里同时存在两种命名时仍以原生名为准。
            if (TryStripCharacterPrefix(gameSpriteName, out string genericName))
            {
                hit = SidedSpriteLookup.Find(skin, genericName, side, isRight);
                if (hit != null) return Make(hit, ResolveOrigin.GenericStripped, currentCharType);
            }

            if (!CharacterCatalog.TryFindPartBySpriteName(gameSpriteName, out string partKey, out int ownerCharType))
                return ResolveOutcome.Miss();

            if (!string.IsNullOrEmpty(partKey))
            {
                hit = SidedSpriteLookup.Find(skin, partKey, side, isRight);
                if (hit != null) return Make(hit, ResolveOrigin.Generic, currentCharType);
            }

            var profiles = CharacterCatalog.All;
            for (int i = 0; i < profiles.Count; i++)
            {
                CharacterProfile other = profiles[i];
                if (other == null || other.CharType == ownerCharType) continue;

                PartBinding binding = other.Find(partKey);
                if (binding == null || binding.SpriteName == gameSpriteName) continue;

                hit = SidedSpriteLookup.Find(skin, binding.SpriteName, side, isRight);
                if (hit != null) return Make(hit, ResolveOrigin.CrossCharacter, other.CharType);
            }

            return ResolveOutcome.Miss();
        }

        /// <summary>
        /// 剥离原生 sprite 名前面的小写角色前缀：<c>experimentHeadBack</c> → <c>HeadBack</c>。
        /// </summary>
        /// <remarks>
        /// 只剥"开头连续小写字母、且剥完以大写字母开头"的前缀，
        /// 因此 <c>HeadBack</c>（本来就没有前缀）不会被误剥，
        /// 而 <c>duneUpTorso</c>、<c>milkyHead</c> 都能得到通用名。
        /// 不写死具体角色名，游戏新增角色同样适用。
        /// </remarks>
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

        private static ResolveOutcome Make(Sprite sprite, ResolveOrigin origin, int ownerCharType)
        {
            return new ResolveOutcome
            {
                Sprite = sprite,
                SpriteName = sprite.name,
                Origin = origin,
                OwnerCharType = origin == ResolveOrigin.CrossCharacter ? ownerCharType : -1,
            };
        }
    }
}
