using System.Text.Json;

namespace WebGame.Server;

/// <summary>国战图腾沿真实地图配置创建，复用场景怪物时钟与统一死亡保存。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>从国战地图标记生成图腾刷新点，不从普通观测布置推断专属实体。</summary>
    /// <param name="map">已加载的国战地图。</param><returns>固定图腾坐标及模板。</returns>
    private IReadOnlyList<MonsterSpawn> CountryWarSpawns(SceneInfo map)
    {
        List<MonsterSpawn> result = [];
        foreach (JsonElement row in CountryWarHelper.MapRows(config, 1, map.InstanceId))
        {
            if (CountryWarHelper.Int(row, "type") != 1) continue;
            int id = CountryWarHelper.Int(row, "param1");
            JsonElement position = CountryWarHelper.Prop(row, "pos");
            if (id <= 0 || position.ValueKind != JsonValueKind.Array || position.GetArrayLength() != 2 ||
                !map.IsWalkable(position[0].GetInt32(), position[1].GetInt32()))
                throw new InvalidDataException("国战图腾模板或坐标配置无效。");
            // 图腾只在死亡归属提交确认后立即复生，不能借普通15秒刷怪周期延迟。
            result.Add(new MonsterSpawn(id, position[0].GetInt32(), position[1].GetInt32(), 0)
            {
                Source = "NationalWarMapConfig[1]", SourceKind = "country-war-config",
                Key = $"country-war:{map.InstanceId}:{CountryWarHelper.Int(row, "index")}",
                Count = 1, RespawnSeconds = 0
            });
        }
        return result;
    }

    /// <summary>在公共伤害入口复核真实参战和当前归属，避免宝宝、反伤绕过同阵营保护。</summary>
    /// <param name="role">伤害来源主人。</param><param name="monster">真实图腾实体。</param>
    /// <returns>允许本次伤害。</returns>
    private async Task<bool> CanDamageCountryWarMonsterAsync(RoleInfo role, MonsterInfo monster)
    {
        if (monster.HomeSpawn.SourceKind != "country-war-config") return true;
        CountryWarStateInfo state = CountryWarHelper.Current(role, config);
        if (CountryWarHelper.Phase(role, config).Phase != 3 || state.Story == 0 ||
            state.Camp == 0 || !CountryWarHelper.CaptureTime(config) ||
            role.InstanceId != monster.InstanceId || role.MapId != monster.SceneId)
            return false;
        // 场景门到共享门的顺序与死亡候选提交一致；共享门内不回取场景门。
        await countryWarGate.WaitAsync();
        try
        {
            await LoadCountryWarAsync();
            return countryWarUncertainActors.IsEmpty &&
                CountryWarOwner(state.Season, state.Story, monster.InstanceId) != state.Camp;
        }
        finally { countryWarGate.Release(); }
    }

    /// <summary>在图腾自身维护回调中复位新赛期生命，不增加全服扫描或独立时钟。</summary>
    /// <param name="monster">持场景门的当前图腾。</param><param name="excluded">正在入场的接收方。</param>
    /// <returns>赛期复位广播任务。</returns>
    private async Task RefreshCountryWarMonsterAsync(MonsterInfo monster, ClientSession? excluded)
    {
        if (monster.HomeSpawn.SourceKind != "country-war-config" || monster.Reserved) return;
        int season = CountryWarHelper.Phase(config).Season;
        if (monster.CountryWarSeason == season) return;
        monster.CountryWarSeason = season;
        monster.Generation = checked(monster.Generation + 1);
        monster.HpMax = MonsterHelper.MaximumHp(config, monster.Spawn.MonsterId);
        monster.Hp = monster.HpMax;
        monster.Spawn = monster.HomeSpawn;
        monster.RespawnAt = 0;
        monster.TargetActorId = 0; monster.TargetAccountId = 0; monster.TargetEntityHandle = 0;
        ResetMonsterAoi(monster);
        monster.Combat.Effects.Clear(); monster.Combat.ShieldSlows.Clear();
        monster.HasCombatEffects = false;
        await BroadcastCombatAsync(monster.InstanceId, monster.SceneId, 0, 4,
            MonsterState(monster), excluded, monster.SceneOwnerActorId);
    }

    /// <summary>把真实图腾命中计入任务和当日参与资格，候选保存失败时不留下进度。</summary>
    /// <param name="candidate">准确攻击者的独立角色候选。</param><param name="monster">本次真实图腾。</param>
    private void ApplyCountryWarStatueHit(RoleInfo candidate, MonsterInfo monster)
    {
        CountryWarRecordParticipation(candidate);
        GameplayEventHelper.OnEvent(candidate, config,
            new GameplayEvent("country-war-statue-hit", monster.Spawn.MonsterId, 1, monster.SceneId));
    }

    /// <summary>死亡及最后一击归属保存成功后立即复生图腾，结果不明时只由确认链调用。</summary>
    /// <param name="monster">仍由所属场景门保护的已确认死亡图腾。</param>
    /// <param name="excluded">正在入场的会话，由完整快照创建实体。</param>
    /// <returns>新代次生命及实体广播完成。</returns>
    private async Task ReviveCountryWarTotemAsync(MonsterInfo monster, ClientSession? excluded = null)
    {
        if (monster.Reserved || monster.Removed || monster.Hp > 0 ||
            !CountryWarIsTotem(monster.InstanceId, monster.Spawn.MonsterId))
            return;
        monster.Generation = checked(monster.Generation + 1);
        monster.Spawn = monster.HomeSpawn;
        monster.HpMax = MonsterHelper.MaximumHp(config, monster.Spawn.MonsterId);
        monster.Hp = monster.HpMax;
        monster.RespawnAt = 0;
        monster.TargetActorId = 0; monster.TargetAccountId = 0; monster.TargetEntityHandle = 0;
        ResetMonsterAoi(monster);
        monster.Combat.Effects.Clear(); monster.Combat.ShieldSlows.Clear();
        monster.HasCombatEffects = false;
        await BroadcastCombatAsync(monster.InstanceId, monster.SceneId, 0, 4,
            MonsterState(monster), excluded, monster.SceneOwnerActorId);
    }
}
