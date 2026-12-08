using System;
using System.Reflection;
using HarmonyLib;
using SkinSyncMod.Interop;
using UnityEngine;
using UnityEngine.UI;

namespace SkinSyncMod.Patches
{
    internal static class WoundViewPatchLog
    {
        private const float WarnCooldownSec = 5f;

        internal static void WarnThrottled(ref float nextWarnAt, string prefix, System.Exception ex)
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextWarnAt) return;
            nextWarnAt = now + WarnCooldownSec;
            ModLog.Warning(prefix + ex.Message);
        }
    }

    /// <summary>
    /// 可选挂载 CasualtiesMP 的 WoundView_SetTargetBody(Body) 后置补丁，
    /// 防止 v5.5.7 切观察目标或换物种重绑时调用 SetWoundviewSpeciesSprite 覆写自定义头图。
    /// </summary>
    internal static class TogetherWoundViewTargetPatch
    {
        private const string TargetTypeName = "Together.PlayerCamera_ToggleWoundView_MultiplayerPatch";
        private const string TargetMethodName = "WoundView_SetTargetBody";
        private const string TogetherAssemblyName = "CasualtiesMP";

        private static bool _attemptCompleted;
        private static MethodInfo _patchedTarget;
        private static MethodInfo _postfixMethod;
        private static float _nextWarnAt;

        internal static bool TryPatch(Harmony harmony)
        {
            if (_attemptCompleted) return true;
            if (harmony == null) return false;

            Type targetType = ResolveTargetType();
            if (targetType == null)
            {
                // Together 程序集已加载但不存在该类型时标记完成，避免每轮重试空转；未加载则返回 false 等待重试。
                if (IsTogetherAssemblyLoaded()) _attemptCompleted = true;
                return _attemptCompleted;
            }

            _attemptCompleted = true;
            MethodInfo targetMethod = targetType.GetMethod(
                TargetMethodName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[] { typeof(Body) },
                null);
            if (targetMethod == null)
            {
                ModLog.Debug("TogetherWoundViewTargetPatch: 未找到 WoundView_SetTargetBody(Body)，跳过动态补丁。");
                return true;
            }

            MethodInfo postfix = typeof(TogetherWoundViewTargetPatch).GetMethod(
                nameof(OnTargetBodySetPostfix),
                BindingFlags.NonPublic | BindingFlags.Static);
            if (postfix == null) return true;

            try
            {
                harmony.Patch(targetMethod, postfix: new HarmonyMethod(postfix));
                _patchedTarget = targetMethod;
                _postfixMethod = postfix;
                ModLog.Info("TogetherWoundViewTargetPatch: 已挂载 Together WoundView_SetTargetBody(Body) 后置补丁。");
            }
            catch (Exception ex)
            {
                ModLog.Warning("TogetherWoundViewTargetPatch: 挂载后置补丁失败：" + ex.Message);
            }
            return true;
        }

        internal static void Dispose(Harmony harmony)
        {
            if (harmony != null && _patchedTarget != null && _postfixMethod != null)
            {
                try { harmony.Unpatch(_patchedTarget, _postfixMethod); }
                catch { }
            }
            _patchedTarget = null;
            _postfixMethod = null;
            _attemptCompleted = false;
        }

        private static void OnTargetBodySetPostfix(Body __0)
        {
            WoundView view = WoundView.view;
            if (view == null) return;
            try
            {
                WoundViewAttacher.OnTargetApplied(view, __0);
            }
            catch (Exception ex)
            {
                WoundViewPatchLog.WarnThrottled(ref _nextWarnAt, "TogetherWoundViewTargetPatch failed: ", ex);
            }
        }

        private static Type ResolveTargetType()
        {
            IInteropTypeRegistry types = InteropBootstrap.Initialize().Types;
            if (types != null && types.TryResolveType(TargetTypeName, out Type resolved) && resolved != null)
            {
                return resolved;
            }
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Assembly asm = assemblies[i];
                if (asm == null || !string.Equals(asm.GetName().Name, TogetherAssemblyName, StringComparison.Ordinal))
                    continue;
                return asm.GetType(TargetTypeName, throwOnError: false);
            }
            return null;
        }

        private static bool IsTogetherAssemblyLoaded()
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Assembly asm = assemblies[i];
                if (asm != null && string.Equals(asm.GetName().Name, TogetherAssemblyName, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }
    }

    /// <summary>在 WoundView.Start 重置物种头图后强制重涂自定义伤势贴图与彩色肌肉层，防止首次激活面板时覆盖官方钩子预涂装结果。</summary>
    [HarmonyPatch(typeof(WoundView), "Start")]
    public static class WoundViewStartSkinPatch
    {
        private static float _nextWarnAt;

        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(WoundView __instance)
        {
            if (__instance == null) return;
            try
            {
                WoundViewAttacher.OnTargetApplied(__instance, __instance.body);
            }
            catch (System.Exception ex)
            {
                WoundViewPatchLog.WarnThrottled(ref _nextWarnAt, "WoundViewStartSkinPatch failed: ", ex);
            }
        }
    }

    /// <summary>在 WoundView.UpdateView 后检测观察目标变化并维持彩色肌肉伤势贴图显示。</summary>
    [HarmonyPatch(typeof(WoundView), nameof(WoundView.UpdateView))]
    public static class WoundViewUpdateSkinPatch
    {
        private static float _nextWarnAt;

        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(WoundView __instance)
        {
            if (__instance == null) return;
            try
            {
                WoundViewAttacher.OnUpdateView(__instance);
            }
            catch (System.Exception ex)
            {
                WoundViewPatchLog.WarnThrottled(ref _nextWarnAt, "WoundViewUpdateSkinPatch failed: ", ex);
            }
        }
    }

    /// <summary>在 WoundView.AddImageToLimb 动态生成伤口贴片后按受伤肢体所属躯体替换为自定义贴图，规避面板目标还原顺序竞态。</summary>
    [HarmonyPatch(typeof(WoundView), nameof(WoundView.AddImageToLimb))]
    public static class WoundViewAddImageSkinPatch
    {
        private static float _nextWarnAt;

        [HarmonyPostfix]
        public static void Postfix(WoundView __instance, Limb __0, Image __result)
        {
            if (__instance == null || __result == null) return;
            try
            {
                WoundViewAttacher.ApplyDynamicLimbImage(__instance, __result, __0 != null ? __0.body : null);
            }
            catch (System.Exception ex)
            {
                WoundViewPatchLog.WarnThrottled(ref _nextWarnAt, "WoundViewAddImageSkinPatch failed: ", ex);
            }
        }
    }
}
