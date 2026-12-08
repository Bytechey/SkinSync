using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;

namespace SkinSyncMod
{
    /// <summary>将皮肤目录文件打包为单包二进制负载，或执行结构校验、内容哈希计算与包头重建。</summary>
    internal static partial class SkinPackCodec
    {
        private const int MAGIC = 0x4B505331;
        internal const int SINGLE_PACKET_LIMIT = 16 * 1024;
        internal const int CHUNK_PAYLOAD_SIZE = 16 * 1024;
        internal const int MAX_PACK_SIZE = 2 * 1024 * 1024;
        internal const int MAX_FILE_SIZE = 512 * 1024;
        internal const int MAX_FILE_COUNT = 256;
        internal const int MAX_TEXTURE_DIMENSION = 4096;

        /// <summary>内容哈希的十六进制长度；取 SHA-256 前 16 字节（128 位）。</summary>
        internal const int HASH_LENGTH = 32;

        /// <summary>原始皮肤名等元数据文件名；不在打包白名单内，不会被收进包，也不参与哈希。</summary>
        internal const string MetaFileName = "skinsync.meta.json";

        /// <summary>收到的皮肤包根目录；以下划线开头，不会被皮肤扫描当成可选皮肤列出。</summary>
        internal static string ReceivedPackRoot
            => Path.Combine(Paths.PluginPath, "CustomSprites", "_received");

        /// <summary>某个内容哈希对应的已收包目录。</summary>
        internal static string GetReceivedPackDir(string hash)
            => string.IsNullOrEmpty(hash) ? "" : Path.Combine(ReceivedPackRoot, hash);

        /// <summary>是否为本模组生成的内容哈希（32 位小写十六进制）。</summary>
        internal static bool IsHashLike(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length != HASH_LENGTH) return false;
            foreach (char c in s)
            {
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            }
            return true;
        }

        /// <summary>校验 PNG 字节流的签名与 IHDR 宽高是否在 1..4096 安全范围内，防止超巨型贴图撑爆显存或内存。</summary>
        internal static bool IsPngDimensionsSafe(byte[] data, string context = null)
        {
            if (data == null || data.Length < 24
                || data[0] != 0x89 || data[1] != 0x50 || data[2] != 0x4E || data[3] != 0x47
                || data[4] != 0x0D || data[5] != 0x0A || data[6] != 0x1A || data[7] != 0x0A
                || data[12] != (byte)'I' || data[13] != (byte)'H' || data[14] != (byte)'D' || data[15] != (byte)'R')
            {
                if (context != null)
                {
                    ModLog.Warning($"SkinPackCodec: PNG 文件头或 IHDR 块损坏 ({context})，已拒绝加载。");
                }
                return false;
            }

            uint width = ((uint)data[16] << 24) | ((uint)data[17] << 16) | ((uint)data[18] << 8) | data[19];
            uint height = ((uint)data[20] << 24) | ((uint)data[21] << 16) | ((uint)data[22] << 8) | data[23];
            if (width < 1u || width > MAX_TEXTURE_DIMENSION || height < 1u || height > MAX_TEXTURE_DIMENSION)
            {
                if (context != null)
                {
                    ModLog.Warning($"SkinPackCodec: PNG 尺寸 {width}x{height} 超出安全范围 1..{MAX_TEXTURE_DIMENSION} ({context})，已拒绝加载。");
                }
                return false;
            }

            return true;
        }

