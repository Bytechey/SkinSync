using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SkinSyncMod.Patches
{
    /// <summary>
    /// 让爆毛粒子（<c>DoFurTuft</c>）改用当前皮肤自己的毛色色盘。
    /// </summary>
    /// <remarks>
    /// 原版实现是 <c>main.startColor = new MinMaxGradient(this.furColors) { mode = RandomColor }</c>，
    /// 颜色完全取自实例上的 <c>furColors</c> 字段。粒子对象是方法局部变量、Postfix 拿不到，
    /// 所以改为 Prefix 临时替换字段、Finalizer 还原：原方法体一行不改。
    ///
    /// furColors 的访问级别与所属类名在反编译片段里都不确定，因此：
    /// 方法按名字在 Assembly-CSharp 里查找，字段按名字沿基类链查找，均用反射访问。
    ///
    /// 排查用日志统一带 [FurTuft] 前缀，逐层打印"补丁是否挂上 → 组件类型 → 是否找到 Body →
    /// charType → 皮肤名 → 色盘结果 → 字段替换前后长度"，任何一步失败都能从日志定位。
    /// </remarks>
    [HarmonyPatch]
    internal static class FurTuftColorPatch
    {
        private const string TargetMethodName = "DoFurTuft";
        private const string FurColorsFieldName = "furColors";

        /// <summary>调试开关：排查结束后置 false 即静音，不影响染色。</summary>
        internal static bool DebugEnabled = false;

        private static MethodBase _target;
        private static FieldInfo _furColors;
        private static bool _searched;
        private static bool _warned;
        private static int _callCount;

        /// <summary>已经跑过完整诊断的皮肤，避免反复刷日志。</summary>
        private static readonly HashSet<string> _dumped = new HashSet<string>(StringComparer.Ordinal);

        private static MethodBase TargetMethod()
        {
            if (_searched) return _target;
            _searched = true;

            try
            {
                Type[] types;
                try { types = typeof(Body).Assembly.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types; }

                var candidates = new List<string>();

                for (int i = 0; i < types.Length; i++)
                {
                    Type t = types[i];
                    if (t == null) continue;

                    MethodInfo m;
                    try
                    {
                        m = t.GetMethod(TargetMethodName,
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                            null, Type.EmptyTypes, null);
                    }
                    catch { continue; }

                    if (m == null) continue;

                    candidates.Add(t.FullName);
                    if (_target != null) continue;   // 只取第一个，但继续收集候选用于日志

                    _target = m;
                    _furColors = FindField(t, FurColorsFieldName);
                }

                if (_target == null)
                {
                    ModLog.Warning($"FurTuftColorPatch: 未在 Assembly-CSharp 中找到无参方法 {TargetMethodName}，爆毛染色未安装。");
                    return null;
                }

                if (candidates.Count > 1)
                {
                    Log($"注意：{candidates.Count} 个类都有 {TargetMethodName}（{string.Join(", ", candidates.ToArray())}），只钩第一个 {_target.DeclaringType.FullName}");
                }

                if (_furColors == null)
                {
                    ModLog.Warning($"FurTuftColorPatch: {_target.DeclaringType.FullName} 上找不到字段 {FurColorsFieldName}，爆毛染色未安装。");
                    _target = null;
                    return null;
                }

                // 这行不受 DebugEnabled 影响：它确认补丁是否挂上，并直接暴露字段真实类型，
                // 是排查"没染色"时最有价值的一条信息。
                ModLog.Info($"[FurTuft] 已挂载 {_target.DeclaringType.FullName}.{TargetMethodName}；"
                    + $"字段 {FurColorsFieldName} 声明在 {_furColors.DeclaringType.Name}，类型 {_furColors.FieldType.Name}");
            }
            catch (Exception ex)
            {
                ModLog.Warning("FurTuftColorPatch: 定位目标方法失败：" + ex);
                _target = null;
            }

            return _target;
        }

        private static void Prefix(object __instance, out object __state)
        {
            __state = null;
            try
            {
                if (__instance == null) return;
                if (_furColors == null) return;

                Component owner = __instance as Component;
                if (owner == null)
                {
                    LogOnce($"实例 {__instance.GetType().Name} 不是 Component，无法定位皮肤归属，跳过");
                    return;
                }

                // 字段真实类型可能是 Gradient 也可能是 Color[]，按运行时类型读写，不做任何假设。
                object original = _furColors.GetValue(__instance);
                string skinId = ResolveSkinId(owner, out int charType, out string how);

                if (_callCount < 5)
                {
                    _callCount++;
                    Log($"第 {_callCount} 次调用：实例 {__instance.GetType().Name}，物体 {owner.gameObject.name}，"
                        + $"Body charType={charType}，皮肤={skinId ?? "null"}（来源：{how}），原 furColors={Describe(original)}");
                }

                if (string.IsNullOrEmpty(skinId)) return;

                Color[] palette = FurPaletteExtractor.TryGetPalette(skinId, charType);
                if (palette == null || palette.Length < 2)
                {
                    if (_callCount <= 5) Log($"皮肤 {skinId} 没有可用色盘，保持原版毛色");
                    // 失败时自动跑一次完整诊断（每个皮肤只跑一次），把字典 key、纹理可读性等一次性打全；
                    // 诊断会清缓存并真正重算，若这次侥幸成功就直接用来染色，不必等下一次爆毛。
                    if (_dumped.Add(skinId))
                    {
                        FurPaletteExtractor.DumpDiagnostics(skinId, charType);
                        palette = FurPaletteExtractor.TryGetPalette(skinId, charType);
                    }
                    if (palette == null || palette.Length < 2) return;
                }

                object replacement = BuildValue(_furColors.FieldType, palette);
                if (replacement == null)
                {
                    LogOnce($"字段 furColors 的类型 {_furColors.FieldType.Name} 暂不支持，跳过替换");
                    return;
                }

                __state = original;
                _furColors.SetValue(__instance, replacement);

                if (_callCount <= 5)
                {
                    Log($"已把 furColors（{_furColors.FieldType.Name}）换成 {palette.Length} 色（首色 {ColorUtility.ToHtmlStringRGB(palette[0])}）");
                }
            }
            catch (Exception ex)
            {
                if (!_warned)
                {
                    _warned = true;
                    ModLog.Warning("FurTuftColorPatch: 替换毛色失败（保持原版）：" + ex);
                }
            }
        }

        private static void Finalizer(object __instance, object __state)
        {
            if (__state == null || __instance == null || _furColors == null) return;
            try { _furColors.SetValue(__instance, __state); }
            catch (Exception ex) { LogOnce("还原 furColors 失败：" + ex.Message); }
        }

        /// <summary>按字段的真实类型构造替换值：Gradient 用等距色键，Color[] 直接给数组。</summary>
        private static object BuildValue(Type fieldType, Color[] palette)
        {
            if (fieldType == typeof(Color[])) return palette;

            if (typeof(Gradient).IsAssignableFrom(fieldType))
            {
                var gradient = new Gradient();
                var colorKeys = new GradientColorKey[palette.Length];
                for (int i = 0; i < palette.Length; i++)
                {
                    float t = palette.Length <= 1 ? 0f : i / (float)(palette.Length - 1);
                    colorKeys[i] = new GradientColorKey(palette[i], t);
                }

                var alphaKeys = new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(1f, 1f),
                };

                gradient.SetKeys(colorKeys, alphaKeys);
                return gradient;
            }

            return null;
        }

        /// <summary>把字段原值描述成可读文本，用于确认原版到底有没有颜色。</summary>
        private static string Describe(object value)
        {
            if (value == null) return "null";
            if (value is Color[] colors) return colors.Length + " 色数组";
            if (value is Gradient gradient) return gradient.colorKeys.Length + " 色 Gradient";
            return value.GetType().Name;
        }

        /// <summary>优先用 Body 组件拿到确切皮肤与 charType；退化路径会记录来源，便于判断定位是否可靠。</summary>
        private static string ResolveSkinId(Component owner, out int charType, out string how)
        {
            charType = -1;
            how = "未找到";

            Body body = owner.GetComponentInParent<Body>();
            if (body != null)
            {
                charType = body.charType;
                string byBody = SkinApplier.GetActiveSkinForBody(body);
                if (!string.IsNullOrEmpty(byBody))
                {
                    how = "Body→GetActiveSkinForBody";
                    return byBody;
                }
                how = "Body 存在但无生效皮肤";
            }

            Transform t = owner.transform;
            while (t != null)
            {
                string byGo = SkinApplier.GetCharacterByChara(t.gameObject);
                if (!string.IsNullOrEmpty(byGo))
                {
                    how = "父级→GetCharacterByChara";
                    return byGo;
                }
                t = t.parent;
            }

            if (SkinApplier.TryGetCharacterByPosition((Vector2)owner.transform.position, 1.5f, out string byPos)
                && !string.IsNullOrEmpty(byPos))
            {
                how = "位置匹配(半径1.5)";
                return byPos;
            }

            return null;
        }

        private static FieldInfo FindField(Type type, string name)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            while (type != null && type != typeof(object))
            {
                FieldInfo f = type.GetField(name, flags | BindingFlags.DeclaredOnly);
                if (f != null) return f;
                type = type.BaseType;
            }
            return null;
        }

        private static void Log(string message)
        {
            if (!DebugEnabled) return;
            ModLog.Info("[FurTuft] " + message);
        }

        private static void LogOnce(string message)
        {
            if (!DebugEnabled) return;
            if (_warned) return;
            _warned = true;
            ModLog.Info("[FurTuft] " + message);
        }
    }
}
