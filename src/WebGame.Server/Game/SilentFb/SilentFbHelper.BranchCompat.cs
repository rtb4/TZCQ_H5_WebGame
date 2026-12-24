namespace WebGame.Server;

/// <summary>合并 local-20261222 分支新增的刷怪落点寻格算法。</summary>
internal static partial class SilentFbHelper
{
    internal static (int X, int Y) NearestWalkable(SceneInfo map, int x, int y)
    {
        if (map.IsWalkable(x, y)) return (x, y);
        for (int radius = 1; radius <= 6; radius++)
            for (int dx = -radius; dx <= radius; dx++)
                for (int dy = -radius; dy <= radius; dy++)
                {
                    if (Math.Abs(dx) != radius && Math.Abs(dy) != radius) continue;
                    if (map.IsWalkable(x + dx, y + dy)) return (x + dx, y + dy);
                }
        throw new InvalidDataException($"剑魂秘境 {map.InstanceId} 的坐标 {x},{y} 周围没有可通行格。");
    }
}
