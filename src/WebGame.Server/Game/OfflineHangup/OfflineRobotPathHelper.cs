namespace WebGame.Server;

/// <summary>按固定客户端AStar938001的八邻接与斜角规则寻找真实网格路径。</summary>
internal static class OfflineRobotPathHelper
{
    /// <summary>寻找进入目标有效距离的最短路径，不要求斜角两侧的正交格同时通行。</summary>
    /// <param name="map">只读阻挡网格。</param><param name="from">当前权威坐标。</param>
    /// <param name="target">真实实体坐标。</param><param name="range">允许停止的切比雪夫距离。</param>
    /// <returns>不包含起点的逐格路径；不可达返回空引用，已经到达返回空队列。</returns>
    internal static Queue<(int X, int Y)>? Find(SceneInfo map, (int X, int Y) from,
        (int X, int Y) target, int range)
    {
        if (!map.IsWalkable(from.X, from.Y) || range < 0) return null;
        PriorityQueue<(int X, int Y), int> open = new();
        Dictionary<(int X, int Y), int> costs = new() { [from] = 0 };
        Dictionary<(int X, int Y), (int X, int Y)> parent = [];
        HashSet<(int X, int Y)> closed = [];
        open.Enqueue(from, 0);
        while (open.TryDequeue(out var current, out _))
        {
            if (!closed.Add(current)) continue;
            int distance = Math.Max(Math.Abs(current.X - target.X), Math.Abs(current.Y - target.Y));
            if (distance <= range)
            {
                List<(int X, int Y)> path = [];
                for (var step = current; step != from; step = parent[step]) path.Add(step);
                path.Reverse();
                return new Queue<(int X, int Y)>(path);
            }
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    var next = (X: current.X + dx, Y: current.Y + dy);
                    if (!map.IsWalkable(next.X, next.Y) || closed.Contains(next)) continue;
                    int cost = checked(costs[current] + (dx == 0 || dy == 0 ? 10 : 14));
                    if (costs.TryGetValue(next, out int previous) && previous <= cost) continue;
                    costs[next] = cost;
                    parent[next] = current;
                    int x = Math.Abs(next.X - target.X), y = Math.Abs(next.Y - target.Y);
                    int diagonal = Math.Min(x, y);
                    int heuristic = Math.Max(0, (Math.Max(x, y) - range) * 10);
                    // 斜向成本14；保守启发不越过实际最短代价。
                    heuristic += Math.Max(0, diagonal - range) * 4;
                    open.Enqueue(next, checked(cost + heuristic));
                }
        }
        return null;
    }
}