        /// <summary>从首片缓冲区头部预读并校验皮肤名称，供分片组装器在超时或淘汰时释放对应请求去重锁。</summary>
        internal static bool TryPeekSkinId(byte[] buffer, int validBytes, out string skinID)
        {
            skinID = null;
            if (buffer == null || validBytes < 12 || buffer.Length < validBytes) return false;

            int magic = buffer[0] | (buffer[1] << 8) | (buffer[2] << 16) | (buffer[3] << 24);
            if (magic != MAGIC) return false;

            int idLen = buffer[4] | (buffer[5] << 8) | (buffer[6] << 16) | (buffer[7] << 24);
            if (idLen <= 0 || idLen > 128 || 8 + idLen > validBytes) return false;

            try
            {
                string candidate = Encoding.UTF8.GetString(buffer, 8, idLen);
                if (!SkinPathResolver.IsSafeSkinName(candidate)) return false;
                skinID = candidate;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 同内容异名中继时仅替换二进制包头中的皮肤名，保留完全一致的文件条目字节，
        /// 使内容哈希保持不变且接收方按请求的皮肤名完成校验与交割。
        /// </summary>
        internal static byte[] RebuildPackWithSkinId(byte[] payload, string targetSkinId)
        {
            if (payload == null || !SkinPathResolver.IsSafeSkinName(targetSkinId)) return null;
            if (!TryPeekSkinId(payload, payload.Length, out string currentSkinId)) return null;
            if (string.Equals(currentSkinId, targetSkinId, StringComparison.Ordinal)) return payload;

            int oldIdLen = payload[4] | (payload[5] << 8) | (payload[6] << 16) | (payload[7] << 24);
            int bodyOffset = 8 + oldIdLen;
            if (bodyOffset >= payload.Length) return null;

            byte[] newIdBytes = Encoding.UTF8.GetBytes(targetSkinId);
            if (newIdBytes.Length == 0 || newIdBytes.Length > 128) return null;

            int bodyLen = payload.Length - bodyOffset;
            int totalLen = 8 + newIdBytes.Length + bodyLen;
            if (totalLen > MAX_PACK_SIZE) return null;

            byte[] rebuilt = new byte[totalLen];
            rebuilt[0] = payload[0];
            rebuilt[1] = payload[1];
            rebuilt[2] = payload[2];
            rebuilt[3] = payload[3];
            rebuilt[4] = (byte)(newIdBytes.Length & 0xFF);
            rebuilt[5] = (byte)((newIdBytes.Length >> 8) & 0xFF);
            rebuilt[6] = (byte)((newIdBytes.Length >> 16) & 0xFF);
            rebuilt[7] = (byte)((newIdBytes.Length >> 24) & 0xFF);
            Buffer.BlockCopy(newIdBytes, 0, rebuilt, 8, newIdBytes.Length);
            Buffer.BlockCopy(payload, bodyOffset, rebuilt, 8 + newIdBytes.Length, bodyLen);
            return rebuilt;
        }

        /// <summary>按来源归属打包指定皮肤并计算有效的持久化授权，命中 LRU 打包缓存时直接复用，防止中继篡改原作者隐私设置。</summary>
        internal static bool TryPackForShare(string skinID, bool localAllowPersist, out byte[] payload, out bool effectiveAllowPersist)
        {
            return TryPackForShare(skinID, null, localAllowPersist, out payload, out effectiveAllowPersist, allowLocalOwned: true);
        }

        /// <summary>
        /// 按 (皮肤名, 可选期望哈希) 打包指定皮肤并计算持久化授权。
        /// 当 expectedHash 非空时优先命中按哈希隔离的缓存；若命中同内容异名包则按请求名重建包头；
        /// 若本机仅存在同名但内容不同的自有皮肤，绝不误发本机皮肤。
        /// </summary>
        internal static bool TryPackForShare(
            string skinID,
            string expectedHash,
            bool localAllowPersist,
            out byte[] payload,
            out bool effectiveAllowPersist,
            bool allowLocalOwned = true)
        {
            payload = null;
            effectiveAllowPersist = false;
            if (!SkinPathResolver.IsSafeSkinName(skinID)) return false;

            bool isLocalOwned = SkinPathResolver.HasLocalCustomSkin(skinID);
            if (!string.IsNullOrEmpty(expectedHash))
            {
                if (!IsHashLike(expectedHash)) return false;

                if (TryGetCachedHashPack(expectedHash, out byte[] cachedHashPack))
                {
                    byte[] matchedPack = RebuildPackWithSkinId(cachedHashPack, skinID);
                    if (matchedPack != null)
                    {
                        payload = matchedPack;
                        effectiveAllowPersist = _hashAllowPersist.TryGetValue(expectedHash, out bool cachedHashAllow) && cachedHashAllow;
                        return true;
                    }
                }

                if (_hashCache.TryGetValue(expectedHash, out var memByHash))
                {
                    payload = PackFromMemoryDict(skinID, memByHash);
                    if (payload != null)
                    {
                        StoreCachedHashPack(expectedHash, payload);
                        effectiveAllowPersist = _hashAllowPersist.TryGetValue(expectedHash, out bool memHashAllow) && memHashAllow;
                        return true;
                    }
                }

                if (HasCompletedReceivedPackOnDisk(expectedHash))
                {
                    byte[] diskPack = TryPackDirectory(skinID, GetReceivedPackDir(expectedHash));
                    if (diskPack != null && string.Equals(ComputeContentHash(diskPack), expectedHash, StringComparison.Ordinal))
                    {
                        payload = diskPack;
                        StoreCachedHashPack(expectedHash, payload);
                        // 磁盘 _received/<hash> 仅在原作者允许持久化时才落盘；重启后内存授权表已空，默认视为允许持久化。
                        effectiveAllowPersist = !_hashAllowPersist.TryGetValue(expectedHash, out bool diskAllow) || diskAllow;
                        return true;
                    }
                }

                if (allowLocalOwned && isLocalOwned && TryPackLocalOwned(skinID, out byte[] localPayload))
                {
                    if (string.Equals(ComputeContentHash(localPayload), expectedHash, StringComparison.Ordinal))
                    {
                        payload = localPayload;
                        effectiveAllowPersist = localAllowPersist;
                        return true;
                    }
                }

                return false;
            }

            if (isLocalOwned)
            {
                if (!allowLocalOwned) return false;
                if (!TryPackLocalOwned(skinID, out payload)) return false;
                effectiveAllowPersist = localAllowPersist;
                return true;
            }

            if (TryGetCachedNamePack(skinID, out payload))
            {
                effectiveAllowPersist = _nameAllowPersist.TryGetValue(skinID, out bool cachedAllow) && cachedAllow;
                return true;
            }

            if (_nameCache.TryGetValue(skinID, out var memDict))
            {
                payload = PackFromMemoryDict(skinID, memDict);
            }
            if (payload == null)
            {
                string syncDir = Path.Combine(SkinPathResolver.SyncCacheRoot, skinID);
                if (Directory.Exists(syncDir))
                {
                    payload = TryPackDirectory(skinID, syncDir);
                }
            }
            if (payload == null) return false;

            StoreCachedNamePack(skinID, payload);
            effectiveAllowPersist = _nameAllowPersist.TryGetValue(skinID, out bool origAllow) && origAllow;
            return true;
        }

        private static bool TryPackLocalOwned(string skinID, out byte[] payload)
        {
            if (TryGetCachedNamePack(skinID, out payload)) return true;
            string localDir = SkinPathResolver.GetSkinDir(skinID);
            payload = TryPackDirectory(skinID, localDir);
            if (payload == null) return false;
            StoreCachedNamePack(skinID, payload);
            return true;
        }

        /// <summary>读取指定皮肤的贴图与配置文件并编码为字节数组，超限或缺失时返回 null。</summary>
        internal static byte[] PackLocalSkin(string skinID)
        {
            return TryPackForShare(skinID, false, out byte[] payload, out _) ? payload : null;
        }

        /// <summary>对包字节求内容哈希：只覆盖文件条目（相对路径 + 字节），不含包头里的皮肤名。</summary>
        internal static string ComputeContentHash(byte[] payload)
        {
            if (!TryDecodePayload(payload, skipIfLocalOwned: false, out _, out Dictionary<string, byte[]> dict)) return null;
            return dict == null ? null : HashEntries(dict);
        }

        /// <summary>按皮肤名打包后求内容哈希；取不到皮肤目录时返回 null。</summary>
        internal static string ComputeContentHash(string skinID)
        {
            if (!TryPackForShare(skinID, false, out byte[] payload, out _)) return null;
            return ComputeContentHash(payload);
        }

        private static string HashEntries(Dictionary<string, byte[]> dict)
        {
            var keys = new List<string>(dict.Keys);
            keys.Sort(StringComparer.Ordinal);

            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms, Encoding.UTF8))
            {
                bw.Write(keys.Count);
                foreach (string key in keys)
                {
                    byte[] data = dict[key];
                    bw.Write(key);
                    bw.Write(data.Length);
                    bw.Write(data);
                }
                bw.Flush();

                byte[] digest = sha.ComputeHash(ms.ToArray());
                var sb = new StringBuilder(HASH_LENGTH);
                for (int i = 0; i < HASH_LENGTH / 2; i++) sb.Append(digest[i].ToString("x2"));
                return sb.ToString();
            }
        }

