namespace WebGame.Server;

/// <summary>合并 local-20261222 分支新增的本地公开承载副本放行清单。</summary>
internal static partial class MapEntryHelper
{
    internal static bool IsLocalFairyland(int instance, int scene) =>
        instance is >= 261001 and <= 261002 ||
        instance is >= 261301 and <= 261303 ||
        instance is 52001 or 52002 or 52004 or 52008 ||
        instance is >= 52010 and <= 52012 ||
        instance is >= 52013 and <= 52017 ||
        instance is >= 36501 and <= 36510 ||
        instance is >= 36600 and <= 36607 || instance is >= 36611 and <= 36616 ||
        instance == 36620 ||
        instance == 404001 ||
        instance is >= 403001 and <= 403020 ||
        instance == 37101 || instance is >= 37001 and <= 37009 ||
        instance is >= 70001 and <= 70036 ||
        instance == 187001 ||
        instance is >= 199001 and <= 199003 ||
        instance is >= 26300 and <= 26308 ||
        instance is >= 406001 and <= 406109 ||
        instance is >= 405101 and <= 405145 ||
        instance == 200002 ||
        instance is >= 200101 and <= 200110 ||
        instance is >= 200201 and <= 200210 ||
        instance is >= 200301 and <= 200310 ||
        instance is >= 200401 and <= 200410 ||
        instance is >= 200501 and <= 200510 ||
        instance is >= 26701 and <= 26708 ||
        instance is >= 31051 and <= 31060 ||
        instance is >= 31001 and <= 31003 ||
        instance == 31501 ||
        instance is >= 31601 and <= 31610;
}
