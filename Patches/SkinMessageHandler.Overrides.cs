using System;
using System.Collections.Generic;
using SkinSyncMod.Interop;
using SkinSyncMod.Interop.Consumers;
using UnityEngine;

namespace SkinSyncMod
{
    /// <summary>处理客户端与服务端收到的配件覆盖与尾巴物理参数同步消息，维护升主补种快照。</summary>
    internal static partial class SkinMessageHandlers
    {
        internal static void OnClientAccessorySync(uint callerId, IInteropReader reader)
        {
            var msg = SkinMessageCodec.ReadAccessory(reader);
            if (!SkinPathResolver.IsSafeSkinName(msg.skinID)
                || string.IsNullOrEmpty(msg.accId)
                || msg.accId.Length > MaxAccessoryIdLength)
            {
                return;
            }
            ApplyAccessoryOverride(msg);
        }

        internal static void OnServerAccessorySync(uint callerId, IInteropReader reader)
        {
            var msg = SkinMessageCodec.ReadAccessory(reader);
            if (!TryConsumeClientToken(callerId)) return;
            if (!SkinPathResolver.IsSafeSkinName(msg.skinID)
                || string.IsNullOrEmpty(msg.accId)
                || msg.accId.Length > MaxAccessoryIdLength)
            {
                return;
            }
            if (!RosterConsumer.TryGetNetBodyOfClient(callerId, out uint callerNetId))
            {
                InteropDiagnostics.WarnOnce("SkinMessageHandler.AccessoryCallerNetId", $"服务端无法反查客户端 {callerId} 的 netId，配件同步请求已拒绝。");
                return;
            }
            if (callerNetId != msg.netId)
            {
                WarnCallerThrottled(callerId, $"服务端：忽略 client {callerId} 的配件同步请求（上报 netId {msg.netId} 与当前实体 netId {callerNetId} 不一致）。");
                return;
            }

            BindClientNetId(callerId, msg.netId);
            SanitizeAccessoryMessage(ref msg);
            ApplyAccessoryOverride(msg);
            Patches.SkinCacheBroadcaster.RecordAccessory(msg);

            IInteropWriter writer = ChannelConsumer.CreateWriter(SkinNetworkIDs.AccessorySyncMessageId);
            SkinMessageCodec.WriteAccessory(writer, msg);
            ChannelConsumer.ForwardExcept((ushort)callerId, writer, SkinNetworkIDs.AccessorySyncMessageId);
        }

        private static void SanitizeAccessoryMessage(ref AccessorySyncMessage msg)
        {
            msg.offX = Mathf.Clamp(msg.offX, -2048, 2048);
            msg.offY = Mathf.Clamp(msg.offY, -2048, 2048);
            msg.zOrder = Mathf.Clamp(msg.zOrder, -100, 100);
            msg.rotation = SanitizeFloat(msg.rotation, -3600f, 3600f, 0f);
        }

        private static void RecordRemoteAccessorySnapshot(AccessorySyncMessage msg)
        {
            if (msg.netId == 0 || string.IsNullOrEmpty(msg.skinID) || string.IsNullOrEmpty(msg.accId)) return;
            if (!_remoteAccessorySnapshotsByNetId.TryGetValue(msg.netId, out var map))
            {
                map = new Dictionary<string, AccessorySyncMessage>(StringComparer.Ordinal);
                _remoteAccessorySnapshotsByNetId[msg.netId] = map;
            }
            if (!map.ContainsKey(msg.accId) && map.Count >= MaxAccessorySnapshotsPerEntity) return;
            map[msg.accId] = msg;
        }

        private static void ApplyAccessoryOverride(AccessorySyncMessage msg)
        {
            if (SkinSync.Settings == null || msg.netId == 0) return;
            int offX = Mathf.Clamp(msg.offX, -2048, 2048);
            int offY = Mathf.Clamp(msg.offY, -2048, 2048);
            int zOrder = Mathf.Clamp(msg.zOrder, -100, 100);
            float rot = SanitizeFloat(msg.rotation, -3600f, 3600f, 0f);
            msg.offX = offX;
            msg.offY = offY;
            msg.zOrder = zOrder;
            msg.rotation = rot;
            RecordRemoteAccessorySnapshot(msg);

            // 每个配件仅按规范声明皮肤名存一份覆盖，渲染键为内容哈希时由 AccessoryAttacher 通过声明名别名解析，避免容量折半。
            if (!RosterConsumer.TryGetNetBodyFromId(msg.netId, out _, out GameObject chara, out bool isLocal) || chara == null)
            {
                AccessoryAttacher.StagePendingRemoteOverride(msg.netId, msg.skinID, msg.accId, msg.enabled, offX, offY, rot, zOrder);
                return;
            }

            if (isLocal) return;

            AccessoryAttacher.StagePendingRemoteOverride(msg.netId, msg.skinID, msg.accId, msg.enabled, offX, offY, rot, zOrder);
            AccessoryAttacher.SetRemoteOverride(chara, msg.skinID, msg.accId, msg.enabled, offX, offY, rot, zOrder);

            string assigned = SkinApplier.GetAssignedSkin(chara);
            string renderKey = ResolveEffectiveRenderKeyForOverride(msg.netId, msg.skinID);
            if (string.Equals(assigned, renderKey, StringComparison.Ordinal)
                || string.Equals(assigned, msg.skinID, StringComparison.Ordinal))
            {
                if (!AccessoryAttacher.TryApplySingleRemoteOverride(chara, assigned, msg.accId, msg.enabled, offX, offY, rot, zOrder))
                {
                    SkinApplier.ApplySkinToPlayer(chara, assigned);
                }
            }
        }

