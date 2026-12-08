using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;

namespace SkinSyncMod
{
    /// <summary>维护按皮肤名与按内容哈希隔离的内存字典、整包字节缓存、原子落盘与会话容量上限。</summary>
    internal static partial class SkinPackCodec
    {
        private const int MAX_PACK_CACHE_ENTRIES = 8;
        private const int MAX_SESSION_MEMORY_PACKS = 16;
        private const long MAX_SESSION_MEMORY_BYTES = 16L * 1024 * 1024;

        /// <summary>内容寻址落盘完成标记；只有该文件存在才认为 _received/&lt;hash&gt; 已原子提交完整。</summary>
        internal const string CompleteMarkerFileName = ".complete";

        // 名称命名空间与内容哈希命名空间彻底分离，避免 32 位十六进制皮肤名与内容哈希互相覆盖或串包。
        private static readonly Dictionary<string, Dictionary<string, byte[]>> _nameCache
            = new Dictionary<string, Dictionary<string, byte[]>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Dictionary<string, byte[]>> _hashCache
            = new Dictionary<string, Dictionary<string, byte[]>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, bool> _nameAllowPersist
            = new Dictionary<string, bool>(StringComparer.Ordinal);
        private static readonly Dictionary<string, bool> _hashAllowPersist
            = new Dictionary<string, bool>(StringComparer.Ordinal);
        private static readonly HashSet<string> _diskBackedNames
            = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> _legacyMarkerChecked
            = new HashSet<string>(StringComparer.Ordinal);

        private static readonly Dictionary<string, byte[]> _namePackCache
            = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        private static readonly List<string> _namePackCacheOrder
            = new List<string>(MAX_PACK_CACHE_ENTRIES);
        private static readonly Dictionary<string, byte[]> _hashPackCache
            = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        private static readonly List<string> _hashPackCacheOrder
            = new List<string>(MAX_PACK_CACHE_ENTRIES);

        private sealed class MemoryCacheSlot
        {
            public bool IsHashSpace;
            public string Key;
            public long Bytes;
        }

        private static readonly List<MemoryCacheSlot> _memoryLru = new List<MemoryCacheSlot>();
        private static long _totalSessionMemoryBytes;

        internal static bool HasInMemory(string skinID)
            => !string.IsNullOrEmpty(skinID) && (_nameCache.ContainsKey(skinID) || _hashCache.ContainsKey(skinID));

        internal static bool HasInMemoryByName(string skinID)
            => !string.IsNullOrEmpty(skinID) && _nameCache.ContainsKey(skinID);

        internal static bool HasInMemoryByHash(string hash)
            => IsHashLike(hash) && _hashCache.ContainsKey(hash);

        internal static Dictionary<string, byte[]> GetInMemory(string skinID)
        {
            if (string.IsNullOrEmpty(skinID)) return null;
            // 若命中本机自有皮肤则不混读哈希缓存；否则优先读名称缓存，再回退内容哈希缓存以兼容外部模组查询。
            if (_nameCache.TryGetValue(skinID, out var byName)) return byName;
            if (!SkinPathResolver.HasLocalCustomSkin(skinID) && _hashCache.TryGetValue(skinID, out var byHash)) return byHash;
            return null;
        }

        internal static Dictionary<string, byte[]> GetInMemoryByHash(string hash)
            => IsHashLike(hash) && _hashCache.TryGetValue(hash, out var d) ? d : null;

        /// <summary>校验 _received/&lt;hash&gt; 目录是否已带完整提交标记且包含有效皮肤内容；旧版已落盘目录经哈希核验后自动补标。</summary>
        internal static bool HasCompletedReceivedPackOnDisk(string hash)
        {
            if (!IsHashLike(hash)) return false;
            string dir = GetReceivedPackDir(hash);
            if (!Directory.Exists(dir)) return false;
            string markerPath = Path.Combine(dir, CompleteMarkerFileName);
            if (!File.Exists(markerPath))
            {
                if (!TryVerifyAndMigrateLegacyReceivedDir(dir, hash, markerPath)) return false;
            }
            return HasReceivedFiles(dir);
        }

        private static bool TryVerifyAndMigrateLegacyReceivedDir(string dir, string hash, string markerPath)
        {
            if (!File.Exists(Path.Combine(dir, MetaFileName))) return false;
            if (!_legacyMarkerChecked.Add(hash)) return false;
            byte[] repacked = TryPackDirectory(hash, dir);
            if (repacked == null) return false;
            string computed = ComputeContentHash(repacked);
            if (!string.Equals(computed, hash, StringComparison.Ordinal)) return false;
            try { File.WriteAllText(markerPath, "1", Encoding.UTF8); } catch { }
            return true;
        }

