using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace SkinSyncMod.Patches
{
    /// <summary>
    /// 进程级检测并一次性压制 Steam 原版 CasualtiesMP (v5.5.x) 内置皮肤替换子系统，消除贴图覆盖、热键与双按钮冲突。
    /// 压制生效后持续覆盖整个游戏进程生命周期（卸载旧 Harmony ID、关闭 SkinEditorBridge HTTP 监听并短路新旧入口），
    /// 仅在进程退出 Dispose 时卸载动态短路补丁。
    /// </summary>
    internal static class LegacyTogetherSkinSuppressor
    {
        private const string TogetherAssemblyName = "CasualtiesMP";
        private const string LegacyHarmonyId = "com.yourname.spritereplacer";
        private const BindingFlags AllFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        private struct PatchedEntry
        {
            public MethodBase Target;
            public MethodInfo Patch;
        }

        private static bool _suppressed;
        private static bool _noLegacyDetected;
        private static bool _suppressAttempted;
        private static readonly List<PatchedEntry> _shortCircuitedMethods = new List<PatchedEntry>();
        private static readonly MethodInfo _skipPrefixMethod = typeof(LegacyTogetherSkinSuppressor)
            .GetMethod(nameof(SkipPrefix), BindingFlags.NonPublic | BindingFlags.Static);

        internal static bool NoLegacyDetected => _noLegacyDetected;

        /// <summary>检测宿主是否包含原版内置 SpriteReplacerPlugin 并执行一次性压制；未加载 Together 时返回 false 供后续重试。</summary>
        internal static bool TrySuppress(Harmony harmony)
        {
            if (_suppressed || _noLegacyDetected || _suppressAttempted) return true;

            Assembly togetherAsm = FindTogetherAssembly();
            if (togetherAsm == null) return false;

            // 原版 v5.5.x 内置皮肤类位于全局根命名空间或 Together 命名空间；普通版 main 与 Feature 版已移除该子系统。
            Type pluginType = togetherAsm.GetType("SpriteReplacerPlugin", throwOnError: false)
                ?? togetherAsm.GetType("Together.Skins.SpriteReplacerPlugin", throwOnError: false);
            Type editorBridgeType = FindLegacyType(togetherAsm, pluginType, "SkinEditorBridge");
            Type bigpackType = FindLegacyType(togetherAsm, pluginType, "MenuBigpackHotspot");
            if (pluginType == null && editorBridgeType == null && bigpackType == null)
            {
                _noLegacyDetected = true;
                return true;
            }

            _suppressAttempted = true;
            try
            {
                StopLegacySkinEditorBridge(editorBridgeType);
                int restoredReplacers = pluginType != null ? RestoreAndDestroyExistingReplacers(togetherAsm, pluginType) : 0;

                Harmony.UnpatchID(LegacyHarmonyId);
                bool unpatchedPreviewBodyAwake = UnpatchLegacySkinPreviewBodyAwake(harmony, togetherAsm, pluginType);

                int stoppedListeners = pluginType != null ? DisablePluginAndInputListeners(pluginType) : 0;
                if (pluginType != null) DetachSceneCallbacks(pluginType);
                HideLegacySkinMenuUi(togetherAsm, pluginType);
                RemoveLegacyBugReportUi(togetherAsm, pluginType);
                int destroyedUiObjects = DestroyLegacySkinUiObjects();

                int patchedCount = InstallShortCircuitPatches(harmony, togetherAsm, pluginType);

                _suppressed = true;
                ModLog.Info($"LegacyTogetherSkinSuppressor: 已压制原版内置皮肤子系统（还原组件 {restoredReplacers} 个，销毁监听器 {stoppedListeners} 个，清理 UI 对象 {destroyedUiObjects} 个，卸载预览 Body.Awake={unpatchedPreviewBodyAwake}，短路入口 {patchedCount} 处）。");
            }
            catch (Exception ex)
            {
                ModLog.Warning("LegacyTogetherSkinSuppressor: 压制原版内置皮肤子系统时出现异常：" + ex.Message);
            }

            return true;
        }

        /// <summary>退出时卸载挂载在原版内置皮肤类上的短路补丁并重置压制状态。</summary>
        internal static void Dispose(Harmony harmony)
        {
            if (harmony != null)
            {
                for (int i = 0; i < _shortCircuitedMethods.Count; i++)
                {
                    PatchedEntry entry = _shortCircuitedMethods[i];
                    try { harmony.Unpatch(entry.Target, entry.Patch); }
                    catch { }
                }
            }
            _shortCircuitedMethods.Clear();
            _suppressed = false;
            _noLegacyDetected = false;
            _suppressAttempted = false;
        }

        /// <summary>识别原版 SpriteReplacerPlugin 在 CustomSprites 根下自动创建的 Exp/Milky/Dune 空壳物种容器目录。</summary>
        internal static bool IsLegacyContainerDir(string customSpritesRoot, string dirName)
        {
            if (!string.Equals(dirName, "Exp", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(dirName, "Milky", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(dirName, "Dune", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string fullDir = Path.Combine(customSpritesRoot, dirName);
            try
            {
                // 若顶层直接存在 PNG 贴图或皮肤 JSON 配置，判定为用户自建的同名合法皮肤，绝不误排除。
                if (Directory.GetFiles(fullDir, "*.png", SearchOption.TopDirectoryOnly).Length > 0
                    || Directory.GetFiles(fullDir, "*.json", SearchOption.TopDirectoryOnly).Length > 0)
                {
                    return false;
                }

                string[] subDirs = Directory.GetDirectories(fullDir, "*", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < subDirs.Length; i++)
                {
                    if (!IsLegacySlotOrBackupSubdir(Path.GetFileName(subDirs[i])))
                        return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsLegacySlotOrBackupSubdir(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            if (string.Equals(name, "default", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "backups", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (name.StartsWith("slot", StringComparison.OrdinalIgnoreCase) && name.Length == 5)
            {
                char c = name[4];
                return c >= '0' && c <= '9';
            }
            if (name.StartsWith("st", StringComparison.OrdinalIgnoreCase) && name.Length == 3)
            {
                char c = name[2];
                return c >= '0' && c <= '9';
            }
            return false;
        }

        private static bool SkipPrefix() => false;

        private static Assembly FindTogetherAssembly()
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Assembly asm = assemblies[i];
                if (asm != null && string.Equals(asm.GetName().Name, TogetherAssemblyName, StringComparison.Ordinal))
                    return asm;
            }
            return null;
        }

        private static Type FindLegacyType(Assembly togetherAsm, Type pluginType, string simpleName)
        {
            return togetherAsm.GetType(simpleName, throwOnError: false)
                ?? togetherAsm.GetType("Together." + simpleName, throwOnError: false)
                ?? togetherAsm.GetType("Together.Skins." + simpleName, throwOnError: false)
                ?? pluginType?.GetNestedType(simpleName, BindingFlags.Public | BindingFlags.NonPublic);
        }

        private static void StopLegacySkinEditorBridge(Type editorBridgeType)
        {
            if (editorBridgeType == null) return;
            try
            {
                // Together.Plugin.Awake 早于 SkinSync 执行并可能已启动 127.0.0.1:27123 HTTP 监听，须先显式关闭。
                MethodInfo stopMethod = editorBridgeType.GetMethod(
                    "Stop",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                    null,
                    Type.EmptyTypes,
                    null);
                stopMethod?.Invoke(null, null);
            }
            catch (Exception ex)
            {
                ModLog.Warning("LegacyTogetherSkinSuppressor: 关闭 Together.SkinEditorBridge 失败：" + ex.Message);
            }
        }

        private static bool UnpatchLegacySkinPreviewBodyAwake(Harmony harmony, Assembly togetherAsm, Type pluginType)
        {
            if (harmony == null) return false;
            try
            {
                Type boothType = FindLegacyType(togetherAsm, pluginType, "SkinPreviewBooth");
                FieldInfo suppressField = boothType?.GetField("SuppressBodyAwake", AllFlags);
                if (suppressField != null && suppressField.FieldType == typeof(bool))
                {
                    suppressField.SetValue(null, false);
                }

                // v5.5.7 的 SkinPreviewBodyAwakePatch 挂在 Together 主 Harmony 实例下而非 com.yourname.spritereplacer，
                // 且其 Prefix 返回 bool（false 会跳过游戏原版 Body.Awake），因此必须精确卸载而不能短路返回 false。
                Type previewPatchType = FindLegacyType(togetherAsm, pluginType, "SkinPreviewBodyAwakePatch");
                MethodInfo previewPrefix = previewPatchType?.GetMethod("Prefix", AllFlags);
                MethodInfo bodyAwake = typeof(Body).GetMethod("Awake", AllFlags);
                if (previewPrefix != null && bodyAwake != null)
                {
                    harmony.Unpatch(bodyAwake, previewPrefix);
                    return true;
                }
            }
            catch (Exception ex)
            {
                ModLog.Warning("LegacyTogetherSkinSuppressor: 卸载 Together.SkinPreviewBodyAwakePatch 失败：" + ex.Message);
            }
            return false;
        }

        private static int DestroyLegacySkinUiObjects()
        {
            int count = 0;
            try
            {
                GameObject[] allObjects = Resources.FindObjectsOfTypeAll<GameObject>();
                for (int i = 0; i < allObjects.Length; i++)
                {
                    GameObject go = allObjects[i];
                    if (go == null) continue;
                    string name = go.name;
                    if (!string.Equals(name, "TogetherMenuBigpack", StringComparison.Ordinal)
                        && !string.Equals(name, "SpriteReplacerMenuCanvas", StringComparison.Ordinal)
                        && !string.Equals(name, "TogetherSkinEditorBridgePump", StringComparison.Ordinal)
                        && !string.Equals(name, "SpriteReplacerBugReport", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    try { go.SetActive(false); } catch { }
                    UnityEngine.Object.Destroy(go);
                    count++;
                }
            }
            catch { }
            return count;
        }

        private static int RestoreAndDestroyExistingReplacers(Assembly togetherAsm, Type pluginType)
        {
            int count = 0;
            Type replacerType = FindLegacyType(togetherAsm, pluginType, "SkinSpriteReplacer");
            if (replacerType != null)
            {
                MethodInfo restoreMethod = replacerType.GetMethod("Restore", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null);
                PropertyInfo activeProp = replacerType.GetProperty("Active", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

                UnityEngine.Object[] replacers = Resources.FindObjectsOfTypeAll(replacerType);
                for (int i = 0; i < replacers.Length; i++)
                {
                    Component comp = replacers[i] as Component;
                    if (comp == null) continue;
                    try { restoreMethod?.Invoke(comp, null); } catch { }
                    try { activeProp?.SetValue(comp, false, null); } catch { }
                    UnityEngine.Object.Destroy(comp);
                    count++;
                }
            }

            Type bindingType = FindLegacyType(togetherAsm, pluginType, "BodySkinBinding");
            if (bindingType != null)
            {
                MethodInfo resetMethod = bindingType.GetMethod("Reset", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null);
                UnityEngine.Object[] bindings = Resources.FindObjectsOfTypeAll(bindingType);
                for (int i = 0; i < bindings.Length; i++)
                {
                    Component comp = bindings[i] as Component;
                    if (comp == null) continue;
                    try { resetMethod?.Invoke(comp, null); } catch { }
                    UnityEngine.Object.Destroy(comp);
                    count++;
                }
            }

            // 清空原版已载入的槽位贴图字典，并将已篡改的面部组件还原回原版基线，防止污染 SkinSync 首次捕获的原始引用。
            try
            {
                if (pluginType.GetField("LoadedSprites", AllFlags)?.GetValue(null) is IDictionary loaded)
                    loaded.Clear();

                Type skinFaceType = FindLegacyType(togetherAsm, pluginType, "SkinFace");
                MethodInfo restoreFace = skinFaceType?.GetMethod("RestoreFaceToStock", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(FacialExpression) }, null)
                    ?? pluginType.GetMethod("RestoreFaceToStock", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(FacialExpression) }, null);
                if (restoreFace != null)
                {
                    FacialExpression[] faces = Resources.FindObjectsOfTypeAll<FacialExpression>();
                    for (int i = 0; i < faces.Length; i++)
                    {
                        if (faces[i] == null || !faces[i].gameObject.scene.IsValid()) continue;
                        try { restoreFace.Invoke(null, new object[] { faces[i] }); } catch { }
                    }
                }
            }
            catch { }

            return count;
        }

        private static int DisablePluginAndInputListeners(Type pluginType)
        {
            int count = 0;
            Type listenerType = pluginType.GetNestedType("InputListener", BindingFlags.Public | BindingFlags.NonPublic);

            // 原版 SpriteReplacer 与 SpriteReplacerInputListener 均标记了 HideFlags.HideAndDontSave，必须通过 Resources.FindObjectsOfTypeAll 检索。
            MonoBehaviour[] behaviours = Resources.FindObjectsOfTypeAll<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour mb = behaviours[i];
                if (mb == null) continue;
                Type t = mb.GetType();
                bool isPlugin = t == pluginType || string.Equals(t.FullName, "SpriteReplacerPlugin", StringComparison.Ordinal);
                bool isListener = (listenerType != null && t == listenerType)
                    || string.Equals(t.FullName, "SpriteReplacerPlugin+InputListener", StringComparison.Ordinal);
                if (!isPlugin && !isListener) continue;

                try { mb.StopAllCoroutines(); } catch { }
                mb.enabled = false;
                if (mb.gameObject != null
                    && (string.Equals(mb.gameObject.name, "SpriteReplacer", StringComparison.Ordinal)
                        || string.Equals(mb.gameObject.name, "SpriteReplacerInputListener", StringComparison.Ordinal)))
                {
                    UnityEngine.Object.Destroy(mb.gameObject);
                }
                else
                {
                    UnityEngine.Object.Destroy(mb);
                }
                count++;
            }

            return count;
        }

        private static void DetachSceneCallbacks(Type pluginType)
        {
            try
            {
                MethodInfo onLoaded = pluginType.GetMethod("OnSceneLoaded", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(Scene), typeof(LoadSceneMode) }, null);
                if (onLoaded != null)
                {
                    var del = (UnityAction<Scene, LoadSceneMode>)Delegate.CreateDelegate(typeof(UnityAction<Scene, LoadSceneMode>), onLoaded, throwOnBindFailure: false);
                    if (del != null) SceneManager.sceneLoaded -= del;
                }

                MethodInfo onUnloaded = pluginType.GetMethod("OnSceneUnloaded", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(Scene) }, null);
                if (onUnloaded != null)
                {
                    var del = (UnityAction<Scene>)Delegate.CreateDelegate(typeof(UnityAction<Scene>), onUnloaded, throwOnBindFailure: false);
                    if (del != null) SceneManager.sceneUnloaded -= del;
                }

                MethodInfo onChanged = pluginType.GetMethod("OnActiveSceneChanged", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(Scene), typeof(Scene) }, null);
                if (onChanged != null)
                {
                    var del = (UnityAction<Scene, Scene>)Delegate.CreateDelegate(typeof(UnityAction<Scene, Scene>), onChanged, throwOnBindFailure: false);
                    if (del != null) SceneManager.activeSceneChanged -= del;
                }
            }
            catch { }
        }

        private static void HideLegacySkinMenuUi(Assembly togetherAsm, Type pluginType)
        {
            Type menuType = FindLegacyType(togetherAsm, pluginType, "SkinMenuUI");
            if (menuType == null) return;

            try
            {
                MethodInfo setVisible = menuType.GetMethod("SetVisible", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(bool) }, null);
                setVisible?.Invoke(null, new object[] { false });
            }
            catch { }

            // AlignMenuButtonBesideMp 会把 _menuButtonRt 从 _canvas 移挂至主菜单按钮父节点，须单独停用其 GameObject。
            try
            {
                if (menuType.GetField("_menuButtonRt", AllFlags)?.GetValue(null) is RectTransform btnRt && btnRt != null && btnRt.gameObject != null)
                    btnRt.gameObject.SetActive(false);
            }
            catch { }

            try
            {
                if (menuType.GetField("_canvas", AllFlags)?.GetValue(null) is GameObject canvasGo && canvasGo != null)
                    canvasGo.SetActive(false);
            }
            catch { }
        }

        private static void RemoveLegacyBugReportUi(Assembly togetherAsm, Type pluginType)
        {
            Type bugReportType = FindLegacyType(togetherAsm, pluginType, "BugReportSettings");
            if (bugReportType == null) return;

            // Together v5.5.8 适配 CUCoreLib 1.2 后，Skin Replacer 设置页签通过 BugReportSettings 挂载独立行；
            // 先调用 Remove() 清空静态 _row 引用并销毁实例，再由后续按名扫描兜底清理残留 SpriteReplacerBugReport 对象。
            try
            {
                MethodInfo removeMethod = bugReportType.GetMethod(
                    "Remove",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                    null,
                    Type.EmptyTypes,
                    null);
                removeMethod?.Invoke(null, null);
            }
            catch (Exception ex)
            {
                ModLog.Warning("LegacyTogetherSkinSuppressor: 清理原版 BugReportSettings 入口失败：" + ex.Message);
            }
        }

        private static int InstallShortCircuitPatches(Harmony harmony, Assembly togetherAsm, Type pluginType)
        {
            if (harmony == null || _skipPrefixMethod == null) return 0;
            int count = 0;

            if (pluginType != null)
            {
                count += ShortCircuitMany(
                    harmony,
                    pluginType,
                    "EnsureLoaded",
                    "SwitchToSlot",
                    "SyncSpeciesCache",
                    "ApplyToAll",
                    "ApplyReplacement",
                    "ApplyReplacementToTail");
            }

            Type patchLoaderType = FindLegacyType(togetherAsm, pluginType, "PatchLoader");
            count += ShortCircuitMany(harmony, patchLoaderType, "Apply");

            // 保留 MpBody.ResetBodyToStock 不短路，避免干扰 ClientMain._InitializePlayerCharacter 与 CharacterSpawn 清洗 SERVER_CHARACTER_PREFAB。
            Type mpBodyType = FindLegacyType(togetherAsm, pluginType, "MpBody");
            count += ShortCircuitMany(harmony, mpBodyType, "Tick", "ApplyLocalSkin", "ApplyRemoteSkin", "Refresh");

            Type mpSkinSyncType = FindLegacyType(togetherAsm, pluginType, "MpSkinSync");
            count += ShortCircuitMany(harmony, mpSkinSyncType, "Tick", "OnBodyPartReady", "OnLimbRebuilt", "OnShareChanged", "OnDownloadChanged", "OnLockChanged");

            Type skinLockType = FindLegacyType(togetherAsm, pluginType, "SkinLock");
            count += ShortCircuitMany(harmony, skinLockType, "Toggle", "SetLocked", "ApplyRemote");

            Type skinMenuUiType = FindLegacyType(togetherAsm, pluginType, "SkinMenuUI");
            count += ShortCircuitMany(harmony, skinMenuUiType, "EnsureCanvas", "SetVisible", "AlignMenuButtonBesideMp", "OpenPopup", "OpenPopupForChoice");

            Type bigpackType = FindLegacyType(togetherAsm, pluginType, "MenuBigpackHotspot");
            count += ShortCircuitMany(harmony, bigpackType, "Ensure");

            Type catalogBrowserType = FindLegacyType(togetherAsm, pluginType, "SkinCatalogBrowser");
            count += ShortCircuitMany(harmony, catalogBrowserType, "Open");

            Type slotReplaceUiType = FindLegacyType(togetherAsm, pluginType, "SkinSlotReplaceUI");
            count += ShortCircuitMany(harmony, slotReplaceUiType, "Open", "OfferReplace");

            Type editorBridgeType = FindLegacyType(togetherAsm, pluginType, "SkinEditorBridge");
            count += ShortCircuitMany(harmony, editorBridgeType, "Start", "PumpMainThread");

            Type woundType = FindLegacyType(togetherAsm, pluginType, "WoundViewIntegration");
            count += ShortCircuitMany(harmony, woundType, "Apply", "ApplyAll", "RefreshForBody", "Note", "RememberStock", "ShowCustomColors");

            Type skinFaceType = FindLegacyType(togetherAsm, pluginType, "SkinFace");
            count += ShortCircuitMany(harmony, skinFaceType, "ApplyReplacementToFace", "RestoreFaceToStock");

            // 仅短路皮肤专用的 CUCoreLib 页签注册与 BugReport 行注入（均为 static void），
            // 绝不触碰 Together.CoreLib（联机公共 UI 依赖）或 Harmony bool Prefix 补丁。
            Type coreLibIntegrationType = FindLegacyType(togetherAsm, pluginType, "CoreLibIntegration");
            count += ShortCircuitMany(harmony, coreLibIntegrationType, "TryRegister", "RegisterCategory");

            Type bugReportType = FindLegacyType(togetherAsm, pluginType, "BugReportSettings");
            count += ShortCircuitMany(harmony, bugReportType, "AddIfOurCategory");

            return count;
        }

        private static int ShortCircuitMany(Harmony harmony, Type targetType, params string[] methodNames)
        {
            if (targetType == null) return 0;
            int count = 0;
            for (int i = 0; i < methodNames.Length; i++)
            {
                if (TryShortCircuitStaticMethods(harmony, targetType, methodNames[i]))
                    count++;
            }
            return count;
        }

        private static bool TryShortCircuitStaticMethods(Harmony harmony, Type targetType, string methodName)
        {
            if (targetType == null) return false;
            bool any = false;
            MethodInfo[] methods = targetType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo method = methods[i];
                if (method.ContainsGenericParameters) continue;
                if (!string.Equals(method.Name, methodName, StringComparison.Ordinal)) continue;
                try
                {
                    harmony.Patch(method, prefix: new HarmonyMethod(_skipPrefixMethod));
                    _shortCircuitedMethods.Add(new PatchedEntry { Target = method, Patch = _skipPrefixMethod });
                    any = true;
                }
                catch (Exception ex)
                {
                    ModLog.Warning($"LegacyTogetherSkinSuppressor: 短路 {targetType.Name}.{methodName} 失败：{ex.Message}");
                }
            }
            return any;
        }
    }
}
