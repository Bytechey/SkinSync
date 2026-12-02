using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace SkinSyncMod.Patches
{
    /// <summary>拦截无参 Locale.GetCharacter(key) 的最终结果，在单机与 Together 联机补丁之后按说话 Body 覆写自定义台词。</summary>
    [HarmonyPatch(typeof(Locale), nameof(Locale.GetCharacter), new[] { typeof(string) })]
    internal static class LocaleGetCharacterDialoguePatch
    {
        // Priority.Last 确保在 Together 的 Locale_GetCharacter_Speaker_MultiplayerPatch 之后运行，且即使 Prefix 短路仍会执行 Postfix
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(string str, ref List<string> __result)
        {
            var overridden = DialogueResolver.ResolveForCurrentSpeaker(str, __result);
            if (overridden != null && overridden.Count > 0)
            {
                __result = overridden;
            }
        }
    }

    /// <summary>按当前本地皮肤 dialogue.json 中的 pauseQuotes 覆写暂停界面语录。</summary>
    [HarmonyPatch(typeof(Locale), nameof(Locale.GetPauseQuote), new[] { typeof(string) })]
    internal static class LocaleGetPauseQuoteDialoguePatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(string type, ref string __result)
        {
            string overridden = DialogueResolver.ResolvePauseQuote(type);
            if (!string.IsNullOrEmpty(overridden))
            {
                __result = overridden;
            }
        }
    }

    /// <summary>在 Talker 自动触发与进食/呕吐等事件期间标记当前说话 Body，隔离多角色与商人 NPC。</summary>
    [HarmonyPatch]
    internal static class TalkerSpeakerScopePatch
    {
        private static readonly string[] ScopedMethods =
        {
            "Update",
            nameof(Talker.EatGood),
            nameof(Talker.EatMediocre),
            nameof(Talker.EatBad),
            nameof(Talker.RefuseEat),
            nameof(Talker.TalkGlass),
            nameof(Talker.Vomit),
            nameof(Talker.VomitBlood),
        };

        private static IEnumerable<MethodBase> TargetMethods()
        {
            for (int i = 0; i < ScopedMethods.Length; i++)
            {
                var m = AccessTools.Method(typeof(Talker), ScopedMethods[i]);
                if (m != null) yield return m;
            }
        }

        private static void Prefix(Talker __instance, ref bool __state)
        {
            __state = __instance != null && DialogueResolver.PushSpeaker(__instance.body);
        }

        private static Exception Finalizer(Exception __exception, bool __state)
        {
            DialogueResolver.PopSpeaker(__state);
            return __exception;
        }
    }

    /// <summary>在 Talker.SayWakeUp 延迟协程每次步进期间绑定说话 Body，保证苏醒台词不串台。</summary>
    [HarmonyPatch(typeof(Talker), nameof(Talker.SayWakeUp))]
    internal static class TalkerSayWakeUpScopePatch
    {
        private static void Postfix(Talker __instance, ref IEnumerator __result)
        {
            if (__instance == null || __instance.body == null || __result == null) return;
            __result = WrapEnumerator(__instance.body, __result);
        }

        private static IEnumerator WrapEnumerator(Body body, IEnumerator inner)
        {
            while (true)
            {
                bool hasNext;
                bool pushed = DialogueResolver.PushSpeaker(body);
                try
                {
                    hasNext = inner.MoveNext();
                }
                finally
                {
                    DialogueResolver.PopSpeaker(pushed);
                }
                if (!hasNext) yield break;
                yield return inner.Current;
            }
        }
    }

    /// <summary>在 Talker.Talk 执行期间压入 Body 上下文、临时切换口齿/水下扭曲字符并应用自定义字幕颜色。</summary>
    [HarmonyPatch(typeof(Talker), nameof(Talker.Talk), new[] { typeof(List<string>), typeof(Limb), typeof(bool), typeof(bool) })]
    internal static class TalkerTalkDialoguePatch
    {
        private struct State
        {
            public bool Pushed;
            public DialogueResolver.DistortionGuard Distortion;
        }

        [HarmonyPriority(Priority.First)]
        private static void Prefix(Talker __instance, ref State __state)
        {
            __state = default;
            if (__instance == null || __instance.body == null) return;
            __state.Pushed = DialogueResolver.PushSpeaker(__instance.body);
            __state.Distortion = DialogueResolver.EnterTalk(__instance);
        }

        private static Exception Finalizer(Exception __exception, State __state)
        {
            DialogueResolver.ExitTalk(__state.Distortion);
            DialogueResolver.PopSpeaker(__state.Pushed);
            return __exception;
        }
    }
}
