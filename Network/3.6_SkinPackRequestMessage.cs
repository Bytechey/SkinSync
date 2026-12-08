namespace SkinSyncMod
{
    /// <summary>按皮肤名与可选内容哈希请求远端皮肤包的消息体。</summary>
    public struct SkinPackRequestMessage
    {
        public string skinID;

        /// <summary>
        /// 可选内容哈希（32 位十六进制，见 SkinPackCodec.HASH_LENGTH）；空或 null 表示旧版本纯按名请求。
        /// 追加在消息末尾，旧版本读取时忽略尾部字节以保持向下兼容。
        /// </summary>
        public string contentHash;
    }
}