        internal static void OnClientTailSync(uint callerId, IInteropReader reader)
        {
            var msg = SkinMessageCodec.ReadTail(reader);
            if (!SkinPathResolver.IsSafeSkinName(msg.skinID)) return;
            ApplyTailOverride(msg);
        }

        internal static void OnServerTailSync(uint callerId, IInteropReader reader)
        {
            var msg = SkinMessageCodec.ReadTail(reader);
            if (!TryConsumeClientToken(callerId)) return;
            if (!SkinPathResolver.IsSafeSkinName(msg.skinID)) return;
            if (!RosterConsumer.TryGetNetBodyOfClient(callerId, out uint callerNetId))
            {
                InteropDiagnostics.WarnOnce("SkinMessageHandler.TailCallerNetId", $"服务端无法反查客户端 {callerId} 的 netId，尾巴同步请求已拒绝。");
                return;
            }
            if (callerNetId != msg.netId)
            {
                WarnCallerThrottled(callerId, $"服务端：忽略 client {callerId} 的尾巴同步请求（上报 netId {msg.netId} 与当前实体 netId {callerNetId} 不一致）。");
                return;
            }

            BindClientNetId(callerId, msg.netId);
            ApplyTailOverride(msg);
            Patches.SkinCacheBroadcaster.RecordTail(msg);

            IInteropWriter writer = ChannelConsumer.CreateWriter(SkinNetworkIDs.TailSyncMessageId);
            SkinMessageCodec.WriteTail(writer, msg);
            ChannelConsumer.ForwardExcept((ushort)callerId, writer, SkinNetworkIDs.TailSyncMessageId);
        }

        private static void ApplyTailOverride(TailSyncMessage msg)
        {
            if (SkinSync.Settings == null || msg.netId == 0) return;

            var p = new TailDeformParams
            {
                Enabled = msg.enabled,
                FrontGuard = msg.frontGuard,
                Segments = UnityEngine.Mathf.Clamp(msg.segments, 4, 40),
                ConstraintIters = UnityEngine.Mathf.Clamp(msg.constraintIters, 1, 20),
                Damping = SanitizeFloat(msg.damping, 0f, 5f, 0.45f),
                SpeedDamping = SanitizeFloat(msg.speedDamping, 0f, 0.5f, 0.05f),
                Stiffness = SanitizeFloat(msg.stiffness, 0f, 5f, 1.0f),
                MaxBendDeg = SanitizeFloat(msg.maxBendDeg, 0f, 180f, 18f),
                AnchorFollow = SanitizeFloat(msg.anchorFollow, 0f, 5f, 1.0f),
                Smoothness = SanitizeFloat(msg.smoothness, 0f, 0.99f, 0.55f),
                MaxStep = SanitizeFloat(msg.maxStep, 0.001f, 2f, 0.15f),
                MaxFixedDt = SanitizeFloat(msg.maxFixedDt, 0.005f, 0.1f, 0.02f),
                FrontGuardMargin = SanitizeFloat(msg.frontGuardMargin, 0f, 1f, 0.05f),
                GravityX = SanitizeFloat(msg.gravityX, -10f, 10f, 0f),
                GravityY = SanitizeFloat(msg.gravityY, -20f, 10f, -1.2f),
                WindFreq = SanitizeFloat(msg.windFreq, 0f, 20f, 1.2f),
                WindAmp = SanitizeFloat(msg.windAmp, 0f, 1f, 0.012f),
                SpeedDisturb = SanitizeFloat(msg.speedDisturb, 0f, 0.5f, 0.005f),
            };
            _remoteTailSnapshotByNetId[msg.netId] = msg;

            // 仅按规范声明皮肤名存储一份覆盖，查询时由 TailDeformConfig 经声明名别名解析。
            if (!RosterConsumer.TryGetNetBodyFromId(msg.netId, out _, out GameObject chara, out bool isLocal) || chara == null)
            {
                TailDeformConfig.StagePendingRemoteOverride(msg.netId, msg.skinID, p);
                return;
            }

            if (isLocal) return;

            TailDeformConfig.StagePendingRemoteOverride(msg.netId, msg.skinID, p);
            TailDeformConfig.SetRemoteOverride(chara, msg.skinID, p);
        }

        private static float SanitizeFloat(float value, float min, float max, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
            return UnityEngine.Mathf.Clamp(value, min, max);
        }
    }
}
