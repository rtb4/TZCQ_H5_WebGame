using System.Text.Json;

namespace WebGame.Server;

/// <summary>合并 local-20261222 分支新增的配置读取/神剑塔采集物剥离。</summary>
public sealed partial class GameConfig
{
    internal static bool ShouldWriteCoverageReport(string destination) =>
        Environment.GetEnvironmentVariable("WEBGAME_FORCE_COVERAGE_REPORTS") == "1" ||
        !File.Exists(destination) || new FileInfo(destination).Length == 0;

    internal (int X, int Y)? SwordTowerSwordSlot { get; private set; }
    internal int SwordTowerSwordMonsterId { get; private set; }

    /// <summary>把神剑塔第十层火龙神剑从普通刷怪目录剥离，改由采集协议下发。</summary>
    private void AddSwordTowerSwordSlot()
    {
        int[] layers = SwordTowerHelper.FbList(this);
        if (layers.Length == 0)
            return;
        int layer = layers[^1];
        SceneInfo? map = maps.Values.FirstOrDefault(value => value.InstanceId == layer);
        if (map is null)
            return;
        MonsterSpawn? slot = map.Spawns.FirstOrDefault(spawn => IsCollectionMonster(spawn.MonsterId));
        if (slot is null)
            return;
        map.Spawns.Remove(slot);
        SwordTowerSwordSlot = (slot.X, slot.Y);
        SwordTowerSwordMonsterId = slot.MonsterId;
        UIMessage.SendUIMsg($"神剑塔：第十层火龙神剑按采集物下发，落点 {slot.X},{slot.Y}" +
            $"（怪物 {slot.MonsterId}，来源 {slot.Source}）。");
    }

    private bool IsCollectionMonster(int monsterId) =>
        TryEntry("MonstersConfig", monsterId, out JsonElement template) &&
        template.TryGetProperty("type", out JsonElement type) && type.TryInt32(out int kind) && kind == 18;

    internal bool IsCollectionTemplate(int monsterId) => IsCollectionMonster(monsterId);
}
