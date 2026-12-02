using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SkinSyncMod
{
    /// <summary>按当前说话 Body 归属解析皮肤自定义语音字幕、暂停语录、口齿扭曲字符与字幕颜色。</summary>
    internal static class DialogueResolver
    {
        private static readonly Stack<Body> SpeakerStack = new Stack<Body>(8);
        private static readonly Dictionary<int, Color> OrigTalkerColors = new Dictionary<int, Color>();
        private static readonly FieldInfo TalkerTextField = AccessTools.Field(typeof(Talker), "text");

        private static bool _togetherSpeakerResolved;
        private static FieldInfo _togetherSpeakerField;

        private static bool _tmpColorResolved;
        private static PropertyInfo _tmpColorProp;

        internal struct DistortionGuard
        {
            public bool ReplacedFullMouth;
            public char[] OrigFullMouth;
            public bool ReplacedUnderwater;
            public char[] OrigUnderwater;
        }

        internal static bool IsFeatureEnabled()
        {
            var cfg = SkinSync.Settings;
            return cfg != null && cfg.ReplaceCharacterDialogue.Value;
        }

        internal static bool PushSpeaker(Body body)
        {
            if (body == null) return false;
            SpeakerStack.Push(body);
            return true;
        }

        internal static void PopSpeaker(bool pushed)
        {
            if (pushed && SpeakerStack.Count > 0)
            {
                SpeakerStack.Pop();
            }
        }

        /// <summary>清空台词配置缓存与过期颜色基线，并按当前设置刷新场景内所有玩家 Talker 颜色。</summary>
        internal static void InvalidateAndRefresh(bool clearConfigCache = true)
        {
            if (clearConfigCache) DialogueConfigLoader.Invalidate(null);
            RefreshAllTalkerColors();
        }

        internal static void OnSceneChanged()
        {
            SpeakerStack.Clear();
            OrigTalkerColors.Clear();
        }

        /// <summary>为无参 Locale.GetCharacter(key) 解析当前说话 Body 对应的皮肤自定义台词列表。</summary>
        internal static List<string> ResolveForCurrentSpeaker(string key, List<string> vanillaLines)
        {
            if (!IsFeatureEnabled() || string.IsNullOrEmpty(key)) return null;

            Body speaker = ResolveActiveSpeakerBody();
            if (speaker == null) return null;

            string skinId = ResolveSkinIdForBody(speaker);
            if (string.IsNullOrEmpty(skinId)) return null;

            var cfg = DialogueConfigLoader.Load(skinId);
            if (cfg == null) return null;

            return DialogueConfigLoader.ResolveLines(cfg, key, speaker.charType, Locale.currentLangName, vanillaLines);
        }

        /// <summary>为暂停界面的 Locale.GetPauseQuote(type) 解析当前本地皮肤自定义暂停语录。</summary>
        internal static string ResolvePauseQuote(string type)
        {
            if (!IsFeatureEnabled() || string.IsNullOrEmpty(type)) return null;
            if (SkinSync.Settings != null && SkinSync.Settings.VanillaSkinForSelf.Value) return null;

            Body localBody = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            string skinId = localBody != null
                ? ResolveSkinIdForBody(localBody)
                : (SkinSync.Settings != null ? SkinSync.Settings.CurrentSkin.Value : null);
            if (string.IsNullOrEmpty(skinId)) return null;

            var cfg = DialogueConfigLoader.Load(skinId);
            var list = DialogueConfigLoader.ResolvePauseQuotes(cfg, type, Locale.currentLangName);
            if (list == null || list.Count == 0) return null;

            return list[UnityEngine.Random.Range(0, list.Count)];
        }

        /// <summary>在 Talker.Talk 执行期间按需临时切换口齿不清/水下替换字符集，并同步维护字幕颜色。</summary>
        internal static DistortionGuard EnterTalk(Talker talker)
        {
            var guard = default(DistortionGuard);
            if (talker == null || talker.body == null) return guard;

            DialogueConfigLoader.Config cfg = null;
            if (IsFeatureEnabled())
            {
                string skinId = ResolveSkinIdForBody(talker.body);
                if (!string.IsNullOrEmpty(skinId))
                {
                    cfg = DialogueConfigLoader.Load(skinId);
                }
            }

            ApplyTalkerColor(talker, cfg?.TextColor);

            if (cfg == null) return guard;

            // 提前完成原版字符池初始化，防止首次进入 Talker.Start 覆盖自定义字符
            EnsureVanillaCharsInitialized();

            if (cfg.FullMouthChars != null && cfg.FullMouthChars.Length > 0)
            {
                guard.OrigFullMouth = Talker.fullMouthChars;
                Talker.fullMouthChars = cfg.FullMouthChars;
                guard.ReplacedFullMouth = true;
            }
            if (cfg.UnderwaterChars != null && cfg.UnderwaterChars.Length > 0)
            {
                guard.OrigUnderwater = Talker.underwaterChars;
                Talker.underwaterChars = cfg.UnderwaterChars;
                guard.ReplacedUnderwater = true;
            }
            return guard;
        }

        internal static void ExitTalk(DistortionGuard guard)
        {
            if (guard.ReplacedFullMouth) Talker.fullMouthChars = guard.OrigFullMouth;
            if (guard.ReplacedUnderwater) Talker.underwaterChars = guard.OrigUnderwater;
        }

        internal static void RefreshTalkerColorForBody(Body body)
        {
            if (body == null) return;
            Talker talker = body.GetComponentInChildren<Talker>(true);
            if (talker == null) return;

            Color? target = null;
            if (IsFeatureEnabled())
            {
                string skinId = ResolveSkinIdForBody(body);
                if (!string.IsNullOrEmpty(skinId))
                {
                    target = DialogueConfigLoader.Load(skinId)?.TextColor;
                }
            }
            ApplyTalkerColor(talker, target);
        }

        internal static void RefreshAllTalkerColors()
        {
            Talker[] all;
            try { all = UnityEngine.Object.FindObjectsOfType<Talker>(); }
            catch { return; }

            bool enabled = IsFeatureEnabled();
            for (int i = 0; i < all.Length; i++)
            {
                var talker = all[i];
                if (talker == null || talker.body == null) continue;
                Color? target = null;
                if (enabled)
                {
                    string skinId = ResolveSkinIdForBody(talker.body);
                    if (!string.IsNullOrEmpty(skinId))
                    {
                        target = DialogueConfigLoader.Load(skinId)?.TextColor;
                    }
                }
                ApplyTalkerColor(talker, target);
            }
        }

        private static Body ResolveActiveSpeakerBody()
        {
            while (SpeakerStack.Count > 0)
            {
                var top = SpeakerStack.Peek();
                if (top != null) return top;
                SpeakerStack.Pop();
            }

            Body togetherSpeaker = TryGetTogetherSpeaker();
            if (togetherSpeaker != null) return togetherSpeaker;

            return PlayerCamera.main != null ? PlayerCamera.main.body : null;
        }

        private static string ResolveSkinIdForBody(Body body)
        {
            if (body == null) return null;
            string active = SkinApplier.GetActiveSkinForBody(body);
            if (!string.IsNullOrEmpty(active)) return active;

            // 开局首帧（如 seeGravel/wakeup）可能早于 Update 内的持久化套皮，本地角色且未强制原版时回退当前配置皮肤
            var settings = SkinSync.Settings;
            if (settings == null || settings.VanillaSkinForSelf.Value) return null;
            if (!SkinApplier.IsLocalCharacter(body.gameObject)) return null;
            return settings.CurrentSkin.Value;
        }

        private static Body TryGetTogetherSpeaker()
        {
            if (!SkinSync.TogetherInstalled) return null;
            if (!_togetherSpeakerResolved)
            {
                _togetherSpeakerResolved = true;
                try
                {
                    var type = AccessTools.TypeByName("Together.SpeechCharContext");
                    if (type != null)
                    {
                        _togetherSpeakerField = AccessTools.Field(type, "speaker");
                    }
                }
                catch { }
            }
            if (_togetherSpeakerField == null) return null;
            try { return _togetherSpeakerField.GetValue(null) as Body; }
            catch { return null; }
        }

        private static void EnsureVanillaCharsInitialized()
        {
            if (Talker.updatedChars) return;
            try
            {
                Talker.updatedChars = true;
                Talker.fullMouthChars = Locale.GetOther("fullmouthchars").ToCharArray();
                Talker.underwaterChars = Locale.GetOther("underwaterchars").ToCharArray();
            }
            catch { }
        }

        private static void ApplyTalkerColor(Talker talker, Color? customColor)
        {
            if (talker == null || TalkerTextField == null) return;
            object tmp = TalkerTextField.GetValue(talker);
            if (tmp == null || (tmp is UnityEngine.Object uo && uo == null)) return;
            if (!_tmpColorResolved)
            {
                _tmpColorResolved = true;
                _tmpColorProp = tmp.GetType().GetProperty("color", BindingFlags.Public | BindingFlags.Instance);
            }
            if (_tmpColorProp == null || !_tmpColorProp.CanRead || !_tmpColorProp.CanWrite) return;

            int id = talker.GetInstanceID();
            try
            {
                if (customColor.HasValue)
                {
                    if (!OrigTalkerColors.ContainsKey(id) && _tmpColorProp.GetValue(tmp, null) is Color orig)
                    {
                        OrigTalkerColors[id] = orig;
                    }
                    _tmpColorProp.SetValue(tmp, customColor.Value, null);
                }
                else if (OrigTalkerColors.TryGetValue(id, out Color orig))
                {
                    _tmpColorProp.SetValue(tmp, orig, null);
                    OrigTalkerColors.Remove(id);
                }
            }
            catch { }
        }
    }
}
