using System;
using System.Collections.Generic;
using System.Diagnostics;
using SkinSyncMod.Interop;
using SkinSyncMod.Interop.Consumers;
using SkinSyncMod.Network;
using UnityEngine;

namespace SkinSyncMod
{
    /// <summary>处理客户端与服务端收到的皮肤切换、配件覆盖、尾巴参数与皮肤包网络消息。</summary>
    internal static partial class SkinMessageHandlers
    {
        private const double PackRequestForwardCooldownSec = 5.0;
        private const double CallerWarningCooldownSec = 5.0;
        private const double WorldReadyCooldownSec = 1.0;
        private const double ClientTokenRefillPerSec = 20.0;
        private const double ClientTokenBurstLimit = 40.0;
        private const int MaxAccessoryIdLength = 64;
        private const int MaxAccessorySnapshotsPerEntity = 64;

        private static readonly Stopwatch _monoClock = Stopwatch.StartNew();

        private static double NowSec() => _monoClock.Elapsed.TotalSeconds;

        private readonly struct CallerSkinKey : IEquatable<CallerSkinKey>
        {
            public readonly uint CallerId;
            public readonly string SkinId;

            public CallerSkinKey(uint callerId, string skinId)
            {
                CallerId = callerId;
                SkinId = skinId ?? string.Empty;
            }

            public bool Equals(CallerSkinKey other)
                => CallerId == other.CallerId && string.Equals(SkinId, other.SkinId, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is CallerSkinKey other && Equals(other);

            public override int GetHashCode()
                => ((int)CallerId * 397) ^ StringComparer.Ordinal.GetHashCode(SkinId);
        }

        private struct ClientRateBucket
        {
            public double Tokens;
            public double LastRefillAt;
            public double NextWarnAt;
        }

        /// <summary>记录单个远端实体声明的皮肤名、内容哈希、本机实际渲染键、物种类型与来源客户端 ID。</summary>
        internal struct RemoteSkinRecord
        {
            public string SkinName;
            public string ContentHash;
            public string RenderId;
            public int CharType;
            public bool WaitingForPack;
            public uint OwnerClientId;
        }

        private static readonly Dictionary<uint, RemoteSkinRecord> _remoteSkinByNetId
            = new Dictionary<uint, RemoteSkinRecord>();
        private static readonly Dictionary<uint, uint> _clientIdToNetId
            = new Dictionary<uint, uint>();
        private static readonly Dictionary<uint, uint> _netIdToClientId
            = new Dictionary<uint, uint>();
        private static readonly Dictionary<uint, Dictionary<string, AccessorySyncMessage>> _remoteAccessorySnapshotsByNetId
            = new Dictionary<uint, Dictionary<string, AccessorySyncMessage>>();
        private static readonly Dictionary<uint, TailSyncMessage> _remoteTailSnapshotByNetId
            = new Dictionary<uint, TailSyncMessage>();

        private static readonly Dictionary<uint, ClientRateBucket> _clientRateBuckets
            = new Dictionary<uint, ClientRateBucket>();
        private static readonly Dictionary<uint, double> _lastWorldReadyAt
            = new Dictionary<uint, double>();
        private static readonly Dictionary<uint, double> _nextCallerWarnAt
            = new Dictionary<uint, double>();

        static SkinMessageHandlers()
        {
            SkinPackChunkAssembler.CanAcceptInboundSkin = IsAuthorizedPackUpload;
            SkinPackChunkAssembler.CanAcceptInboundSkinWithHash = IsAuthorizedPackUpload;
        }

        internal static void OnSceneChanged(bool preserveActiveSession = false)
        {
            if (preserveActiveSession)
            {
                SkinPackCodec.TrimSessionMemoryCache();
                return;
            }
            _remoteSkinByNetId.Clear();
            _clientIdToNetId.Clear();
            _netIdToClientId.Clear();
            _remoteAccessorySnapshotsByNetId.Clear();
            _remoteTailSnapshotByNetId.Clear();
            ClearPackSyncTracking();
            _lastWorldReadyAt.Clear();
            _clientRateBuckets.Clear();
            _nextCallerWarnAt.Clear();
            SkinPackChunkAssembler.Clear();
            SkinPackCodec.ClearSessionMemoryCache();
            ContentSkinResolver.Reset();
        }

        private static bool TryConsumeClientToken(uint callerId)
        {
            double now = NowSec();
            if (!_clientRateBuckets.TryGetValue(callerId, out ClientRateBucket bucket))
            {
                _clientRateBuckets[callerId] = new ClientRateBucket
                {
                    Tokens = ClientTokenBurstLimit - 1.0,
                    LastRefillAt = now,
                    NextWarnAt = 0.0,
                };
                return true;
            }

            double elapsed = Math.Max(0.0, now - bucket.LastRefillAt);
            bucket.Tokens = Math.Min(ClientTokenBurstLimit, bucket.Tokens + elapsed * ClientTokenRefillPerSec);
            bucket.LastRefillAt = now;

            if (bucket.Tokens < 1.0)
            {
                if (now >= bucket.NextWarnAt)
                {
                    bucket.NextWarnAt = now + CallerWarningCooldownSec;
                    SkinSyncMod.ModLog.Warning($"服务端：client {callerId} 皮肤同步发包速率超限，已丢弃超额数据包。");
                }
                _clientRateBuckets[callerId] = bucket;
                return false;
            }

            bucket.Tokens -= 1.0;
            _clientRateBuckets[callerId] = bucket;
            return true;
        }

        private static void WarnCallerThrottled(uint callerId, string message)
        {
            double now = NowSec();
            if (_nextCallerWarnAt.TryGetValue(callerId, out double nextAt) && now < nextAt)
            {
                return;
            }
            _nextCallerWarnAt[callerId] = now + CallerWarningCooldownSec;
            SkinSyncMod.ModLog.Warning(message);
        }

        internal static void BindClientNetId(uint clientId, uint netId)
        {
            if (netId == 0) return;
            if (_clientIdToNetId.TryGetValue(clientId, out uint prevNetId) && prevNetId != netId)
            {
                _netIdToClientId.Remove(prevNetId);
            }
            _clientIdToNetId[clientId] = netId;
            _netIdToClientId[netId] = clientId;
        }

        internal static bool TryGetNetIdForClient(uint clientId, out uint netId)
            => _clientIdToNetId.TryGetValue(clientId, out netId) && netId != 0;

        internal static bool TryGetClientIdForNetId(uint netId, out uint clientId)
        {
            clientId = 0;
            return netId != 0 && _netIdToClientId.TryGetValue(netId, out clientId);
        }

        /// <summary>玩家离场时同步清理 clientId 映射、远端记录、覆盖快照、待应用队列、等待队列与分片缓冲。</summary>
        internal static void OnPlayerLeft(uint clientId)
        {
            uint leftNetId = 0;
            if (_clientIdToNetId.TryGetValue(clientId, out uint mappedNetId))
            {
                leftNetId = mappedNetId;
                _clientIdToNetId.Remove(clientId);
                _netIdToClientId.Remove(mappedNetId);
            }
            else if (RosterConsumer.TryGetNetBodyOfClient(clientId, out uint liveNetId) && liveNetId != 0)
            {
                leftNetId = liveNetId;
                _netIdToClientId.Remove(liveNetId);
            }

            if (leftNetId != 0)
            {
                Patches.SkinCacheBroadcaster.RemoveServerTablesOnly(leftNetId);
                DropRemoteNetId(leftNetId);
            }

            _clientRateBuckets.Remove(clientId);
            _lastWorldReadyAt.Remove(clientId);
            _nextCallerWarnAt.Remove(clientId);
            RemoveClientFromPackTracking(clientId);
            SkinPackChunkAssembler.DropSender(clientId);
        }

        internal static bool TryGetRecordedRemoteSkin(uint netId, out string skinId)
        {
            skinId = null;
            if (netId == 0) return false;
            if (_remoteSkinByNetId.TryGetValue(netId, out RemoteSkinRecord rec))
            {
                if (!rec.WaitingForPack && !string.IsNullOrEmpty(rec.RenderId))
                {
                    skinId = rec.RenderId;
                    return true;
                }
                // 仍在等包时若本地恰好已收齐，顺势升级为就绪态；尚未就绪则返回 false 防止渲染层拿哈希误发按名请求。
                string resolved = ContentSkinResolver.TryResolveExistingLocal(rec.SkinName, rec.ContentHash);
                if (!string.IsNullOrEmpty(resolved))
                {
                    rec.RenderId = resolved;
                    rec.WaitingForPack = false;
                    _remoteSkinByNetId[netId] = rec;
                    skinId = resolved;
                    return true;
                }
                return false;
            }
            if (Patches.SkinCacheBroadcaster.TryGetRecordedSkinInfo(netId, out string cachedName, out string cachedHash, out _))
            {
                string resolved = ContentSkinResolver.TryResolveExistingLocal(cachedName, cachedHash);
                if (!string.IsNullOrEmpty(resolved))
                {
                    skinId = resolved;
                    return true;
                }
            }
            return false;
        }

        /// <summary>二次校验 PendingSkinApplier 队列任务是否仍与当前最新远端皮肤目标一致，防止 A -> B 连续换肤被旧任务回刷。</summary>
        internal static bool IsPendingApplyStillCurrent(uint netId, string pendingRenderId)
        {
            if (netId == 0 || string.IsNullOrEmpty(pendingRenderId)) return false;
            if (!_remoteSkinByNetId.TryGetValue(netId, out RemoteSkinRecord rec)) return false;
            return !rec.WaitingForPack && string.Equals(rec.RenderId, pendingRenderId, StringComparison.Ordinal);
        }

        /// <summary>判断某个渲染键是否属于已登记的内容寻址哈希键，避免误伤恰好命名为 32 位十六进制的真实皮肤名。</summary>
        internal static bool IsContentHashRenderId(string renderId)
        {
            if (!SkinPackCodec.IsHashLike(renderId)) return false;
            if (SkinPathResolver.HasLocalCustomSkin(renderId)) return false;

            foreach (var kv in _remoteSkinByNetId)
            {
                RemoteSkinRecord rec = kv.Value;
                if (string.Equals(rec.SkinName, renderId, StringComparison.Ordinal))
                {
                    return false;
                }
                if (!string.IsNullOrEmpty(rec.ContentHash)
                    && string.Equals(rec.ContentHash, renderId, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return SkinPackCodec.HasReceivedPack(renderId);
        }

        /// <summary>查询按内容哈希渲染的角色所对应的规范声明皮肤名，供配件与尾巴单份覆盖表做别名解析。</summary>
        internal static bool TryResolveDeclaredSkinNameForRenderKey(GameObject chara, string renderKey, out string declaredSkin)
        {
            declaredSkin = null;
            if (string.IsNullOrEmpty(renderKey)) return false;

            if (chara != null)
            {
                Body body = null;
                try { body = chara.GetComponentInChildren<Body>(true); }
                catch { }
                if (body != null
                    && RosterConsumer.TryResolveBodyIdentity(body, out uint netId, out _, out _)
                    && _remoteSkinByNetId.TryGetValue(netId, out RemoteSkinRecord exact)
                    && string.Equals(exact.RenderId, renderKey, StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(exact.SkinName))
                {
                    declaredSkin = exact.SkinName;
                    return true;
                }
            }

            foreach (var kv in _remoteSkinByNetId)
            {
                RemoteSkinRecord rec = kv.Value;
                if (string.Equals(rec.RenderId, renderKey, StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(rec.SkinName)
                    && !string.Equals(rec.SkinName, renderKey, StringComparison.Ordinal))
                {
                    declaredSkin = rec.SkinName;
                    return true;
                }
            }
            return false;
        }

        internal static void CopyRecordedRemoteSkinsTo(Dictionary<uint, string> target)
        {
            if (target == null) return;
            foreach (var kv in _remoteSkinByNetId)
            {
                if (kv.Key != 0 && !string.IsNullOrEmpty(kv.Value.SkinName) && !target.ContainsKey(kv.Key))
                {
                    target[kv.Key] = kv.Value.SkinName;
                }
            }
        }

        internal static int CopyRecordedRemoteSkinsTo(Dictionary<uint, Patches.SkinCacheBroadcaster.ServerSkinEntry> target)
        {
            if (target == null) return 0;
            int added = 0;
            foreach (var kv in _remoteSkinByNetId)
            {
                if (kv.Key == 0 || string.IsNullOrEmpty(kv.Value.SkinName) || target.ContainsKey(kv.Key)) continue;
                target[kv.Key] = new Patches.SkinCacheBroadcaster.ServerSkinEntry
                {
                    SkinName = kv.Value.SkinName,
                    ContentHash = kv.Value.ContentHash,
                    CharType = kv.Value.CharType,
                };
                added++;
            }
            return added;
        }

        /// <summary>宿主迁移升主时一并补种与当前皮肤匹配的配件与尾巴覆盖快照，仅补缺不覆写。</summary>
        internal static int CopyRecordedRemoteOverridesTo(
            Dictionary<uint, Patches.SkinCacheBroadcaster.ServerSkinEntry> skinTable,
            Dictionary<uint, Dictionary<string, AccessorySyncMessage>> accTable,
            Dictionary<uint, TailSyncMessage> tailTable)
        {
            if (skinTable == null) return 0;
            int copied = 0;

            if (accTable != null)
            {
                foreach (var kv in _remoteAccessorySnapshotsByNetId)
                {
                    uint netId = kv.Key;
                    if (!skinTable.TryGetValue(netId, out var skinEntry) || kv.Value == null || kv.Value.Count == 0) continue;
                    if (!accTable.TryGetValue(netId, out var dest))
                    {
                        dest = new Dictionary<string, AccessorySyncMessage>(StringComparer.Ordinal);
                        accTable[netId] = dest;
                    }
                    foreach (var accKv in kv.Value)
                    {
                        if (!string.Equals(accKv.Value.skinID, skinEntry.SkinName, StringComparison.Ordinal)) continue;
                        if (dest.ContainsKey(accKv.Key) || dest.Count >= MaxAccessorySnapshotsPerEntity) continue;
                        dest[accKv.Key] = accKv.Value;
                        copied++;
                    }
                }
            }

            if (tailTable != null)
            {
                foreach (var kv in _remoteTailSnapshotByNetId)
                {
                    uint netId = kv.Key;
                    if (!skinTable.TryGetValue(netId, out var skinEntry) || tailTable.ContainsKey(netId)) continue;
                    if (!string.Equals(kv.Value.skinID, skinEntry.SkinName, StringComparison.Ordinal)) continue;
                    tailTable[netId] = kv.Value;
                    copied++;
                }
            }

            return copied;
        }

        internal static void DropRemoteNetId(uint netId)
        {
            if (netId == 0) return;
            string prevWaitingHash = null;
            if (_remoteSkinByNetId.TryGetValue(netId, out RemoteSkinRecord prev))
            {
                if (prev.WaitingForPack) prevWaitingHash = prev.ContentHash;
                _remoteSkinByNetId.Remove(netId);
            }
            if (_netIdToClientId.TryGetValue(netId, out uint cid))
            {
                _netIdToClientId.Remove(netId);
                if (_clientIdToNetId.TryGetValue(cid, out uint mapped) && mapped == netId)
                {
                    _clientIdToNetId.Remove(cid);
                }
            }
            _remoteAccessorySnapshotsByNetId.Remove(netId);
            _remoteTailSnapshotByNetId.Remove(netId);
            Patches.PendingSkinApplier.Remove(netId);
            AccessoryAttacher.DropPendingOverrides(netId);
            TailDeformConfig.DropPendingOverrides(netId);
            if (!string.IsNullOrEmpty(prevWaitingHash) && !IsAnyRemoteWaitingForHash(prevWaitingHash))
            {
                ContentSkinResolver.OnPackArrived(prevWaitingHash);
            }
        }

        private static bool IsAnyRemoteWaitingForHash(string hash)
        {
            if (string.IsNullOrEmpty(hash)) return false;
            foreach (var kv in _remoteSkinByNetId)
            {
                if (kv.Value.WaitingForPack && string.Equals(kv.Value.ContentHash, hash, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static void RecordRemoteSkin(
            uint netId,
            string skinName,
            string contentHash,
            string renderId,
            int charType,
            bool waitingForPack,
            uint ownerClientId = 0)
        {
            if (netId == 0 || string.IsNullOrEmpty(skinName)) return;
            string normalizedHash = SkinPackCodec.IsHashLike(contentHash) ? contentHash : null;
            string resolvedRenderId = !string.IsNullOrEmpty(renderId)
                ? renderId
                : (!string.IsNullOrEmpty(normalizedHash) ? normalizedHash : skinName);
            uint effectiveOwner = ownerClientId;

            if (_remoteSkinByNetId.TryGetValue(netId, out RemoteSkinRecord prev))
            {
                if (effectiveOwner == 0) effectiveOwner = prev.OwnerClientId;
                bool nameChanged = !string.Equals(prev.SkinName, skinName, StringComparison.Ordinal);
                bool hashChanged = !string.Equals(prev.ContentHash ?? string.Empty, normalizedHash ?? string.Empty, StringComparison.Ordinal);
                bool renderChanged = !string.Equals(prev.RenderId, resolvedRenderId, StringComparison.Ordinal);

                // 只要目标变更或切入等新包态，立即取消 PendingSkinApplier 旧队列项，防止旧 A 任务刷回实体。
                if (nameChanged || hashChanged || renderChanged || waitingForPack)
                {
                    Patches.PendingSkinApplier.Remove(netId);
                }

                if (nameChanged || hashChanged)
                {
                    AccessoryAttacher.DropPendingOverrides(netId);
                    TailDeformConfig.DropPendingOverrides(netId);
                    _remoteAccessorySnapshotsByNetId.Remove(netId);
                    _remoteTailSnapshotByNetId.Remove(netId);
                    // 若角色对象当前存活，同步清掉其对象上的旧皮肤覆盖，防止换回旧皮肤时残留历史参数。
                    if (RosterConsumer.TryGetNetBodyFromId(netId, out _, out GameObject liveChara, out _) && liveChara != null)
                    {
                        AccessoryAttacher.ClearRemoteOverridesForObject(liveChara);
                        TailDeformConfig.ClearRemoteOverridesForObject(liveChara);
                    }
                    if (prev.WaitingForPack && !string.IsNullOrEmpty(prev.ContentHash))
                    {
                        string oldHash = prev.ContentHash;
                        _remoteSkinByNetId.Remove(netId);
                        if (!IsAnyRemoteWaitingForHash(oldHash)) ContentSkinResolver.OnPackArrived(oldHash);
                    }
                }
            }
            else if (waitingForPack)
            {
                Patches.PendingSkinApplier.Remove(netId);
            }

            if (effectiveOwner != 0) BindClientNetId(effectiveOwner, netId);

            _remoteSkinByNetId[netId] = new RemoteSkinRecord
            {
                SkinName = skinName,
                ContentHash = normalizedHash,
                RenderId = resolvedRenderId,
                CharType = charType,
                WaitingForPack = waitingForPack,
                OwnerClientId = effectiveOwner,
            };
        }

        internal static string ResolveEffectiveRenderKeyForOverride(uint netId, string declaredSkinName)
        {
            if (netId != 0
                && !string.IsNullOrEmpty(declaredSkinName)
                && _remoteSkinByNetId.TryGetValue(netId, out RemoteSkinRecord rec)
                && string.Equals(rec.SkinName, declaredSkinName, StringComparison.Ordinal)
                && !string.IsNullOrEmpty(rec.RenderId))
            {
                return rec.RenderId;
            }
            return declaredSkinName;
        }

        internal static void OnClientSkinMessage(uint callerId, IInteropReader reader)
        {
            SkinChangeMessage msg = SkinMessageCodec.ReadSkinChange(reader);
            if (!SkinPathResolver.IsSafeSkinName(msg.skinID)) return;

            bool hasLocal = RosterConsumer.TryGetLocalNetBody(out _, out uint localNetId, out _);
            bool isLocalEcho = hasLocal && localNetId != 0 && localNetId == msg.netId;
            CommsTrace.ClientReceive(msg.skinID, msg.netId, msg.charType, isLocalEcho);
#if DEBUG
            bool hasCid = RosterConsumer.TryGetLocalClientId(out uint localCid);
            SkinSyncMod.ModLog.Debug($"客户端接收上下文：local netId {(hasLocal ? localNetId.ToString() : "n/a")}，local clientId {(hasCid ? localCid.ToString() : "n/a")}，echo={isLocalEcho}");
#endif

            if (!isLocalEcho)
            {
                string localId = ContentSkinResolver.ResolveLocal(msg.skinID, msg.contentHash);
                if (localId != null)
                {
                    RecordRemoteSkin(msg.netId, msg.skinID, msg.contentHash, localId, msg.charType, waitingForPack: false);
                    ApplySkinToPlayer(msg.netId, localId, msg.skinID, msg.charType);
                }
                else
                {
                    string pendingRenderId = !string.IsNullOrEmpty(msg.contentHash) ? msg.contentHash : msg.skinID;
                    RecordRemoteSkin(msg.netId, msg.skinID, msg.contentHash, pendingRenderId, msg.charType, waitingForPack: true);
                    SkinSyncMod.ModLog.Info($"本地缺少皮肤内容 {msg.skinID}（hash={msg.contentHash}），已请求皮肤包，到齐后补应用（netId {msg.netId}）。");
                }
            }
        }

        internal static void OnServerSkinMessage(uint callerId, IInteropReader reader)
        {
            SkinChangeMessage msg = SkinMessageCodec.ReadSkinChange(reader);
            if (!TryConsumeClientToken(callerId)) return;

            CommsTrace.HostReceive(callerId, msg.skinID, msg.netId, msg.charType);
            if (!SkinPathResolver.IsSafeSkinName(msg.skinID))
            {
                CommsTrace.HostRejected(callerId, msg.netId, msg.skinID, "非法皮肤名称");
                return;
            }

            if (!RosterConsumer.TryGetNetBodyOfClient(callerId, out uint callerNetId))
            {
                CommsTrace.HostRejected(callerId, msg.netId, msg.skinID, "无法反查该 client 的 netId");
                InteropDiagnostics.WarnOnce("SkinMessageHandler.SkinCallerNetId", $"服务端无法反查客户端 {callerId} 的 netId，皮肤切换请求已拒绝。");
                return;
            }

            if (callerNetId != msg.netId)
            {
                CommsTrace.HostRejected(callerId, msg.netId, msg.skinID, $"netId 不一致（当前实体 netId {callerNetId}）");
                WarnCallerThrottled(callerId, $"服务端：忽略 client {callerId} 的皮肤切换请求（上报 netId {msg.netId} 与当前实体 netId {callerNetId} 不一致）。");
                return;
            }

            BindClientNetId(callerId, msg.netId);
            Patches.SkinCacheBroadcaster.NotifyClientWorldReady(callerId, replayImmediately: false);

            bool isDedicated = SessionConsumer.IsDedicatedServer;
            bool isHostLocal = !isDedicated
                && RosterConsumer.TryGetLocalNetBody(out _, out uint hostLocalNetId, out _)
                && hostLocalNetId != 0
                && hostLocalNetId == msg.netId;
            if (!isHostLocal)
            {
                if (isDedicated)
                {
                    string trackedRenderId = !string.IsNullOrEmpty(msg.contentHash) ? msg.contentHash : msg.skinID;
                    RecordRemoteSkin(msg.netId, msg.skinID, msg.contentHash, trackedRenderId, msg.charType, waitingForPack: false, ownerClientId: callerId);
                }
                else
                {
                    string localId = ContentSkinResolver.TryResolveExistingLocal(msg.skinID, msg.contentHash);
                    if (localId != null)
                    {
                        RecordRemoteSkin(msg.netId, msg.skinID, msg.contentHash, localId, msg.charType, waitingForPack: false, ownerClientId: callerId);
                        ApplySkinToPlayer(msg.netId, localId, msg.skinID, msg.charType);
                    }
                    else
                    {
                        string pendingRenderId = !string.IsNullOrEmpty(msg.contentHash) ? msg.contentHash : msg.skinID;
                        RecordRemoteSkin(msg.netId, msg.skinID, msg.contentHash, pendingRenderId, msg.charType, waitingForPack: true, ownerClientId: callerId);
                        bool hostSyncEnabled = SkinSync.Settings != null && SkinSync.Settings.EnableSkinPackSync.Value;
                        if (hostSyncEnabled)
                        {
                            RequestPackFromHostToClient(callerId, msg.skinID, msg.contentHash, msg.netId);
                        }
                    }
                }
            }

            IInteropWriter writer = ChannelConsumer.CreateWriter(SkinNetworkIDs.SkinChangeMessageId);
            SkinMessageCodec.WriteSkinChange(writer, msg);
            int recipients = ChannelConsumer.ForwardExcept((ushort)callerId, writer, SkinNetworkIDs.SkinChangeMessageId);
            CommsTrace.HostBroadcast(msg.skinID, msg.netId, recipients, callerId);

            Patches.SkinCacheBroadcaster.RecordSkin(msg.netId, msg.skinID, msg.contentHash, msg.charType);
        }

        internal static void OnServerClientWorldReady(uint callerId, IInteropReader reader)
        {
            if (reader != null && reader.RemainingBytes >= 4)
            {
                reader.GetUInt();
            }
            if (!TryConsumeClientToken(callerId)) return;

            double now = NowSec();
            if (_lastWorldReadyAt.TryGetValue(callerId, out double lastAt) && now - lastAt < WorldReadyCooldownSec)
            {
                return;
            }
            _lastWorldReadyAt[callerId] = now;
            Patches.SkinCacheBroadcaster.NotifyClientWorldReady(callerId, replayImmediately: true);
        }

        private static void ApplySkinToPlayer(uint netId, string renderId, string declaredSkinName, int charType = 0)
        {
            if (!RosterConsumer.TryGetNetBodyFromId(netId, out _, out GameObject playerObj, out _))
            {
                Patches.PendingSkinApplier.Enqueue(netId, renderId, "NetBody 未注册", charType);
                SkinSyncMod.ModLog.Info($"NetBody netId {netId} 暂未注册，已加入待应用队列：{renderId}");
                return;
            }
            if (playerObj == null)
            {
                Patches.PendingSkinApplier.Enqueue(netId, renderId, "NetBody 已注册但角色对象为空", charType);
                return;
            }
            AccessoryAttacher.BindPendingOverrides(netId, playerObj);
            TailDeformConfig.BindPendingOverrides(netId, playerObj);
            SkinApplier.ApplySkinToPlayer(playerObj, renderId, charType);
        }
    }
}
