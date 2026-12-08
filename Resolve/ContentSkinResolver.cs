using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace SkinSyncMod
{
    /// <summary>
    /// 把消息里的 (皮肤名, 内容哈希) 解析成本地可渲染的皮肤 id，并统一管理内容寻址拉包的退避重试状态。
    /// </summary>
    /// <remarks>
    /// 皮肤名与内容解耦后的核心判定：
    /// 1. 本地有同名皮肤且其内容哈希与广播一致 → 直接用名字（用户自己那份就是对的）。
    /// 2. 本地已持有该哈希的收包 → 用哈希当 id（渲染时由 SkinPathResolver 指向 _received/&lt;hash&gt;）。
    /// 3. 都没有 → 向对端请求皮肤包，并由周期轮询按指数退避重试直至包到齐、换肤、离场或达重试上限。
    /// 哈希为空说明对方是旧版本，退回纯按名字的行为。
    /// </remarks>
    internal static class ContentSkinResolver
    {
        internal const int MaxAutoRetryAttempts = 5;
        private static readonly float[] RetryBackoffSeconds = { 4f, 8f, 16f, 30f, 30f };
        private static readonly Stopwatch _clock = Stopwatch.StartNew();

        private struct RetryState
        {
            public int Attempts;
            public float NextAllowedAt;
        }

        /// <summary>已发起请求的内容哈希退避状态，用于防止请求风暴并在丢包/超时后按退避自动重试。</summary>
        private static readonly Dictionary<string, RetryState> _retryByHash
            = new Dictionary<string, RetryState>(StringComparer.Ordinal);

        /// <summary>仅查询本机是否已持有与 (name, hash) 匹配的可用皮肤 id，不发起任何网络请求。</summary>
        internal static string TryResolveExistingLocal(string name, string hash)
        {
            // 旧版本消息没有哈希，保持原来的按名字行为。
            if (string.IsNullOrEmpty(hash)) return name;

            if (!string.IsNullOrEmpty(name) && SkinPathResolver.HasLocalCustomSkin(name))
            {
                if (string.Equals(SkinPackCodec.ComputeContentHash(name), hash, StringComparison.Ordinal))
                {
                    return name;
                }
            }

            if (SkinPackCodec.HasReceivedPack(hash)) return hash;
            return null;
        }

        /// <summary>解析本地可用 id；返回 null 表示内容尚未到本地，并在允许同步时自动带哈希拉包。</summary>
        internal static string ResolveLocal(string name, string hash)
        {
            string existing = TryResolveExistingLocal(name, hash);
            if (existing != null) return existing;

            if (SkinSync.Settings == null || SkinSync.Settings.EnableSkinPackSync.Value)
            {
                RequestPack(name, hash);
            }
            return null;
        }

        /// <summary>尝试为指定哈希占用一次拉包退避槽位；未到下次重试时间或已达上限时返回 false。</summary>
        internal static bool TryAcquireRetrySlot(string hash, out int attemptNumber, bool allowAutoRetry = true)
        {
            attemptNumber = 0;
            if (!SkinPackCodec.IsHashLike(hash)) return false;

            float now = ReadRealtimeSafe();
            if (_retryByHash.TryGetValue(hash, out RetryState state))
            {
                if (!allowAutoRetry || state.Attempts >= MaxAutoRetryAttempts || now < state.NextAllowedAt)
                {
                    return false;
                }
                int nextAttempt = state.Attempts + 1;
                float backoff = RetryBackoffSeconds[Math.Min(nextAttempt - 1, RetryBackoffSeconds.Length - 1)];
                _retryByHash[hash] = new RetryState { Attempts = nextAttempt, NextAllowedAt = now + backoff };
                attemptNumber = nextAttempt;
                return true;
            }

            // 首次发包计为第 1 次尝试，4 秒后若仍未到包允许周期轮询进入退避重试。
            _retryByHash[hash] = new RetryState { Attempts = 1, NextAllowedAt = now + RetryBackoffSeconds[0] };
            attemptNumber = 1;
            return true;
        }

        /// <summary>标记指定哈希已进入请求冷却窗口；若仍在冷却期内则返回 false。</summary>
        internal static bool TryMarkRequested(string hash)
            => TryAcquireRetrySlot(hash, out _, allowAutoRetry: true);

        /// <summary>请求指定内容的皮肤包；同一哈希在退避窗口内只发一次。</summary>
        private static void RequestPack(string name, string hash)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(hash)) return;
            if (!TryAcquireRetrySlot(hash, out _, allowAutoRetry: true)) return;
            Network.MultiplayerSender.SendSkinPackRequest(name, hash);
        }

        /// <summary>皮肤包到达、传输中止或换肤取消后清除退避记录，使后续请求可立即触发。</summary>
        internal static void OnPackArrived(string hash)
        {
            if (!string.IsNullOrEmpty(hash)) _retryByHash.Remove(hash);
        }

        /// <summary>场景切换或会话结束时清空退避记录。</summary>
        internal static void Reset() => _retryByHash.Clear();

        private static float ReadRealtimeSafe() => (float)_clock.Elapsed.TotalSeconds;
    }
}
