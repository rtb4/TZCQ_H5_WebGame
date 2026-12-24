namespace WebGame.Server;

/// <summary>公共数据完全使用现有实体工具生成主表及多级关联表。</summary>
public sealed partial class GameRepository
{
    /// <summary>初始化公共实体及简单发布指针，不手写公共玩法DDL或存储正文。</summary>
    private static void EnsurePublicStateTables()
    {
        MysqlHelpers.EnsureEntityTable<PublicStateCommitInfo>(nameof(PublicStateCommitInfo));
        MysqlHelpers.EnsureEntityTable<MarkSixPublicInfo>(nameof(MarkSixPublicInfo));
        MysqlHelpers.EnsureEntityTable<CountryWarPublicInfo>(nameof(CountryWarPublicInfo));
        MysqlHelpers.EnsureEntityTable<MainlandPublicInfo>(nameof(MainlandPublicInfo));
        MysqlHelpers.EnsureEntityTable<FlippingFunPublicInfo>(nameof(FlippingFunPublicInfo));
        MysqlHelpers.EnsureEntityTable<ImperiumPublicInfo>(nameof(ImperiumPublicInfo));
        MysqlHelpers.EnsureEntityTable<GuildPublicInfo>(nameof(GuildPublicInfo));
        MysqlHelpers.EnsureEntityTable<SilentFirstPublicInfo>(nameof(SilentFirstPublicInfo));
    }
}
