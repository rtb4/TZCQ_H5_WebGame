using System.Globalization;

namespace WebGame.Server;

/// <summary>十八大陆（神龙大陆）进图用到的地图切片清单，交给静态资源预取在开服后铺到本机。</summary>
/// <remarks>
/// 十八大陆三张实景图（50019/7019、50020/7020、50021/7021）里 7019 与 7021 共用 map20068，
/// 7020 用 map10326。这两张图本机原本没有切片，客户端切图后要逐块走官方站补下载，
/// 每块 1~2 秒，进图就表现为长时间黑屏加载，补下载失败时停在加载层进不去。
/// 客户端口径见 MapViewBg.initThumbnail：MAX_WIDTH=Columns*CellWidth、MAX_HEIGHT=Rows*CellHeight，
/// 切片固定 512×256，URL 为 map/&lt;mapName&gt;/image/&lt;行&gt;_&lt;列&gt;.jpg，缩略图为 map/&lt;mapName&gt;/small.jpg。
/// </remarks>
internal static class MainlandMapResourceWarmup
{
    /// <summary>客户端地图切片的固定像素尺寸（MapViewBg.imgSizeWid/imgSizeHig）。</summary>
    private const int TileWidth = 512;
    /// <summary>客户端地图切片的固定像素高度。</summary>
    private const int TileHeight = 256;
    /// <summary>单张地图最多展开的切片数，配置异常时不做无界下载。</summary>
    private const int MaximumTilesPerMap = 4000;

    /// <summary>十八大陆实际可达的副本/场景组合；50021/7021 与 7019 同图，去重后无需重复展开。</summary>
    private static readonly (int Instance, int Scene)[] Maps = [(50019, 7019), (50020, 7020)];

    /// <summary>生成十八大陆全部地图资源路径（缩略图 + 切片）。</summary>
    /// <param name="config">已加载的固定配置。</param>
    /// <returns>去重后的受控 h32 路径，供 StaticResourceHelper.PrefetchAsync 使用。</returns>
    internal static IReadOnlyList<string> ResourceWarmupPaths(GameConfig config)
    {
        List<string> paths = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach ((int instance, int scene) in Maps)
        {
            if (!config.IsOpenMap(instance, scene))
                continue;
            SceneInfo map = config.GetMap(instance, scene);
            string directory = $"/h32/0/map/{map.MapName}/";
            Add(directory + "small.jpg");
            if (map.Columns <= 0 || map.Rows <= 0 || map.CellWidth <= 0 || map.CellHeight <= 0)
            {
                UIMessage.SendLogger($"十八大陆地图资源预热跳过：{instance}/{scene} 网格尺寸无效。");
                continue;
            }
            int columns = (map.Columns * map.CellWidth + TileWidth - 1) / TileWidth;
            int rows = (map.Rows * map.CellHeight + TileHeight - 1) / TileHeight;
            int total = columns * rows;
            if (total > MaximumTilesPerMap)
            {
                UIMessage.SendLogger($"十八大陆地图资源预热跳过：{map.MapName} 需要 {total:N0} 块，超过上限。");
                continue;
            }
            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    Add(directory + "image/" + row.ToString(CultureInfo.InvariantCulture) + "_" +
                        column.ToString(CultureInfo.InvariantCulture) + ".jpg");
                }
            }
            UIMessage.SendLogger($"十八大陆地图资源预热清单：{map.MapName}（{instance}/{scene}）" +
                $"{columns} 列 × {rows} 行，{total:N0} 块切片。");
        }
        return paths;

        void Add(string path)
        {
            if (seen.Add(path))
                paths.Add(path);
        }
    }
}
