using System.Text.Json;

namespace WebGame.Server;

/// <summary>国战职务、介绍页、NPC、首占领取与事件商店。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>领取每日职务奖励，使用共享事实中真实官职。</summary><param name="session">当前会话。</param><param name="request">真实空PB。</param><returns>保存任务。</returns>
    private async Task ClaimCountryWarPositionAsync(ClientSession session, Protocol.s2cReqPosReward request)
    {
        await CommitGameplayAsync(session, candidate =>
        {
            CountryWarStateInfo state = CountryWarHelper.RequireCapture(candidate, config);
            int day = int.Parse(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).ToString("yyyyMMdd"));
            if (state.PositionClaimed && state.PositionDay == day) return;
            // 这里只记录领取意图，奖励会在保存前国战门内按真实职务结算。
            state.PositionClaimed = true; state.PositionDay = day;
        });
    }

    /// <summary>领取剧本说明页配置礼包。</summary><param name="session">当前会话。</param><param name="request">页编号。</param><returns>保存任务。</returns>
    private async Task ClaimCountryWarGiftAsync(ClientSession session, Protocol.c2sCountryWarTabRewards request)
    {
        await CommitGameplayAsync(session, role =>
        {
            CountryWarStateInfo state = CountryWarHelper.Prepare(role, config);
            if (state.Story == 0 || request.Index is < 1 or > 4) throw new GameplayException("国战说明礼包编号无效。");
            int mask = 1 << request.Index;
            if ((state.GiftMask & mask) != 0) return;
            JsonElement row = CountryWarHelper.Prop(CountryWarHelper.Row(config, "NationalWarStoryTabConfig", state.Story), request.Index.ToString());
            RewardHelper.Apply(role, config, RewardHelper.Read(CountryWarHelper.Prop(row, "rewards")));
            state.GiftMask |= mask;
        });
    }

    /// <summary>领取本赛期真实阵营首次占城奖励。</summary><param name="session">当前会话。</param><param name="request">城池编号。</param><returns>保存任务。</returns>
    private async Task ClaimCountryWarFirstAsync(ClientSession session, Protocol.c2sCountryWarFirstBelong request)
    {
        RoleInfo[] all = await CountryWarSnapshotAsync();
        await CommitGameplayAsync(session, role =>
        {
            CountryWarStateInfo state = CountryWarHelper.RequireCapture(role, config);
            if (state.FirstClaimed.Contains(request.FbId)) return;
            var first = all.SelectMany(value => value.Game.CountryWar.Events).Where(value => value.Kind == "capture" &&
                value.Season == state.Season && value.Story == state.Story && value.City == request.FbId).MinBy(value => value.Sequence);
            if (first is null || first.Camp != state.Camp) throw new GameplayException("本阵营尚未取得该城池首占资格。");
            JsonElement row = CountryWarHelper.Prop(CountryWarHelper.Row(config, "NationalWarBelongConfig", state.Story), request.FbId.ToString());
            RewardHelper.Apply(role, config, RewardHelper.Read(CountryWarHelper.Prop(row, "rewards")));
            state.FirstClaimed.Add(request.FbId);
        });
    }

    /// <summary>领取国战剧情NPC操作礼包，必须在本方主城配置NPC附近。</summary><param name="session">当前会话。</param><param name="request">空PB。</param><returns>保存任务。</returns>
    private async Task ClaimCountryWarNpcAsync(ClientSession session, Protocol.c2sCountryWarOperation request)
    {
        await CommitGameplayAsync(session, role =>
        {
            CountryWarStateInfo state = CountryWarHelper.RequireCapture(role, config);
            if (state.NpcClaimed) return;
            JsonElement camp = CountryWarHelper.Prop(CountryWarHelper.Row(config, "NationalWarCampConfig", state.Story), state.Camp.ToString());
            if (CountryWarHelper.Int(camp, "cityFb") != role.InstanceId)
                throw new GameplayException("请前往本方主城领取国战礼包。");
            RequireCountryWarNpcNear(role, 92983);
            JsonElement rewards = CountryWarHelper.Prop(CountryWarHelper.Row(config, "NationalWarStoryConfig", state.Story), "rewards");
            RewardHelper.Apply(role, config, RewardHelper.Read(rewards)); state.NpcClaimed = true;
        });
    }

    /// <summary>客户端图腾任务消息只校验近距，不能代替实际伤害或夺城。</summary><param name="session">当前会话。</param><param name="request">空PB。</param><returns>校验完成任务。</returns>
    private Task TouchCountryWarTotemAsync(ClientSession session, Protocol.c2sCountryWarActCityTaskReq request)
    {
        RoleInfo role = roles.Get(session); var state = CountryWarHelper.RequireCapture(role, config);
        bool near = CountryWarHelper.MapRows(config, state.Story, role.InstanceId).Any(row =>
        {
            JsonElement position = CountryWarHelper.Prop(row, "pos");
            return CountryWarHelper.Int(row, "type") == 1 && position.ValueKind == JsonValueKind.Array &&
                position.GetArrayLength() == 2 && Math.Max(Math.Abs(role.X - position[0].GetInt32()), Math.Abs(role.Y - position[1].GetInt32())) <= 10;
        });
        if (!near) throw new GameplayException("角色不在国战图腾附近。");
        // 皇帝雕像、战备物资是本服按任务引导坐标补出来的静态交互物，客户端点“膜拜/采集”时只会发这条空 PB；
        // 不在这里补记一次触发事件，121 族日常任务（type119 → monster-kill）的进度就永远停在 0。
        SceneInfo? scene = config.Maps.FirstOrDefault(map => map.InstanceId == role.InstanceId && map.SceneId == role.MapId);
        MonsterSpawn? target = scene?.Spawns
            .Where(spawn => spawn.Source.StartsWith("SystemTypeTaskConfig/121/", StringComparison.Ordinal) ||
                spawn.Source.Contains("+country-war-align", StringComparison.Ordinal))
            .Where(spawn => Math.Abs(spawn.X - role.X) <= 4 && Math.Abs(spawn.Y - role.Y) <= 4)
            .OrderBy(spawn => Math.Abs(spawn.X - role.X) + Math.Abs(spawn.Y - role.Y))
            .FirstOrDefault();
        if (target != null)
            GameplayEventHelper.OnEvent(role, config,
                new GameplayEvent("monster-kill", target.MonsterId, 1, role.MapId, scene.InstanceType));
        return Task.CompletedTask;
    }

    /// <summary>发送当日各事件商店的真实购买数量，外层shopId、内层商品index与数量。</summary>
    /// <param name="session">当前会话。</param><param name="role">权威角色。</param><returns>原生商店列表任务。</returns>
    private Task SendCountryWarEventShopAsync(ClientSession session, RoleInfo role)
    {
        var state = CountryWarHelper.Current(role, config);
        JsonElement shops = CountryWarHelper.Row(config, "NationalWarEventStoreConfig", Math.Max(1, state.Story));
        int day = ItemUseCountHelper.CurrentDay();
        return SendAsync(session, 143, 27, PacketHelper.Write(output =>
        {
            foreach (JsonProperty shop in shops.EnumerateObject())
            {
                int shopId = int.Parse(shop.Name);
                PacketHelper.Nested(output, 1, PacketHelper.Write(row =>
                {
                    PacketHelper.Int(row, 1, shopId);
                    foreach (JsonProperty goods in shop.Value.EnumerateObject())
                    {
                        int index = int.Parse(goods.Name);
                        int bought = role.Game.Counters.GetValueOrDefault(CountryWarShopKey(state.Season, day, shopId, index));
                        if (bought > 0) PacketHelper.Nested(row, 2, CountryWarPair(index, bought));
                    }
                }));
            }
        }));
    }

    /// <summary>只在当日商人城的配置NPC两格内按真实价格和每日限购提交购买。</summary>
    /// <param name="session">当前会话。</param><param name="request">商品行与数量。</param><returns>保存与累计购买回执。</returns>
    private async Task BuyCountryWarEventAsync(ClientSession session, Protocol.c2sCountryWarEventShopReq request)
    {
        if (request.Index <= 0 || request.Count is < 1 or > 100)
            throw new GameplayException("国战商品或购买数量无效。");
        int shopId = 0, bought = 0;
        await CommitGameplayAsync(session, role =>
        {
            CountryWarStateInfo state = CountryWarHelper.RequireCapture(role, config);
            if (CountryWarCityEvent(state.Season, state.Story, role.InstanceId) != 1)
                throw new GameplayException("该城池今日没有云游商人。");
            RequireCountryWarNpcNear(role, 92984);
            JsonElement city = CountryWarHelper.Prop(CountryWarHelper.Row(config, "NationalWarEventConfig", state.Story),
                role.InstanceId.ToString());
            shopId = CountryWarHelper.Int(city, "shop");
            JsonElement goods = CountryWarHelper.Prop(CountryWarHelper.Prop(
                CountryWarHelper.Row(config, "NationalWarEventStoreConfig", state.Story), shopId.ToString()), request.Index.ToString());
            if (goods.ValueKind != JsonValueKind.Object) throw new GameplayException("国战商品不存在。");
            JsonElement limit = CountryWarHelper.Prop(goods, "limitInfo");
            if (CountryWarHelper.Int(limit, "type") != 1) throw new GameplayException("国战商品每日限购配置无效。");
            string key = CountryWarShopKey(state.Season, ItemUseCountHelper.CurrentDay(), shopId, request.Index);
            bought = checked(role.Game.Counters.GetValueOrDefault(key) + request.Count);
            if (bought > CountryWarHelper.Int(limit, "count")) throw new GameplayException("该商品今日购买次数已满。");
            // 扣费、发物和日限购事实在同一个独立候选中保存，满包不会留下单边扣费。
            RewardHelper.Consume(role, config, RewardHelper.Read(CountryWarHelper.Prop(goods, "costInfo"))
                .Select(value => value with { Count = checked(value.Count * request.Count) }));
            RewardHelper.Apply(role, config, RewardHelper.Read(CountryWarHelper.Prop(goods, "goods"))
                .Select(value => value with { Count = checked(value.Count * request.Count) }));
            role.Game.Counters[key] = bought;
        });
        await SendAsync(session, 143, 28, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, shopId); PacketHelper.Int(output, 2, request.Index); PacketHelper.Int(output, 3, bought);
        }));
    }

    /// <summary>构造赛季、业务日、商店、商品共同唯一的日限购事实键。</summary>
    /// <param name="season">赛季。</param><param name="day">业务日。</param><param name="shop">商店。</param>
    /// <param name="index">商品。</param><returns>角色计数键。</returns>
    private static string CountryWarShopKey(int season, int day, int shop, int index) =>
        $"country-war:shop:{season}:{day}:{shop}:{index}";

    /// <summary>验证角色位于准确国战NPC两格内，优先动态标记再读原始区域NPC。</summary>
    /// <param name="role">角色位置。</param><param name="npcId">配置NPC编号。</param>
    private void RequireCountryWarNpcNear(RoleInfo role, int npcId)
    {
        int story = CountryWarHelper.Current(role, config).Story;
        var npc = CountryWarHelper.MapRows(config, story, role.InstanceId).Select(row => CountryWarHelper.Prop(row, "npcInfo"))
            .FirstOrDefault(row => CountryWarHelper.Int(row, "id") == npcId);
        if (npc.ValueKind == JsonValueKind.Object &&
            Math.Max(Math.Abs(role.X - CountryWarHelper.Int(npc, "x")), Math.Abs(role.Y - CountryWarHelper.Int(npc, "y"))) <= 2) return;
        JsonElement staticNpcs = CountryWarHelper.Prop(config.GetMap(role.InstanceId, role.MapId).Area, "npc");
        if (staticNpcs.ValueKind == JsonValueKind.Array && staticNpcs.EnumerateArray().Any(row =>
                CountryWarHelper.Int(row, "npcId") == npcId &&
                Math.Max(Math.Abs(role.X - CountryWarHelper.Int(row, "posX")), Math.Abs(role.Y - CountryWarHelper.Int(row, "posY"))) <= 2)) return;
        throw new GameplayException("请靠近国战NPC。");
    }
}
