using System;
using System.Collections.Generic;
using SkinSyncMod.Interop;
using SkinSyncMod.Interop.Consumers;
using SkinSyncMod.Network;

namespace SkinSyncMod
{
    /// <summary>处理服务端与客户端的皮肤包请求、带 TTL 上传授权、中继等待队列、整包/分片解包与周期退避重拉。</summary>
    internal static partial class SkinMessageHandlers
    {
        private const double PackWaiterTtlSec = 60.0;
        private const double PackUploadGrantTtlSec = 60.0;
        private const double PackCooldownTtlSec = 30.0;
        private const int MaxTrackedWaiterGroups = 128;
        private const int MaxUploadGrants = 128;

        private sealed class PendingPackWaiterGroup
        {
            public string SkinName;
            public string ExpectedHash;
            public double ExpiresAt;
            public readonly HashSet<uint> Waiters = new HashSet<uint>();
        }

        private sealed class PackUploadGrant
        {
            public uint AllowedClientId;
            public string SkinName;
            public string ExpectedHash;
            public double ExpiresAt;
        }

        private static readonly Dictionary<string, PendingPackWaiterGroup> _pendingPackRequesters
            = new Dictionary<string, PendingPackWaiterGroup>(StringComparer.Ordinal);
        private static readonly Dictionary<string, double> _lastForwardedRequestAt
            = new Dictionary<string, double>(StringComparer.Ordinal);
        private static readonly Dictionary<CallerSkinKey, double> _lastPackRequestAt
            = new Dictionary<CallerSkinKey, double>();
        private static readonly List<PackUploadGrant> _uploadGrants = new List<PackUploadGrant>();

        private static void ClearPackSyncTracking()
        {
            _pendingPackRequesters.Clear();
            _lastForwardedRequestAt.Clear();
            _lastPackRequestAt.Clear();
            _uploadGrants.Clear();
        }

        private static void RemoveClientFromPackTracking(uint clientId)
        {
            List<string> emptyKeys = null;
            foreach (var kv in _pendingPackRequesters)
            {
                kv.Value.Waiters.Remove(clientId);
                if (kv.Value.Waiters.Count == 0) (emptyKeys ?? (emptyKeys = new List<string>())).Add(kv.Key);
            }
            if (emptyKeys != null)
            {
                for (int i = 0; i < emptyKeys.Count; i++) _pendingPackRequesters.Remove(emptyKeys[i]);
            }

            for (int i = _uploadGrants.Count - 1; i >= 0; i--)
            {
                if (_uploadGrants[i].AllowedClientId == clientId) _uploadGrants.RemoveAt(i);
            }

            List<CallerSkinKey> staleReqKeys = null;
            foreach (var kv in _lastPackRequestAt)
            {
                if (kv.Key.CallerId == clientId) (staleReqKeys ?? (staleReqKeys = new List<CallerSkinKey>())).Add(kv.Key);
            }
            if (staleReqKeys != null)
            {
                for (int i = 0; i < staleReqKeys.Count; i++) _lastPackRequestAt.Remove(staleReqKeys[i]);
            }
        }

        internal static string MakePackRequestKey(string skinId, string contentHash)
            => SkinPackCodec.IsHashLike(contentHash) ? (skinId + "|" + contentHash) : (skinId ?? string.Empty);

        /// <summary>签发带 TTL 的皮肤包上传授权，将来源、皮肤名与期望哈希绑定以防越权或假包投毒。</summary>
        internal static void GrantPackUpload(uint allowedClientId, string skinId, string expectedHash)
        {
            if (!SkinPathResolver.IsSafeSkinName(skinId)) return;
            string normHash = SkinPackCodec.IsHashLike(expectedHash) ? expectedHash : null;
            double expiresAt = NowSec() + PackUploadGrantTtlSec;

            for (int i = 0; i < _uploadGrants.Count; i++)
            {
                var g = _uploadGrants[i];
                if (g.AllowedClientId == allowedClientId
                    && string.Equals(g.SkinName, skinId, StringComparison.Ordinal)
                    && string.Equals(g.ExpectedHash ?? string.Empty, normHash ?? string.Empty, StringComparison.Ordinal))
                {
                    g.ExpiresAt = expiresAt;
                    return;
                }
            }

            PruneExpiredPackTracking();
            if (_uploadGrants.Count >= MaxUploadGrants) _uploadGrants.RemoveAt(0);
            _uploadGrants.Add(new PackUploadGrant
            {
                AllowedClientId = allowedClientId,
                SkinName = skinId,
                ExpectedHash = normHash,
                ExpiresAt = expiresAt,
            });
        }