        internal static byte[] TryPackDirectory(string skinID, string baseDir)
        {
            if (string.IsNullOrEmpty(baseDir) || !Directory.Exists(baseDir)) return null;

            bool isReceivedRelayed = IsInsideReceivedPackRoot(baseDir);
            bool excludeHousekeeping = !isReceivedRelayed;
            var files = new List<KeyValuePair<string, byte[]>>();
            if (!TryCollectFiles(baseDir, "*.png", files, excludeHousekeeping)) return null;
            if (!TryCollectFiles(baseDir, "*.zones.json", files, excludeHousekeeping)) return null;
            if (!TryAppendRootJson(baseDir, "baseSizes.json", files)) return null;
            if (!TryAppendRootJson(baseDir, "blood.json", files)) return null;
            if (!TryAppendRootJson(baseDir, "accessories.json", files)) return null;
            if (!TryAppendRootJson(baseDir, "wings.json", files)) return null;
            // 纯核心主机从 _received/<hash> 磁盘中继重打包时保留扩展白名单 JSON，避免与原包内容哈希失配。
            if (isReceivedRelayed)
            {
                if (!TryAppendRootJson(baseDir, "dialogue.json", files)) return null;
                if (!TryAppendRootJson(baseDir, "woundview.json", files)) return null;
                if (!TryAppendRootJson(baseDir, "WoundView/woundview.json", files)) return null;
            }
            return EncodeFiles(skinID, files);
        }