        /// <summary>本地是否已持有该内容（内存哈希表或已原子提交的 _received/&lt;hash&gt; 目录）。</summary>
        internal static bool HasReceivedPack(string hash)
        {
            if (!IsHashLike(hash)) return false;
            return _hashCache.ContainsKey(hash) || HasCompletedReceivedPackOnDisk(hash);
        }

        private static bool HasReceivedFiles(string dir)
        {
            try
            {
                if (Directory.GetFiles(dir, "*.png", SearchOption.AllDirectories).Length > 0) return true;
                foreach (string jsonPath in Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories))
                {
                    if (!string.Equals(Path.GetFileName(jsonPath), MetaFileName, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>切场景时释放已原子落盘或属于本机自有皮肤的内存字节字典，保留未落盘远端包与持久化授权表。</summary>
        internal static void TrimSessionMemoryCache()
        {
            for (int i = _memoryLru.Count - 1; i >= 0; i--)
            {
                MemoryCacheSlot slot = _memoryLru[i];
                bool canEvict = slot.IsHashSpace
                    ? HasCompletedReceivedPackOnDisk(slot.Key)
                    : (SkinPathResolver.HasLocalCustomSkin(slot.Key)
                        || (_diskBackedNames.Contains(slot.Key) && Directory.Exists(Path.Combine(SkinPathResolver.SyncCacheRoot, slot.Key))));
                if (canEvict)
                {
                    RemoveMemorySlotAt(i);
                }
            }
        }

        /// <summary>断开联机或退回 PreGen 时释放全部会话级内存包、打包字节缓存与临时授权表，已落盘 _received 目录不受影响。</summary>
        internal static void ClearSessionMemoryCache()
        {
            _nameCache.Clear();
            _hashCache.Clear();
            _nameAllowPersist.Clear();
            _hashAllowPersist.Clear();
            _diskBackedNames.Clear();
            _namePackCache.Clear();
            _namePackCacheOrder.Clear();
            _hashPackCache.Clear();
            _hashPackCacheOrder.Clear();
            _memoryLru.Clear();
            _totalSessionMemoryBytes = 0;
        }

        /// <summary>清除单个或全部皮肤的已打包字节流缓存；按皮肤名失效时仅清理名称打包缓存，不误伤无关内容哈希缓存。</summary>
        internal static void InvalidatePackCache(string skinID = null)
        {
            if (string.IsNullOrEmpty(skinID))
            {
                _namePackCache.Clear();
                _namePackCacheOrder.Clear();
                _hashPackCache.Clear();
                _hashPackCacheOrder.Clear();
                return;
            }

            if (_namePackCache.Remove(skinID))
            {
                _namePackCacheOrder.Remove(skinID);
            }
            if (IsHashLike(skinID) && _hashPackCache.Remove(skinID))
            {
                _hashPackCacheOrder.Remove(skinID);
            }
        }

        private static bool TryGetCachedNamePack(string skinID, out byte[] payload)
            => TryGetCachedPackFrom(_namePackCache, _namePackCacheOrder, skinID, out payload);

        private static bool TryGetCachedHashPack(string hash, out byte[] payload)
            => TryGetCachedPackFrom(_hashPackCache, _hashPackCacheOrder, hash, out payload);

        private static void StoreCachedNamePack(string skinID, byte[] payload)
            => StoreCachedPackInto(_namePackCache, _namePackCacheOrder, skinID, payload);

        private static void StoreCachedHashPack(string hash, byte[] payload)
            => StoreCachedPackInto(_hashPackCache, _hashPackCacheOrder, hash, payload);

        private static bool TryGetCachedPackFrom(
            Dictionary<string, byte[]> table,
            List<string> order,
            string key,
            out byte[] payload)
        {
            if (!string.IsNullOrEmpty(key) && table.TryGetValue(key, out payload) && payload != null)
            {
                int idx = order.IndexOf(key);
                if (idx >= 0 && idx < order.Count - 1)
                {
                    order.RemoveAt(idx);
                    order.Add(key);
                }
                return true;
            }

            payload = null;
            return false;
        }

        private static void StoreCachedPackInto(
            Dictionary<string, byte[]> table,
            List<string> order,
            string key,
            byte[] payload)
        {
            if (string.IsNullOrEmpty(key) || payload == null) return;

            if (table.ContainsKey(key))
            {
                table[key] = payload;
                int idx = order.IndexOf(key);
                if (idx >= 0 && idx < order.Count - 1)
                {
                    order.RemoveAt(idx);
                    order.Add(key);
                }
                return;
            }

            if (order.Count >= MAX_PACK_CACHE_ENTRIES)
            {
                string evicted = order[0];
                order.RemoveAt(0);
                table.Remove(evicted);
            }

            table[key] = payload;
            order.Add(key);
        }

        private static void PutMemoryDict(bool isHashSpace, string key, Dictionary<string, byte[]> dict)
        {
            if (string.IsNullOrEmpty(key) || dict == null) return;
            var target = isHashSpace ? _hashCache : _nameCache;
            for (int i = 0; i < _memoryLru.Count; i++)
            {
                if (_memoryLru[i].IsHashSpace == isHashSpace && string.Equals(_memoryLru[i].Key, key, StringComparison.Ordinal))
                {
                    RemoveMemorySlotAt(i);
                    break;
                }
            }

            long size = EstimateDictBytes(dict);
            target[key] = dict;
            _memoryLru.Add(new MemoryCacheSlot { IsHashSpace = isHashSpace, Key = key, Bytes = size });
            _totalSessionMemoryBytes += size;
            EnforceSessionMemoryBudget(isHashSpace, key);
        }

        private static void EnforceSessionMemoryBudget(bool protectHashSpace, string protectKey)
        {
            while (_memoryLru.Count > MAX_SESSION_MEMORY_PACKS || _totalSessionMemoryBytes > MAX_SESSION_MEMORY_BYTES)
            {
                int victim = -1;
                // 优先淘汰已落盘到 _received/<hash> 的条目，其次按 LRU 淘汰最老条目。
                for (int i = 0; i < _memoryLru.Count; i++)
                {
                    var s = _memoryLru[i];
                    if (s.IsHashSpace == protectHashSpace && string.Equals(s.Key, protectKey, StringComparison.Ordinal)) continue;
                    if (s.IsHashSpace && HasCompletedReceivedPackOnDisk(s.Key))
                    {
                        victim = i;
                        break;
                    }
                    if (victim < 0) victim = i;
                }
                if (victim < 0) break;
                RemoveMemorySlotAt(victim);
            }
        }

        private static void RemoveMemorySlotAt(int index)
        {
            MemoryCacheSlot slot = _memoryLru[index];
            _memoryLru.RemoveAt(index);
            _totalSessionMemoryBytes = Math.Max(0, _totalSessionMemoryBytes - slot.Bytes);
            if (slot.IsHashSpace) _hashCache.Remove(slot.Key);
            else _nameCache.Remove(slot.Key);
        }

        private static long EstimateDictBytes(Dictionary<string, byte[]> dict)
        {
            long sum = 0;
            foreach (var kv in dict)
            {
                if (kv.Value != null) sum += kv.Value.Length;
            }
            return sum;
        }

        /// <summary>先写入独立临时目录并写 .complete 标记再原子重命名至 _received/&lt;hash&gt;，杜绝中途失败留下半成品目录。</summary>
        internal static bool StoreReceived(string hash, string skinID, Dictionary<string, byte[]> dict)
        {
            if (!IsHashLike(hash) || dict == null || dict.Count == 0) return false;
            string finalDir = GetReceivedPackDir(hash);
            if (HasCompletedReceivedPackOnDisk(hash))
            {
                SkinPathResolver.Invalidate(hash);
                return true;
            }

            string stagingDir = Path.Combine(ReceivedPackRoot, ".tmp_" + hash + "_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(ReceivedPackRoot);
                Directory.CreateDirectory(stagingDir);
                foreach (var kv in dict)
                {
                    string fullPath = Path.Combine(stagingDir, kv.Key);
                    string dir = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllBytes(fullPath, kv.Value);
                }

                string meta = "{\"hash\":\"" + hash + "\",\"name\":\"" + (skinID ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"")
                    + "\",\"savedAt\":\"" + DateTime.UtcNow.ToString("o") + "\"}";
                File.WriteAllText(Path.Combine(stagingDir, MetaFileName), meta, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(stagingDir, CompleteMarkerFileName), hash, new UTF8Encoding(false));

                if (Directory.Exists(finalDir))
                {
                    if (HasCompletedReceivedPackOnDisk(hash))
                    {
                        TryDeleteDirectory(stagingDir);
                        SkinPathResolver.Invalidate(hash);
                        return true;
                    }
                    Directory.Delete(finalDir, true);
                }

                Directory.Move(stagingDir, finalDir);
                SkinPathResolver.Invalidate(hash);
                return true;
            }
            catch (Exception ex)
            {
                TryDeleteDirectory(stagingDir);
                SkinSyncMod.ModLog.Warning("SkinPackCodec.StoreReceived failed: " + ex.Message);
                return false;
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { if (Directory.Exists(path)) Directory.Delete(path, true); }
            catch { }
        }

        /// <summary>校验并解包皮肤数据字节流，保护本机同名自有皮肤不被覆盖，通过后写入名称内存缓存与磁盘目录。</summary>
        internal static bool UnpackAndCache(byte[] payload, bool persistToDisk, out string skinID, bool remoteAllowPersist = false)
        {
            if (!TryDecodePayload(payload, skipIfLocalOwned: true, out skinID, out Dictionary<string, byte[]> dict))
            {
                return false;
            }

            _nameAllowPersist[skinID] = remoteAllowPersist;
            PutMemoryDict(isHashSpace: false, skinID, dict);
            bool persisted = PersistToDisk(skinID, dict, persistent: persistToDisk);
            if (persisted) _diskBackedNames.Add(skinID);
            else _diskBackedNames.Remove(skinID);

            SkinPathResolver.Invalidate(skinID);
            StoreCachedNamePack(skinID, payload);
            if (persistToDisk && persisted)
            {
                SkinSync.NotifyDiskSkinsChanged(skinID);
            }
            return true;
        }

        /// <summary>带内容哈希校验的解包；本机已有同名自有皮肤时改为按内容哈希空间另存，绝不覆盖用户文件与名称打包缓存。</summary>
        internal static bool UnpackAndCache(byte[] payload, string expectedHash, bool persistToDisk,
            out string skinID, out string actualHash, bool remoteAllowPersist = false)
        {
            skinID = null;
            actualHash = null;
            if (!TryDecodePayload(payload, skipIfLocalOwned: false, out skinID, out Dictionary<string, byte[]> dict))
            {
                return false;
            }

            actualHash = HashEntries(dict);
            if (!string.IsNullOrEmpty(expectedHash)
                && !string.Equals(expectedHash, actualHash, StringComparison.Ordinal))
            {
                SkinSyncMod.ModLog.Warning($"皮肤包内容校验失败：声明 {expectedHash}，实际 {actualHash}（{skinID}），已丢弃。");
                return false;
            }

            if (SkinPathResolver.HasLocalCustomSkin(skinID))
            {
                _hashAllowPersist[actualHash] = remoteAllowPersist;
                PutMemoryDict(isHashSpace: true, actualHash, dict);
                if (persistToDisk) StoreReceived(actualHash, skinID, dict);
                // 仅使该哈希的路径解析失效并写入哈希打包缓存，绝不覆写本机同名自有皮肤的名称缓存。
                SkinPathResolver.Invalidate(actualHash);
                StoreCachedHashPack(actualHash, payload);
                SkinSyncMod.ModLog.Info($"皮肤包 {skinID} 与本机同名皮肤内容不同，已按内容寻址另存为 _received/{actualHash}（本机文件未改动）");
                return true;
            }

            // 落盘一律原子写入 _received/<hash>；同时维护按哈希与按名称两个隔离缓存，兼容旧版无哈希路径。
            _hashAllowPersist[actualHash] = remoteAllowPersist;
            _nameAllowPersist[skinID] = remoteAllowPersist;
            PutMemoryDict(isHashSpace: true, actualHash, dict);
            PutMemoryDict(isHashSpace: false, skinID, dict);
            if (persistToDisk) StoreReceived(actualHash, skinID, dict);

            // 须先执行 Invalidate 再写入整包缓存，否则 Invalidate 会把刚缓存的字节流清除。
            SkinPathResolver.Invalidate(skinID);
            SkinPathResolver.Invalidate(actualHash);
            StoreCachedNamePack(skinID, payload);
            StoreCachedHashPack(actualHash, payload);
            SkinSyncMod.ModLog.Info($"皮肤包 {skinID} 已缓存（hash={actualHash}，persist={persistToDisk}）");
            return true;
        }
    }
}