        private static bool HasMatchingUploadGrant(uint callerId, string skinId, string hashToVerify, bool strictHashMatch)
        {
            double now = NowSec();
            string normHash = SkinPackCodec.IsHashLike(hashToVerify) ? hashToVerify : null;
            for (int i = _uploadGrants.Count - 1; i >= 0; i--)
            {
                var g = _uploadGrants[i];
                if (g.ExpiresAt <= now)
                {
                    _uploadGrants.RemoveAt(i);
                    continue;
                }
                if (g.AllowedClientId != 0 && g.AllowedClientId != callerId) continue;

                // 同内容异名场景：若精确哈希匹配未过期授权，允许通过以交付给按哈希等待的客机。
                bool hashExact = normHash != null
                    && g.ExpectedHash != null
                    && string.Equals(g.ExpectedHash, normHash, StringComparison.Ordinal);
                if (hashExact) return true;

                if (!string.Equals(g.SkinName, skinId, StringComparison.Ordinal)) continue;
                if (g.ExpectedHash == null) return true;
                if (!strictHashMatch && normHash == null) return true;
            }
            return false;
        }

        private static bool HasMatchingActiveWaiter(string skinId, string hashToVerify, bool strictHashMatch)
        {
            double now = NowSec();
            string normHash = SkinPackCodec.IsHashLike(hashToVerify) ? hashToVerify : null;
            foreach (var kv in _pendingPackRequesters)
            {
                PendingPackWaiterGroup g = kv.Value;
                if (g == null || g.Waiters.Count == 0 || g.ExpiresAt <= now) continue;

                if (normHash != null
                    && g.ExpectedHash != null
                    && string.Equals(g.ExpectedHash, normHash, StringComparison.Ordinal))
                {
                    return true;
                }
                if (strictHashMatch) continue;
                if (!string.Equals(g.SkinName, skinId, StringComparison.Ordinal)) continue;
                if (g.ExpectedHash == null || normHash == null) return true;
            }
            return false;
        }

        private static bool TryGetCallerWornSkin(uint callerId, string skinId, out string declaredHash)
        {
            declaredHash = null;
            if (!RosterConsumer.TryGetNetBodyOfClient(callerId, out uint cNetId) || cNetId == 0)
            {
                if (!TryGetNetIdForClient(callerId, out cNetId) || cNetId == 0) return false;
            }
            if (_remoteSkinByNetId.TryGetValue(cNetId, out RemoteSkinRecord rec)
                && string.Equals(rec.SkinName, skinId, StringComparison.Ordinal))
            {
                declaredHash = rec.ContentHash;
                return true;
            }
            if (Patches.SkinCacheBroadcaster.TryGetRecordedSkinInfo(cNetId, out string cachedName, out string cachedHash, out _)
                && string.Equals(cachedName, skinId, StringComparison.Ordinal))
            {
                declaredHash = cachedHash;
                return true;
            }
            return false;
        }

        internal static bool IsAuthorizedPackUpload(uint callerId, string skinId)
            => IsAuthorizedPackUpload(callerId, skinId, null);

        /// <summary>首片或单包入口鉴权：校验来源、皮肤名与（若携带）声明哈希是否匹配未过期授权、活跃请求或发送者所穿皮肤。</summary>
        internal static bool IsAuthorizedPackUpload(uint callerId, string skinId, string declaredChunkHash)
        {
            if (!SkinPathResolver.IsSafeSkinName(skinId)) return false;

            if (HasMatchingUploadGrant(callerId, skinId, declaredChunkHash, strictHashMatch: false))
            {
                return true;
            }

            if (TryGetCallerWornSkin(callerId, skinId, out string wornHash))
            {
                bool chunkHashConflict = SkinPackCodec.IsHashLike(declaredChunkHash)
                    && SkinPackCodec.IsHashLike(wornHash)
                    && !string.Equals(declaredChunkHash, wornHash, StringComparison.Ordinal);
                if (!chunkHashConflict) return true;
            }

            if (HasMatchingActiveWaiter(skinId, declaredChunkHash, strictHashMatch: false))
            {
                return true;
            }

            WarnCallerThrottled(callerId, $"服务端：拒绝来自 client {callerId} 未经请求或哈希冲突的皮肤包 {skinId}。");
            return false;
        }