        private static bool IsInsideReceivedPackRoot(string baseDir)
        {
            if (string.IsNullOrEmpty(baseDir)) return false;
            try
            {
                string root = Path.GetFullPath(ReceivedPackRoot)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                string full = Path.GetFullPath(baseDir)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static byte[] PackFromMemoryDict(string skinID, Dictionary<string, byte[]> memDict)
        {
            if (memDict == null || memDict.Count == 0 || memDict.Count > MAX_FILE_COUNT) return null;
            var files = new List<KeyValuePair<string, byte[]>>(memDict.Count);
            foreach (var kv in memDict)
            {
                if (!IsSafeRelPath(kv.Key) || kv.Value == null || kv.Value.Length == 0 || kv.Value.Length > MAX_FILE_SIZE)
                    continue;
                files.Add(new KeyValuePair<string, byte[]>(kv.Key, kv.Value));
            }
            return EncodeFiles(skinID, files);
        }

        private static byte[] EncodeFiles(string skinID, List<KeyValuePair<string, byte[]>> files)
        {
            if (files == null || files.Count == 0 || files.Count > MAX_FILE_COUNT) return null;
            // 确定性排序：保证跨平台同内容编码出完全一致字节流与哈希。
            files.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(MAGIC);
                byte[] idBytes = Encoding.UTF8.GetBytes(skinID);
                bw.Write(idBytes.Length);
                bw.Write(idBytes);
                bw.Write(files.Count);
                foreach (var kv in files)
                {
                    byte[] pathBytes = Encoding.UTF8.GetBytes(kv.Key);
                    bw.Write(pathBytes.Length);
                    bw.Write(pathBytes);
                    bw.Write(kv.Value.Length);
                    bw.Write(kv.Value);
                }
                bw.Flush();
                if (ms.Length > MAX_PACK_SIZE)
                {
                    SkinSyncMod.ModLog.Warning($"SkinPackCodec: 皮肤包 {skinID} 打包后 {ms.Length} bytes 超过传输上限 {MAX_PACK_SIZE}，无法同步。");
                    return null;
                }
                return ms.ToArray();
            }
        }

        private static bool TryCollectFiles(
            string baseDir,
            string pattern,
            List<KeyValuePair<string, byte[]>> files,
            bool excludeHousekeeping)
        {
            foreach (string fp in Directory.GetFiles(baseDir, pattern, SearchOption.AllDirectories))
            {
                string rel = MakeRelative(baseDir, fp);
                // 仅本机自有皮肤打包时跳过 backups/ 与 layers/；_received/<hash> 磁盘中继原样保留以保证内容哈希一致。
                if (excludeHousekeeping && SkinPathResolver.IsExcludedSkinRelPath(rel)) continue;
                if (!IsSafeRelPath(rel)) continue;
                byte[] bytes;
                try { bytes = File.ReadAllBytes(fp); }
                catch (Exception ex)
                {
                    SkinSyncMod.ModLog.Warning($"SkinPackCodec: 读取皮肤文件失败 ({rel}): {ex.Message}");
                    continue;
                }
                if (bytes.Length == 0) continue;
                if (bytes.Length > MAX_FILE_SIZE)
                {
                    SkinSyncMod.ModLog.Warning($"SkinPackCodec: 跳过超大皮肤文件 ({rel}, {bytes.Length} bytes > {MAX_FILE_SIZE} bytes)。");
                    continue;
                }
                if (files.Count >= MAX_FILE_COUNT)
                {
                    SkinSyncMod.ModLog.Warning($"SkinPackCodec: 皮肤文件数量超过上限 {MAX_FILE_COUNT}，打包已中止。");
                    return false;
                }
                files.Add(new KeyValuePair<string, byte[]>(rel, bytes));
            }
            return true;
        }

        private static bool TryAppendRootJson(string baseDir, string fileName, List<KeyValuePair<string, byte[]>> files)
        {
            if (!IsSafeRelPath(fileName)) return true;
            string path = Path.Combine(baseDir, fileName.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) return true;
            byte[] data;
            try { data = File.ReadAllBytes(path); }
            catch (Exception ex)
            {
                SkinSyncMod.ModLog.Warning($"SkinPackCodec: 读取配置文件失败 ({fileName}): {ex.Message}");
                return true;
            }
            if (data.Length == 0) return true;
            if (data.Length > MAX_FILE_SIZE)
            {
                SkinSyncMod.ModLog.Warning($"SkinPackCodec: 跳过超大配置文件 ({fileName}, {data.Length} bytes > {MAX_FILE_SIZE} bytes)。");
                return true;
            }
            if (files.Count >= MAX_FILE_COUNT)
            {
                SkinSyncMod.ModLog.Warning($"SkinPackCodec: 皮肤文件数量超过上限 {MAX_FILE_COUNT}，打包已中止。");
                return false;
            }
            files.Add(new KeyValuePair<string, byte[]>(fileName, data));
            return true;
        }

        /// <summary>纯校验二进制皮肤包结构与文件头合法性而不写入内存或磁盘，供服务端保护本地同名皮肤时转发校验。</summary>
        internal static bool ValidatePack(byte[] payload, out string skinID)
        {
            return ValidatePack(payload, out skinID, out _);
        }

        /// <summary>纯校验二进制皮肤包结构并同时计算内容哈希，避免服务端重复解码整包。</summary>
        internal static bool ValidatePack(byte[] payload, out string skinID, out string contentHash)
        {
            contentHash = null;
            if (!TryDecodePayload(payload, skipIfLocalOwned: false, out skinID, out Dictionary<string, byte[]> dict) || dict == null)
            {
                return false;
            }
            contentHash = HashEntries(dict);
            return !string.IsNullOrEmpty(contentHash);
        }

        private static bool TryDecodePayload(
            byte[] payload,
            bool skipIfLocalOwned,
            out string skinID,
            out Dictionary<string, byte[]> dict)
        {
            skinID = null;
            dict = null;
            if (payload == null || payload.Length < 16 || payload.Length > MAX_PACK_SIZE) return false;

            try
            {
                using (var ms = new MemoryStream(payload))
                using (var br = new BinaryReader(ms))
                {
                    if (br.ReadInt32() != MAGIC) return false;

                    int idLen = br.ReadInt32();
                    if (idLen <= 0 || idLen > 128) return false;
                    byte[] idBytes = br.ReadBytes(idLen);
                    if (idBytes.Length != idLen) return false;
                    skinID = Encoding.UTF8.GetString(idBytes);
                    if (!SkinPathResolver.IsSafeSkinName(skinID)) return false;

                    if (skipIfLocalOwned && SkinPathResolver.HasLocalCustomSkin(skinID))
                    {
                        SkinSyncMod.ModLog.Debug($"SkinPackCodec: 本机已存在自有皮肤 {skinID}，跳过远端皮肤包解包与缓存写入。");
                        return false;
                    }

                    int fileCount = br.ReadInt32();
                    if (fileCount <= 0 || fileCount > MAX_FILE_COUNT) return false;

                    var parsed = new Dictionary<string, byte[]>(fileCount, StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < fileCount; i++)
                    {
                        int pl = br.ReadInt32();
                        if (pl <= 0 || pl > 256) return false;
                        byte[] pathBytes = br.ReadBytes(pl);
                        if (pathBytes.Length != pl) return false;
                        string path = Encoding.UTF8.GetString(pathBytes);
                        if (!IsSafeRelPath(path)) return false;

                        int dl = br.ReadInt32();
                        if (dl <= 0 || dl > MAX_FILE_SIZE) return false;
                        byte[] data = br.ReadBytes(dl);
                        if (data.Length != dl) return false;
                        if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                            && !IsPngDimensionsSafe(data, $"{skinID}/{path}"))
                        {
                            return false;
                        }
                        parsed[path] = data;
                    }
                    dict = parsed;
                    return true;
                }
            }
            catch (Exception ex)
            {
                SkinSyncMod.ModLog.Warning("SkinPackCodec.Unpack failed: " + ex.Message);
                return false;
            }
        }

