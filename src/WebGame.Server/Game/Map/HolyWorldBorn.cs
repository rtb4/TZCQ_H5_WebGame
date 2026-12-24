using System.Globalization;

namespace WebGame.Server;

/// <summary>
/// 封神大世界系列缺born0场景的本地出生点来源。
/// 36601~36607复用map10127、36620复用map10233，可由GameConfig.Maps的同资源继承拿到真实born；
/// 36600(map20037)只有自身一个场景，没有可继承的兄弟场景，改从本图已验证的可通行网格中心落点。
/// </summary>
internal static class HolyWorldBorn
{
    /// <summary>识别需要本地出生点兜底的封神场景。</summary>
    /// <param name="sceneId">场景编号。</param><returns>36600~36607/36611~36616/36620时为true。</returns>
    internal static bool IsMap(int sceneId) =>
        sceneId is >= 36600 and <= 36607 or >= 36611 and <= 36616 or 36620;

    /// <summary>从网格中心按距离优先查找一个真实可通行格作为born0。</summary>
    /// <remarks>坐标来自已加载网格的通行位，可在运行时再次校验；只用于无同资源born的封神主图。</remarks>
    /// <param name="columns">网格列数。</param><param name="rows">网格行数。</param>
    /// <param name="isWalkable">通行判定。</param><returns>最近的可通行格；全图不可通行时返回false。</returns>
    internal static (int X, int Y, bool Valid) CenterWalkable(int columns, int rows,
        Func<int, int, bool> isWalkable)
    {
        if (columns <= 0 || rows <= 0) return (-1, -1, false);
        int centerX = columns / 2, centerY = rows / 2;
        // 由近及远按曼哈顿距离扫描，优先靠近图中心的可通行格，保证稳定且可复验。
        for (int radius = 0; radius <= columns + rows; radius++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int dy = radius - Math.Abs(dx);
                foreach (int sign in dy == 0 ? new[] { 1 } : new[] { -1, 1 })
                {
                    int x = centerX + dx, y = centerY + sign * dy;
                    if (x >= 0 && y >= 0 && x < columns && y < rows && isWalkable(x, y))
                        return (x, y, true);
                }
            }
        return (-1, -1, false);
    }
}
