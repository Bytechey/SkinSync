using System.Reflection;
using HarmonyLib;

namespace SkinSyncMod.Patches
{
    /// <summary>主标题眨眼立绘启动后立即挂载当前皮肤的 Menu/ 自定义立绘。</summary>
    [HarmonyPatch(typeof(MenuExperimentBlink), "Start")]
    internal static class MenuExperimentBlinkStartPatch
    {
        private static void Postfix(MenuExperimentBlink __instance)
        {
            MenuPortraitAttacher.OnBlinkStarted(__instance);
        }
    }

    /// <summary>同步捕获 MenuParallax 原始层坐标，防止视差 Update 覆盖自定义立绘偏移。</summary>
    [HarmonyPatch(typeof(MenuParallax), "Start")]
    internal static class MenuParallaxStartPatch
    {
        private static void Postfix(MenuParallax __instance)
        {
            MenuPortraitAttacher.OnParallaxStarted(__instance);
        }
    }

    /// <summary>主菜单脚本启动后替换选角界面立绘与角色档案文本。</summary>
    [HarmonyPatch(typeof(PreRunScript), "Start")]
    internal static class PreRunScriptMenuPortraitPatch
    {
        private static void Postfix(PreRunScript __instance)
        {
            MenuPortraitAttacher.OnPreRunStarted(__instance);
        }
    }

    /// <summary>切换选角角色时刷新对应物种的档案文本覆写。</summary>
    [HarmonyPatch(typeof(PreRunScript), nameof(PreRunScript.SelectCharacter))]
    internal static class PreRunScriptSelectCharPatch
    {
        private static void Postfix(PreRunScript __instance)
        {
            MenuPortraitAttacher.OnCharacterSelected(__instance);
        }
    }

    /// <summary>原版刷新选角档案文字后叠加皮肤自定义的 selectName/selectDesc/selectQuirks。</summary>
    [HarmonyPatch]
    internal static class PreRunScriptUpdateCharTextPatch
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(PreRunScript), "UpdateCharacterText");
        }

        private static void Postfix(PreRunScript __instance)
        {
            MenuPortraitAttacher.OnUpdateCharacterTextPostfix(__instance);
        }
    }
}