        private static bool PersistToDisk(string skinID, Dictionary<string, byte[]> dict, bool persistent)
        {
            try
            {
                string baseDir = persistent
                    ? Path.Combine(Paths.PluginPath, "CustomSprites", skinID)
                    : Path.Combine(SkinPathResolver.SyncCacheRoot, skinID);
                if (!persistent && Directory.Exists(baseDir))
                {
                    Directory.Delete(baseDir, true);
                }
                Directory.CreateDirectory(baseDir);
                foreach (var kv in dict)
                {
                    string fullPath = Path.Combine(baseDir, kv.Key);
                    string dir = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllBytes(fullPath, kv.Value);
                }
                SkinPathResolver.Invalidate(skinID);
                SkinSyncMod.ModLog.Info($"SkinPackCodec: 已落盘 {skinID}（{dict.Count} 个文件，persistent={persistent}）");
                return true;
            }
            catch (Exception ex)
            {
                SkinSyncMod.ModLog.Warning("SkinPackCodec.PersistToDisk failed: " + ex.Message);
                return false;
            }
        }

        private static string MakeRelative(string baseDir, string fullPath)
        {
            string rel = fullPath.Substring(baseDir.Length).TrimStart('/', '\\');
            return rel.Replace('\\', '/');
        }

        internal static bool IsSafeRelPath(string relPath)
        {
            string p = relPath;
            if (string.IsNullOrEmpty(p) || p.Length > 256) return false;
            if (p.IndexOf("..", StringComparison.Ordinal) >= 0) return false;
            if (p[0] == '/' || p[0] == '\\' || char.IsWhiteSpace(p[0]) || char.IsWhiteSpace(p[p.Length - 1])) return false;
            if (p.Length >= 2 && p[1] == ':') return false;

            string[] segs = p.Split('/');
            for (int i = 0; i < segs.Length; i++)
            {
                string s = segs[i];
                if (string.IsNullOrEmpty(s) || s == "." || s[s.Length - 1] == '.' || char.IsWhiteSpace(s[s.Length - 1]))
                    return false;
                if (SkinPathResolver.IsReservedFileStem(s)) return false;
            }

            foreach (char c in p)
            {
                if (char.IsControl(c)) return false;
                if (c == '\\' || c == ':' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|')
                    return false;
            }

            // Menu/ 仅用于本地主菜单/选角立绘，严禁随联机皮肤包传输或中继，避免超大立绘挤占带宽与显存。
            if (p.StartsWith("Menu/", StringComparison.OrdinalIgnoreCase)
                || p.IndexOf("/Menu/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            // 被动放行扩展模组 JSON（dialogue.json / woundview.json / WoundView/woundview.json），
            // 使未装 SkinSyncExtra 的主机或专属服在 ValidatePack 中继时不会整包拒收；SkinSync 自身打包白名单保持不变。
            return p.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                || p.EndsWith(".zones.json", StringComparison.OrdinalIgnoreCase)
                || p.Equals("baseSizes.json", StringComparison.OrdinalIgnoreCase)
                || p.Equals("blood.json", StringComparison.OrdinalIgnoreCase)
                || p.Equals("accessories.json", StringComparison.OrdinalIgnoreCase)
                || p.Equals("wings.json", StringComparison.OrdinalIgnoreCase)
                || p.Equals("dialogue.json", StringComparison.OrdinalIgnoreCase)
                || p.Equals("woundview.json", StringComparison.OrdinalIgnoreCase)
                || p.Equals("WoundView/woundview.json", StringComparison.OrdinalIgnoreCase);
        }
    }
}
