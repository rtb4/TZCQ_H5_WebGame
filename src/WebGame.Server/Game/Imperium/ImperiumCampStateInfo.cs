namespace WebGame.Server;

/// <summary>
/// 皇图霸业赛季阵营存档：记录角色在当前/上一赛季由服务端分配的赛区编号（S147/1 zoneId）
/// 与阵营编号（S147/1 campId，1..16 对应 ImperiumBaseConfig.campName 与 16 个出生点）。
/// 初始全零表示尚未进入赛季分配，不伪造历史阵营。
/// </summary>
public sealed class ImperiumCampStateInfo
{
    /// <summary>阵营归属的皇图霸业赛季编号，0 表示尚未分配。</summary>
    public int SeasonId;

    /// <summary>本地服务端赛区编号（S147/1 zoneId，来源 ServerSettings.ServerId）。</summary>
    public int ZoneId;

    /// <summary>服务端分配的阵营编号（S147/1 campId，1..16 对应 16 个出生点与军营/和平城专属阵营）。</summary>
    public int CampId;

    /// <summary>复制阵营分配事实，供候选角色提交与变更比较使用。</summary>
    /// <returns>与当前实例字段一致的独立副本。</returns>
    public ImperiumCampStateInfo Clone() => (ImperiumCampStateInfo)MemberwiseClone();

    /// <summary>校验阵营存档字段范围与赛季/赛区/阵营一致性，拒绝异常存档。</summary>
    public void Validate()
    {
        if (SeasonId is < 0 or > 1000 || ZoneId is < 0 or > 1000000 || CampId is < 0 or > 16)
            throw new InvalidDataException("皇图霸业阵营存档状态无效。");
        if (CampId > 0 && (SeasonId <= 0 || ZoneId <= 0))
            throw new InvalidDataException("皇图霸业阵营存档状态无效。");
        if (CampId == 0 && (SeasonId != 0 || ZoneId != 0))
            throw new InvalidDataException("皇图霸业阵营存档状态无效。");
    }
}
