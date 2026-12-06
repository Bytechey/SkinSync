using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace SkinSyncMod.Patches
{
    /// <summary>
    /// 在皮肤应用完成时预热爆毛色盘，把昂贵的纹理回读挪出爆毛瞬间。
    /// </summary>
    /// <remarks>
    /// 取色需要临时 RenderTexture + ReadPixels，本质是一次同步 GPU 停顿。
    /// 放在"换皮肤"这种低频、且用户已经预期有加载的动作之后，比放在爆毛当帧安全：
    /// 后者可能正落在渲染流程中间，既可能干扰 RenderTexture.active，也会造成可见掉帧。
    ///
    /// 具体做法：订阅 SkinApplier 的皮肤应用事件，把待处理的皮肤名排队，
    /// 每帧末（WaitForEndOfFrame，渲染上下文安全）只处理一个，避免多角色同帧切换时集中卡顿。
    /// 缓存未命中时爆毛补丁仍会走即时计算兜底，因此这里失败不影响功能。
    /// </remarks>
    internal sealed class FurPaletteWarmer : MonoBehaviour
    {
        private readonly Queue<string> _queue = new Queue<string>();
        private readonly HashSet<string> _queued = new HashSet<string>(StringComparer.Ordinal);
        private Coroutine _pump;

        private void OnEnable()
        {
            try { SkinApplier.RegisterSkinAppliedListener(OnSkinApplied); }
            catch (Exception ex) { ModLog.Warning("FurPaletteWarmer: 订阅皮肤应用事件失败：" + ex.Message); }
        }

        private void OnDisable()
        {
            try { SkinApplier.UnregisterSkinAppliedListener(OnSkinApplied); }
            catch { }

            _queue.Clear();
            _queued.Clear();
            if (_pump != null)
            {
                try { StopCoroutine(_pump); } catch { }
                _pump = null;
            }
        }

        private void OnSkinApplied(GameObject playerObj, bool hasWings)
        {
            try
            {
                if (playerObj == null) return;

                string skinId = SkinApplier.GetCharacterByChara(playerObj);
                if (string.IsNullOrEmpty(skinId)) return;
                if (!_queued.Add(skinId)) return;

                _queue.Enqueue(skinId);
                if (_pump == null) _pump = StartCoroutine(Pump());
            }
            catch (Exception ex)
            {
                ModLog.Warning("FurPaletteWarmer: 入队失败：" + ex.Message);
            }
        }

        private IEnumerator Pump()
        {
            while (_queue.Count > 0)
            {
                // 放到帧末：此时渲染流程已结束，做 RenderTexture 回读最安全。
                yield return new WaitForEndOfFrame();

                string skinId;
                try { skinId = _queue.Dequeue(); }
                catch { break; }
                _queued.Remove(skinId);

                try { FurPaletteExtractor.Warm(skinId); }
                catch (Exception ex) { ModLog.Warning($"FurPaletteWarmer: 预热 {skinId} 失败：{ex.Message}"); }
            }

            _pump = null;
        }

        /// <summary>场景切换时清空待处理队列（皮肤缓存由 SkinPathResolver 自己失效）。</summary>
        internal void ClearQueue()
        {
            _queue.Clear();
            _queued.Clear();
        }
    }
}