        /// <summary>完整包解码算出 actualHash 后执行强校验：必须命中匹配 actualHash 的未过期授权、活跃等待项或发送者本人所穿皮肤哈希。</summary>
        internal static bool VerifyAuthorizedCompletedPack(uint callerId, string skinId, string actualHash)
        {
            if (!SkinPathResolver.IsSafeSkinName(skinId) || !SkinPackCodec.IsHashLike(actualHash)) return false;

            if (HasMatchingUploadGrant(callerId, skinId, actualHash, strictHashMatch: true))
            {
                return true;
            }
            if (HasMatchingActiveWaiter(skinId, actualHash, strictHashMatch: true))
            {
                return true;
            }
            if (TryGetCallerWornSkin(callerId, skinId, out string wornHash))
            {
                if (string.Equals(wornHash, actualHash, StringComparison.Ordinal)) return true;
                if (string.IsNullOrEmpty(wornHash) && HasMatchingActiveWaiter(skinId, null, strictHashMatch: false)) return true;
            }

            WarnCallerThrottled(callerId, $"服务端：拒绝来自 client {callerId} 内容哈希未获授权的皮肤包 {skinId}（actualHash={actualHash}）。");
            return false;
        }

        private static bool RegisterPackWaiter(string skinId, string expectedHash, uint waiterClientId)
        {
            string normHash = SkinPackCodec.IsHashLike(expectedHash) ? expectedHash : null;
            string packKey = MakePackRequestKey(skinId, normHash);
            double now = NowSec();
            bool hadActiveWaiters = _pendingPackRequesters.TryGetValue(packKey, out PendingPackWaiterGroup group)
                && group != null
                && group.ExpiresAt > now
                && group.Waiters.Count > 0;
            if (group == null)
            {
                if (_pendingPackRequesters.Count >= MaxTrackedWaiterGroups) PruneExpiredPackTracking();
                if (_pendingPackRequesters.Count >= MaxTrackedWaiterGroups) EvictOldestWaiterGroup();
                group = new PendingPackWaiterGroup
                {
                    SkinName = skinId,
                    ExpectedHash = normHash,
                };
                _pendingPackRequesters[packKey] = group;
            }
            else if (group.ExpiresAt <= now)
            {
                group.Waiters.Clear();
            }

            group.ExpiresAt = now + PackWaiterTtlSec;
            group.Waiters.Add(waiterClientId);
            return hadActiveWaiters;
        }

        private static void EvictOldestWaiterGroup()
        {
            string oldestKey = null;
            double oldestExpiry = double.MaxValue;
            foreach (var kv in _pendingPackRequesters)
            {
                if (kv.Value.ExpiresAt < oldestExpiry)
                {
                    oldestExpiry = kv.Value.ExpiresAt;
                    oldestKey = kv.Key;
                }
            }
            if (oldestKey != null) _pendingPackRequesters.Remove(oldestKey);
        }

