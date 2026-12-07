namespace WebGame.Server;

/// <summary>按客户端网格规则校验移动，不接受跨图或穿越阻挡格的客户端状态。</summary>
internal static class MapHelper
{
    /// <summary>验证整数网格坐标的直线路段，拐点由客户端逐段提交。</summary>
    /// <param name="config">地图通行配置。</param><param name="fromX">可信起点横坐标。</param>
    /// <param name="fromY">可信起点纵坐标。</param><param name="toX">目标横坐标。</param>
    /// <param name="toY">目标纵坐标。</param><returns>整段经过的网格均可通行时为 true。</returns>
    public static bool CanMove(GameConfig config, int fromX, int fromY, int toX, int toY) =>
        CanMove(config.GetMap(config.InstanceId, config.SceneId), fromX, fromY, toX, toY);

    /// <summary>检查指定地图直线路段，保留客户端允许的斜向相邻格通行。</summary>
    /// <param name="map">已验证地图。</param><param name="fromX">起点横坐标。</param>
    /// <param name="fromY">起点纵坐标。</param><param name="toX">终点横坐标。</param>
    /// <param name="toY">终点纵坐标。</param><returns>全部通行时返回 true。</returns>
    public static bool CanMove(SceneInfo map, int fromX, int fromY, int toX, int toY)
    {
        // 客户端 AStar(938001) 仅检查经过的目标格，不额外要求斜向两侧正交格通行。
        int x = fromX, y = fromY;
        int dx = Math.Abs(toX - x), dy = Math.Abs(toY - y);
        int sx = x < toX ? 1 : -1, sy = y < toY ? 1 : -1;
        int error = dx - dy;
        if (!map.IsWalkable(x, y) || !map.IsWalkable(toX, toY))
            return false;
        while (x != toX || y != toY)
        {
            int twice = error * 2;
            if (twice > -dy) { error -= dy; x += sx; }
            if (twice < dx) { error += dx; y += sy; }
            if (!map.IsWalkable(x, y))
                return false;
        }
        return true;
    }
}
