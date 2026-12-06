namespace SkinSyncMod.Resolve
{
    /// <summary>标识部位贴图的解析命中来源。</summary>
    internal enum ResolveOrigin
    {
        None = 0,
        Native = 1,
        Generic = 2,
        CrossCharacter = 3,

        /// <summary>去掉角色名前缀后的通用名命中，例如 experimentHeadBack → HeadBack。</summary>
        GenericStripped = 4,
    }
}