        /// <summary>取出所有匹配该 (skinId, actualHash) 的未过期等待者（含同内容异名哈希等待者），保留各自原始请求皮肤名。</summary>
        private static List<KeyValuePair<string, uint>> TakeMatchingPackWaiters(string skinId, string actualHash)
        {
            double now = NowSec();
            List<string> matchedKeys = null;
            foreach (var kv in _pendingPackRequesters)
            {
                PendingPackWaiterGroup g = kv.Value;
                if (g == null || g.ExpiresAt <= now || g.Waiters.Count == 0)
                {
                    (matchedKeys ?? (matchedKeys = new List<string>())).Add(kv.Key);
                    continue;
                }
                bool matchByHash = !string.IsNullOrEmpty(actualHash)
                    && !string.IsNullOrEmpty(g.ExpectedHash)
                    && string.Equals(g.ExpectedHash, actualHash, StringComparison.Ordinal);
                bool matchLegacyByName = string.IsNullOrEmpty(g.ExpectedHash)
                    && string.Equals(g.SkinName, skinId, StringComparison.Ordinal);
                if (matchByHash || matchLegacyByName)
                {
                    (matchedKeys ?? (matchedKeys = new List<string>())).Add(kv.Key);
                }
            }
            if (matchedKeys == null) return null;

            List<KeyValuePair<string, uint>> deliveries = null;
            var seenClients = new HashSet<uint>();
            for (int i = 0; i < matchedKeys.Count; i++)
            {
                string key = matchedKeys[i];
                if (!_pendingPackRequesters.TryGetValue(key, out PendingPackWaiterGroup g)) continue;
                _pendingPackRequesters.Remove(key);
                if (g == null || g.ExpiresAt <= now || g.Waiters.Count == 0) continue;

                foreach (uint waiter in g.Waiters)
                {
                    if (seenClients.Add(waiter))
                    {
                        (deliveries ?? (deliveries = new List<KeyValuePair<string, uint>>()))
                            .Add(new KeyValuePair<string, uint>(g.SkinName, waiter));
                    }
                }
                g.Waiters.Clear();
            }
            return deliveries;
        }

        /// <summary>清理已过期的等待队列、请求冷却表与上传授权表，防止长局会话缓存无限增长。</summary>
        internal static void PruneExpiredPackTracking()
        {
            double now = NowSec();

            List<string> expiredGroups = null;
            foreach (var kv in _pendingPackRequesters)
            {
                if (kv.Value == null || kv.Value.ExpiresAt <= now || kv.Value.Waiters.Count == 0)
                    (expiredGroups ?? (expiredGroups = new List<string>())).Add(kv.Key);
            }
            if (expiredGroups != null)
            {
                for (int i = 0; i < expiredGroups.Count; i++) _pendingPackRequesters.Remove(expiredGroups[i]);
            }

            for (int i = _uploadGrants.Count - 1; i >= 0; i--)
            {
                if (_uploadGrants[i].ExpiresAt <= now) _uploadGrants.RemoveAt(i);
            }

            List<string> expiredForward = null;
            foreach (var kv in _lastForwardedRequestAt)
            {
                if (now - kv.Value >= PackCooldownTtlSec)
                    (expiredForward ?? (expiredForward = new List<string>())).Add(kv.Key);
            }
            if (expiredForward != null)
            {
                for (int i = 0; i < expiredForward.Count; i++) _lastForwardedRequestAt.Remove(expiredForward[i]);
            }

            List<CallerSkinKey> expiredReq = null;
            foreach (var kv in _lastPackRequestAt)
            {
                if (now - kv.Value >= PackCooldownTtlSec)
                    (expiredReq ?? (expiredReq = new List<CallerSkinKey>())).Add(kv.Key);
            }
            if (expiredReq != null)
            {
                for (int i = 0; i < expiredReq.Count; i++) _lastPackRequestAt.Remove(expiredReq[i]);
            }
        }

        private static void RequestPackFromHostToClient(uint targetClientId, string skinId, string contentHash, uint netId)
        {
            uint hostMarker = RosterConsumer.TryGetLocalClientId(out uint hostCid) ? hostCid : 0u;
            RegisterPackWaiter(skinId, contentHash, hostMarker);
            GrantPackUpload(targetClientId, skinId, contentHash);
            if (string.IsNullOrEmpty(contentHash) || ContentSkinResolver.TryAcquireRetrySlot(contentHash, out _, allowAutoRetry: true))
            {
                MultiplayerSender.ServerSendSkinPackRequestToClient(targetClientId, skinId, contentHash);
                SkinSyncMod.ModLog.Info($"主机本地缺少皮肤内容 {skinId}（hash={contentHash}），已直接向 client {targetClientId} 请求皮肤包（netId {netId}）。");
            }
        }

        /// <summary>周期驱动：回收闲置分片与过期追踪表，并对仍处于 WaitingForPack 的远端记录执行带退避的自动重试拉包。</summary>
        internal static void TickPendingPackRetries()
        {
            SkinPackChunkAssembler.PruneExpired();
            PruneExpiredPackTracking();

            if (!SessionConsumer.IsRunning || SessionConsumer.IsDedicatedServer) return;
            if (SkinSync.Settings == null || !SkinSync.Settings.EnableSkinPackSync.Value) return;
            if (_remoteSkinByNetId.Count == 0) return;

            var netIds = new List<uint>(_remoteSkinByNetId.Keys);
            for (int i = 0; i < netIds.Count; i++)
            {
                uint netId = netIds[i];
                if (!_remoteSkinByNetId.TryGetValue(netId, out RemoteSkinRecord rec) || !rec.WaitingForPack) continue;
                if (string.IsNullOrEmpty(rec.SkinName) || !SkinPackCodec.IsHashLike(rec.ContentHash)) continue;

                // 本地可能已经通过其他玩家拿到同内容包，直接收口补应用。
                string existing = ContentSkinResolver.TryResolveExistingLocal(rec.SkinName, rec.ContentHash);
                if (existing != null)
                {
                    rec.RenderId = existing;
                    rec.WaitingForPack = false;
                    _remoteSkinByNetId[netId] = rec;
                    ContentSkinResolver.OnPackArrived(rec.ContentHash);
                    ApplySkinToPlayer(netId, existing, rec.SkinName, rec.CharType);
                    continue;
                }

                if (!ContentSkinResolver.TryAcquireRetrySlot(rec.ContentHash, out int attempt, allowAutoRetry: true))
                {
                    continue;
                }

                if (SessionConsumer.IsServer)
                {
                    uint hostMarker = RosterConsumer.TryGetLocalClientId(out uint hostCid) ? hostCid : 0u;
                    RegisterPackWaiter(rec.SkinName, rec.ContentHash, hostMarker);
                    if (rec.OwnerClientId != 0 && RosterConsumer.IsClientInRoster(rec.OwnerClientId))
                    {
                        GrantPackUpload(rec.OwnerClientId, rec.SkinName, rec.ContentHash);
                        MultiplayerSender.ServerSendSkinPackRequestToClient(rec.OwnerClientId, rec.SkinName, rec.ContentHash);
                        SkinSyncMod.ModLog.Info($"主机：重发皮肤包请求 {rec.SkinName}（hash={rec.ContentHash}）至 client {rec.OwnerClientId}（第 {attempt}/{ContentSkinResolver.MaxAutoRetryAttempts} 次）");
                    }
                    else
                    {
                        GrantPackUpload(0u, rec.SkinName, rec.ContentHash);
                        IInteropWriter writer = ChannelConsumer.CreateWriter(SkinNetworkIDs.SkinPackRequestMessageId);
                        SkinMessageCodec.WriteSkinPackRequest(writer, new SkinPackRequestMessage { skinID = rec.SkinName, contentHash = rec.ContentHash });
                        ChannelConsumer.ForwardExcept((ushort)hostMarker, writer, SkinNetworkIDs.SkinPackRequestMessageId);
                        SkinSyncMod.ModLog.Info($"主机：广播重发皮肤包请求 {rec.SkinName}（hash={rec.ContentHash}，第 {attempt}/{ContentSkinResolver.MaxAutoRetryAttempts} 次）");
                    }
                }
                else
                {
                    MultiplayerSender.SendSkinPackRequest(rec.SkinName, rec.ContentHash);
                    SkinSyncMod.ModLog.Info($"客户端：重发皮肤包请求 {rec.SkinName}（hash={rec.ContentHash}，第 {attempt}/{ContentSkinResolver.MaxAutoRetryAttempts} 次）");
                }
            }
        }

        /// <summary>皮肤包解包完成后，为所有等待该内容哈希（或旧版按名等待）的远端实体补齐应用并绑定覆盖。</summary>
        internal static int ApplyPendingRemoteSkinsForArrivedPack(string unpackedSkinName, string actualHash)
        {
            if (_remoteSkinByNetId.Count == 0) return 0;
            var netIds = new List<uint>(_remoteSkinByNetId.Keys);
            int applied = 0;
            for (int i = 0; i < netIds.Count; i++)
            {
                uint netId = netIds[i];
                if (!_remoteSkinByNetId.TryGetValue(netId, out RemoteSkinRecord rec)) continue;

                bool matchedByHash = !string.IsNullOrEmpty(actualHash)
                    && !string.IsNullOrEmpty(rec.ContentHash)
                    && string.Equals(rec.ContentHash, actualHash, StringComparison.Ordinal);
                bool matchedLegacyByName = string.IsNullOrEmpty(rec.ContentHash)
                    && string.Equals(rec.SkinName, unpackedSkinName, StringComparison.Ordinal);
                if (!matchedByHash && !matchedLegacyByName) continue;

                string resolvedRenderId = ContentSkinResolver.TryResolveExistingLocal(rec.SkinName, rec.ContentHash)
                    ?? (!string.IsNullOrEmpty(actualHash) ? actualHash : unpackedSkinName);
                rec.RenderId = resolvedRenderId;
                rec.WaitingForPack = false;
                _remoteSkinByNetId[netId] = rec;

                if (!SessionConsumer.IsDedicatedServer)
                {
                    ApplySkinToPlayer(netId, resolvedRenderId, rec.SkinName, rec.CharType);
                }
                applied++;
            }
            return applied;
        }

        internal static void OnServerSkinPackRequest(uint callerId, IInteropReader reader)
        {
            var msg = SkinMessageCodec.ReadSkinPackRequest(reader);
            if (!TryConsumeClientToken(callerId)) return;
            if (!SkinPathResolver.IsSafeSkinName(msg.skinID)) return;

            string packKey = MakePackRequestKey(msg.skinID, msg.contentHash);
            double now = NowSec();
            var reqKey = new CallerSkinKey(callerId, packKey);
            if (_lastPackRequestAt.TryGetValue(reqKey, out double lastReqAt)
                && now - lastReqAt < PackRequestForwardCooldownSec)
            {
                return;
            }
            _lastPackRequestAt[reqKey] = now;

            bool hostSyncEnabled = !SessionConsumer.IsDedicatedServer
                && SkinSync.Settings != null
                && SkinSync.Settings.EnableSkinPackSync.Value;
            bool localPersistAllow = SkinSync.Settings != null && SkinSync.Settings.AllowPeersPersistMyPack.Value;
            if (SkinPackCodec.TryPackForShare(
                msg.skinID,
                msg.contentHash,
                localPersistAllow,
                out byte[] local,
                out bool effectiveAllow,
                allowLocalOwned: hostSyncEnabled))
            {
                if (MultiplayerSender.ServerSendSkinPackDataToClient(callerId, local, effectiveAllow))
                {
                    SkinSyncMod.ModLog.Info($"服务端：已把皮肤包 {msg.skinID}（hash={msg.contentHash ?? "any"}）直接回给 client {callerId}（allowPersist={effectiveAllow}）");
                }
                return;
            }

            bool hadActiveWaiters = RegisterPackWaiter(msg.skinID, msg.contentHash, callerId);
            GrantPackUpload(0u, msg.skinID, msg.contentHash);

            // 仅当存在未交割等待者且仍在合并窗口内时抑制重复广播，避免上一轮刚交割后新加入客机的请求被静默吞掉。
            if (hadActiveWaiters
                && _lastForwardedRequestAt.TryGetValue(packKey, out double lastAt)
                && now - lastAt < PackRequestForwardCooldownSec)
            {
                return;
            }
            _lastForwardedRequestAt[packKey] = now;

            IInteropWriter writer = ChannelConsumer.CreateWriter(SkinNetworkIDs.SkinPackRequestMessageId);
            SkinMessageCodec.WriteSkinPackRequest(writer, msg);
            ChannelConsumer.ForwardExcept((ushort)callerId, writer, SkinNetworkIDs.SkinPackRequestMessageId);
            SkinSyncMod.ModLog.Info($"服务端：转发皮肤包请求 {msg.skinID}（hash={msg.contentHash ?? "any"}）给其他 client");
        }

        internal static void OnClientSkinPackRequest(uint callerId, IInteropReader reader)
        {
            var msg = SkinMessageCodec.ReadSkinPackRequest(reader);
            if (!SkinPathResolver.IsSafeSkinName(msg.skinID)) return;
            if (SkinSync.Settings == null || !SkinSync.Settings.EnableSkinPackSync.Value) return;

            if (!SkinPackCodec.TryPackForShare(
                msg.skinID,
                msg.contentHash,
                SkinSync.Settings.AllowPeersPersistMyPack.Value,
                out byte[] local,
                out bool effectiveAllow))
            {
                return;
            }
            if (MultiplayerSender.SendSkinPackData(local, effectiveAllow))
            {
                SkinSyncMod.ModLog.Info($"客户端：响应皮肤包请求 {msg.skinID}（hash={msg.contentHash ?? "any"}，{local.Length} bytes, allowPersist={effectiveAllow}）");
            }
        }

        internal static void OnServerSkinPackData(uint callerId, IInteropReader reader)
        {
            var msg = SkinMessageCodec.ReadSkinPackData(reader);
            if (!TryConsumeClientToken(callerId)) return;
            if (msg.payload == null || msg.payload.Length == 0 || msg.payload.Length > ushort.MaxValue) return;
            ProcessServerCompleteSkinPack(callerId, msg.payload, msg.allowPersist);
        }

        internal static void OnServerSkinPackChunk(uint callerId, IInteropReader reader)
        {
            var msg = SkinMessageCodec.ReadSkinPackChunk(reader);
            if (!SkinPackChunkAssembler.IsExpectedFollowUpChunk(callerId, msg)
                && !TryConsumeClientToken(callerId))
            {
                return;
            }
            if (SkinPackChunkAssembler.TryPushChunk(callerId, msg, out byte[] complete, out bool allowPersist, out string chunkHash))
            {
                ProcessServerCompleteSkinPack(callerId, complete, allowPersist, chunkHash);
            }
        }

        internal static void ProcessServerCompleteSkinPack(uint callerId, byte[] payload, bool allowPersist, string expectedHash = null)
        {
            if (payload == null || !SkinPackCodec.TryPeekSkinId(payload, payload.Length, out string peekedId))
            {
                return;
            }
            if (!IsAuthorizedPackUpload(callerId, peekedId, expectedHash))
            {
                return;
            }
            if (!SkinPackCodec.ValidatePack(payload, out string skinID, out string actualHash))
            {
                return;
            }
            if (!string.IsNullOrEmpty(expectedHash)
                && !string.Equals(expectedHash, actualHash, StringComparison.Ordinal))
            {
                SkinSyncMod.ModLog.Warning($"服务端：来自 client {callerId} 的皮肤包 {skinID} 哈希不匹配（声明 {expectedHash}，实际 {actualHash}），已丢弃。");
                return;
            }
            if (!VerifyAuthorizedCompletedPack(callerId, skinID, actualHash))
            {
                return;
            }

            bool isDedicated = SessionConsumer.IsDedicatedServer;
            bool hostSyncEnabled = !isDedicated && SkinSync.Settings != null && SkinSync.Settings.EnableSkinPackSync.Value;
            bool hostHasSameLocal = SkinPathResolver.HasLocalCustomSkin(skinID)
                && string.Equals(SkinPackCodec.ComputeContentHash(skinID), actualHash, StringComparison.Ordinal);
            bool unpackedForHost = false;

            if (!hostSyncEnabled || hostHasSameLocal)
            {
                SkinSyncMod.ModLog.Info($"服务端：收到 client {callerId} 的皮肤包 {skinID}（hash={actualHash}，{payload.Length} bytes），仅安全校验并中继单播（hostSync={hostSyncEnabled}, hostHasSameLocal={hostHasSameLocal}）。");
            }
            else
            {
                bool persist = SkinSync.Settings.SkinPackPersistOnDisk.Value && allowPersist;
                // 即使主机本地已有同名皮肤，只要内容哈希不同就必须解包到 _received/<actualHash> 而不改动 CustomSprites/<skinID>。
                if (!SkinPackCodec.UnpackAndCache(payload, actualHash, persist, out skinID, out actualHash, remoteAllowPersist: allowPersist)) return;
                unpackedForHost = true;
                SkinSyncMod.ModLog.Info($"服务端：收到 client {callerId} 的皮肤包 {skinID}（hash={actualHash}，{payload.Length} bytes, allowPersist={allowPersist}），本机 persist={persist}");
            }

            List<KeyValuePair<string, uint>> deliveries = TakeMatchingPackWaiters(skinID, actualHash);
            if (deliveries != null)
            {
                bool hasLocalCid = RosterConsumer.TryGetLocalClientId(out uint hostCid);
                for (int i = 0; i < deliveries.Count; i++)
                {
                    string requestedName = deliveries[i].Key;
                    uint waiter = deliveries[i].Value;
                    if (waiter == callerId || (hasLocalCid && waiter == hostCid))
                    {
                        continue;
                    }
                    // 同内容异名等待者按其原始请求名重建包头交付，避免旧包头导致接收方名不副实。
                    byte[] payloadToSend = string.Equals(requestedName, skinID, StringComparison.Ordinal)
                        ? payload
                        : (SkinPackCodec.RebuildPackWithSkinId(payload, requestedName) ?? payload);
                    MultiplayerSender.ServerSendSkinPackDataToClient(waiter, payloadToSend, allowPersist);
                }
            }

            if (unpackedForHost)
            {
                ContentSkinResolver.OnPackArrived(actualHash);
                SkinApplier.ReapplyForSkin(skinID);
                if (!string.IsNullOrEmpty(actualHash)) SkinApplier.ReapplyForSkin(actualHash);
                ApplyPendingRemoteSkinsForArrivedPack(skinID, actualHash);
            }
        }

        internal static void OnClientSkinPackData(uint callerId, IInteropReader reader)
        {
            var msg = SkinMessageCodec.ReadSkinPackData(reader);
            if (SkinSync.Settings == null || !SkinSync.Settings.EnableSkinPackSync.Value) return;
            if (msg.payload == null || msg.payload.Length == 0 || msg.payload.Length > ushort.MaxValue) return;
            ProcessClientCompleteSkinPack(msg.payload, msg.allowPersist);
        }

        internal static void OnClientSkinPackChunk(uint callerId, IInteropReader reader)
        {
            var msg = SkinMessageCodec.ReadSkinPackChunk(reader);
            if (SkinSync.Settings == null || !SkinSync.Settings.EnableSkinPackSync.Value) return;
            if (SkinPackChunkAssembler.TryPushChunk(ushort.MaxValue, msg, out byte[] complete, out bool allowPersist, out string chunkHash))
            {
                ProcessClientCompleteSkinPack(complete, allowPersist, chunkHash);
            }
        }

        internal static void ProcessClientCompleteSkinPack(byte[] payload, bool allowPersist, string expectedHash = null)
        {
            bool persist = SkinSync.Settings != null && SkinSync.Settings.SkinPackPersistOnDisk.Value && allowPersist;
            // 走带哈希校验的解包：本机有同名自有皮肤时按内容寻址另存到 _received/<hash>，不再整包丢弃。
            if (!SkinPackCodec.UnpackAndCache(payload, expectedHash, persist,
                    out string skinID, out string actualHash, remoteAllowPersist: allowPersist))
            {
                ContentSkinResolver.OnPackArrived(expectedHash);
                if (SkinPackCodec.TryPeekSkinId(payload, payload != null ? payload.Length : 0, out string peeked)
                    && !SkinPathResolver.HasLocalCustomSkin(peeked))
                {
                    SkinApplier.ClearRequestedPack(peeked);
                }
                return;
            }
            SkinSyncMod.ModLog.Info($"客户端：收到皮肤包 {skinID}（hash={actualHash}，{payload.Length} bytes, allowPersist={allowPersist}），本机 persist={persist}");

            ContentSkinResolver.OnPackArrived(actualHash);
            SkinApplier.ReapplyForSkin(skinID);
            // 同名不同内容时渲染用的是 hash 形态的 id，这里再按它刷一次，并为等待中的远端 netId 补应用。
            if (!string.IsNullOrEmpty(actualHash)) SkinApplier.ReapplyForSkin(actualHash);
            ApplyPendingRemoteSkinsForArrivedPack(skinID, actualHash);
        }
    }
}
