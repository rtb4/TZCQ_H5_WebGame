using System.Buffers.Binary;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>固定客户端CompoundCC的Bag合成与投入入口，协议解析与保存由统一框架负责。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>按真实PB类型注册合成、共享组和投入，配方查询仍使用原生单int。</summary>
    private void RegisterCompoundHandlers()
    {
        RegisterProtobuf(3, 20, Protocol.c2sMerge.Parser, MergeItemsAsync, rejectUnknownFields: true);
        RegisterBinary(3, 26, QueryCompoundAsync);
        RegisterProtobuf(3, 61, Protocol.c2sMergeGroupCnt.Parser, QueryCompoundGroupsAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(3, 62, Protocol.c2sMergeInvest.Parser, InvestCompoundAsync,
            rejectUnknownFields: true);
        RegisterProtobuf(3, 63, Protocol.c2sMergeInvestReset.Parser, ResetCompoundInvestmentAsync,
            rejectUnknownFields: true);
    }

    /// <summary>执行本批确定或随机产出配方；材料选择只引用服务端配置的准确槽位和选项。</summary>
    /// <param name="session">已持账号门的准确在线会话。</param><param name="request">生成类型验证后的真实请求。</param>
    /// <returns>保存及原生合成结果同步完成的任务。</returns>
    private async Task MergeItemsAsync(ClientSession session, Protocol.c2sMerge request)
    {
        if (request.RoleId != 0 || request.Currency is not (1 or 2) ||
            request.RateCosts.Count != 0 ||
            !double.IsFinite(request.Tab) || request.Tab != Math.Truncate(request.Tab) ||
            request.Tab < 1 || request.Tab > int.MaxValue)
            throw new GameplayException("合成角色、费用或材料选择参数无效。");
        int tab = (int)request.Tab;
        // 客户端合成按钮会在本地预检后静默丢弃请求，留一条入参日志才能区分“没发”与“发了被拒”。
        UIMessage.SendLogger($"合成请求 type={request.Type} tab={tab} index={request.Index} " +
            $"count={request.Count} currency={request.Currency} 选材={request.SelectCosts.Count} " +
            $"补材={request.Supplement.Count}");
        Dictionary<int, int> selections = [];
        List<RewardInfo> supplements = [];
        // 固定客户端选材只发送slot/index，不接受客户端指定UID、编号或数量覆盖配方。
        foreach (Protocol.mergeCommonProto selected in request.SelectCosts)
        {
            // sendCompoundData 会把“补材映射”直接塞进selectCosts，只带id与count；
            // 这类条目是玩家自选的替代材料，按补材处理，不能整包拒绝。
            if (!selected.HasSlot && !selected.HasIndex && selected.HasId && selected.HasCount &&
                !selected.HasUid && !selected.HasBagType && selected.Id > 0 && selected.Count > 0)
            {
                supplements.Add(new RewardInfo(1, selected.Id, selected.Count));
                continue;
            }
            if (!selected.HasSlot || !selected.HasIndex || selected.Slot < 1 || selected.Index < 1 ||
                selected.HasId || selected.HasCount || selected.HasUid || selected.HasBagType ||
                !selections.TryAdd(selected.Slot, selected.Index))
                throw new GameplayException("合成材料选择字段或重复槽位无效。");
        }
        foreach (Protocol.awardItemProto selected in request.Supplement)
        {
            if (selected.HasUid || !selected.HasType || !selected.HasId || !selected.HasCount ||
                selected.Type is not (0 or 1) || selected.Id <= 0 || selected.Count <= 0)
                throw new GameplayException("合成补材字段无效。");
            supplements.Add(new RewardInfo(selected.Type, selected.Id, selected.Count));
        }
        CompoundHelper.MergeResult result = new(false, 0);
        await CommitGameplayAsync(session, candidate =>
            result = CompoundHelper.Merge(candidate, config, request.Type, tab, request.Index, request.Count,
                request.Currency, selections, supplements));
        // 背包与装备的统一差量已经在提交后发送；随后回应原生UI的合成动画及成功次数。
        if (result.SuccessCount < request.Count)
            await SendNoticeAsync(session, $"本次合成成功{result.SuccessCount}次，失败{request.Count - result.SuccessCount}次。");
        if (result.SuccessCount == 0)
            return;
        await SendAsync(session, 3, 20, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, 0);
            PacketHelper.Int(output, 2, request.Type);
            PacketHelper.Int(output, 3, tab);
            PacketHelper.Int(output, 4, request.Index);
            PacketHelper.Int(output, 5, result.SuccessCount);
            PacketHelper.Int(output, 6, result.Worn ? 1 : 0);
            if (request.HasClientFlag)
                PacketHelper.Int(output, 7, request.ClientFlag);
        }));
    }

    /// <summary>查询固定配置中合法合成族的完整真实状态，后台读取不开放该族的主动合成资格。</summary>
    /// <param name="session">已入游会话。</param><param name="body">原生一个int合成族编号。</param>
    /// <returns>S3/26发送完成的任务。</returns>
    private Task QueryCompoundAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 4)
            throw new InvalidDataException("合成状态请求长度无效。");
        return SendCompoundTypeAsync(session, roles.Get(session), BinaryPrimitives.ReadInt32LittleEndian(body));
    }

    /// <summary>查询共享途径次数，消息本身为空PB且必须经过原生必填及未知字段校验。</summary>
    /// <param name="session">已入游会话。</param><param name="request">无字段的准确PB。</param>
    /// <returns>共享组状态发送完成的任务。</returns>
    private Task QueryCompoundGroupsAsync(ClientSession session, Protocol.c2sMergeGroupCnt request) =>
        SendCompoundGroupsAsync(session, roles.Get(session));

    /// <summary>扣除准确序号投入量并与投入事实同次保存，不提前授予最终产物。</summary>
    /// <param name="session">已持账号门的会话。</param><param name="request">真实投入请求。</param>
    /// <returns>保存与投入状态同步完成的任务。</returns>
    private async Task InvestCompoundAsync(ClientSession session, Protocol.c2sMergeInvest request)
    {
        await CommitGameplayAsync(session, candidate => CompoundHelper.Invest(candidate,
            config, request.Type, request.Tab, request.Index, request.InvestIndex, request.Count));
    }

    /// <summary>只有完成产物的投入面板允许重置，重复重置不返还材料也不重复发奖。</summary>
    /// <param name="session">已持账号门的会话。</param><param name="request">真实重置请求。</param>
    /// <returns>保存及客户端本轮完成标记清除的任务。</returns>
    private async Task ResetCompoundInvestmentAsync(ClientSession session, Protocol.c2sMergeInvestReset request)
    {
        await CommitGameplayAsync(session, candidate =>
            CompoundHelper.ResetInvestment(candidate, config, request.Type, request.Tab, request.Index));
        await SendAsync(session, 3, 63, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, request.Type);
            PacketHelper.Int(output, 2, request.Tab);
            PacketHelper.Int(output, 3, request.Index);
            PacketHelper.Int(output, 4, 0);
        }));
    }

    /// <summary>登录恢复本批全部配方事实，清除客户端上次连接缓存；不读取历史采集作为角色状态。</summary>
    /// <param name="session">新登录会话。</param><param name="role">已加载真实存档。</param>
    /// <returns>全量状态发送完成的任务。</returns>
    private async Task SendCompoundStateAsync(ClientSession session, RoleInfo role)
    {
        foreach (int type in CompoundHelper.Types)
            await SendCompoundTypeAsync(session, role, type);
        await SendCompoundRatesAsync(session, role);
        await SendCompoundGroupsAsync(session, role);
    }

    /// <summary>仅在准确配方次数、完成标记、投入或共享组变更时发送提交后的权威差量。</summary>
    /// <param name="session">接收提交结果的当前连接。</param>
    /// <param name="before">未修改的提交前快照。</param><param name="after">已保存并发布的角色。</param>
    /// <returns>必要合成状态通知完成的任务。</returns>
    private async Task SendCompoundChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        // 普通道具、货币或其它玩法计数变化不能触发全部配方重发。
        foreach (int type in CompoundHelper.Types)
        {
            string prefix = $"compound:{type}:";
            if (!before.Game.Counters.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                    .Any(pair => after.Game.Counters.GetValueOrDefault(pair.Key) != pair.Value) &&
                !after.Game.Counters.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                    .Any(pair => before.Game.Counters.GetValueOrDefault(pair.Key) != pair.Value))
                continue;
            foreach (JsonElement recipe in CompoundHelper.Recipes(config, type))
            {
                int tab = recipe.GetProperty("tab").GetInt32(), index = recipe.GetProperty("index").GetInt32();
                if (CompoundHelper.Count(before, type, tab, index) != CompoundHelper.Count(after, type, tab, index) ||
                    CompoundHelper.Merged(before, type, tab, index) != CompoundHelper.Merged(after, type, tab, index) ||
                    CompoundHelper.FailCount(before, type, tab, index) != CompoundHelper.FailCount(after, type, tab, index) ||
                    CompoundHelper.ProgressCount(before, type, tab, index) !=
                    CompoundHelper.ProgressCount(after, type, tab, index))
                    await SendCompoundDetailAsync(session, after, type, tab, index);
                if (recipe.TryGetProperty("baseRate", out _) &&
                    CompoundHelper.FailCount(before, type, tab, index) != CompoundHelper.FailCount(after, type, tab, index))
                    await SendCompoundRateAsync(session, after, type, tab, index);
                if (recipe.TryGetProperty("investment", out JsonElement investment) &&
                    Enumerable.Range(1, investment.GetArrayLength()).Any(position =>
                        CompoundHelper.Invested(before, type, tab, index, position) !=
                        CompoundHelper.Invested(after, type, tab, index, position)))
                    await SendCompoundInvestmentAsync(session, after, type, tab, index);
            }
        }
        if (before.Game.Counters.GetValueOrDefault(CompoundHelper.GroupKey(2)) !=
            after.Game.Counters.GetValueOrDefault(CompoundHelper.GroupKey(2)))
            await SendCompoundGroupsAsync(session, after);
    }

    /// <summary>按CompoundCC.updateServerData真实八int头及投入布局发送全族状态，大族按协议长度分包。</summary>
    /// <param name="session">接收连接。</param><param name="role">已提交角色。</param>
    /// <param name="type">固定配置中存在的合成族。</param><returns>全部S3/26分包发送完成的任务。</returns>
    private async Task SendCompoundTypeAsync(ClientSession session, RoleInfo role, int type)
    {
        JsonElement[] recipes = CompoundHelper.QueryRecipes(config, type);
        int start = 0;
        do
        {
            int end = start, length = 4;
            // 客户端逐配方更新缓存，允许分包；68族3240条不能挤进一个65533字节正文。
            while (end < recipes.Length)
            {
                int slots = recipes[end].TryGetProperty("investment", out JsonElement investments)
                    ? investments.GetArrayLength() : 0;
                long rowLength = 32L + slots * 8L;
                if (rowLength > ushort.MaxValue - 6)
                    throw new InvalidDataException("单条合成状态超出协议正文上限。");
                if (length + rowLength > ushort.MaxValue - 2) break;
                length += (int)rowLength;
                end++;
            }
            using GameByteWriter writer = new();
            writer.Int(end - start);
            for (int recipeIndex = start; recipeIndex < end; recipeIndex++)
            {
                JsonElement recipe = recipes[recipeIndex];
                int tab = recipe.GetProperty("tab").GetInt32(), index = recipe.GetProperty("index").GetInt32();
                int count = CompoundHelper.Count(role, type, tab, index);
                int slots = recipe.TryGetProperty("investment", out JsonElement investments)
                    ? investments.GetArrayLength() : 0;
                writer.Int(type);
                writer.Int(tab);
                writer.Int(index);
                writer.Int(CompoundHelper.ProgressCount(role, type, tab, index));
                writer.Int(-1); // 当前配置无ensureTimes；-1表示无保底，不用成功次数虚构保底进度。
                writer.Int(CompoundHelper.Merged(role, type, tab, index) ? 1 : 0);
                writer.Int(type == 79 ? CompoundHelper.FailCount(role, type, tab, index) : count);
                writer.Int(slots);
                for (int position = 1; position <= slots; position++)
                {
                    writer.Int(position);
                    writer.Int(CompoundHelper.Invested(role, type, tab, index, position));
                }
            }
            await SendAsync(session, 3, 26, writer.ToArray());
            start = end;
        }
        while (start < recipes.Length);
    }

    /// <summary>发送原生S3/27单配方已完成合成事实，固定required字段即使为零也显式写入。</summary>
    /// <param name="session">接收连接。</param><param name="role">已提交角色。</param>
    /// <param name="type">族。</param><param name="tab">页。</param><param name="index">配方序号。</param>
    /// <returns>单项发送完成的任务。</returns>
    private Task SendCompoundDetailAsync(ClientSession session, RoleInfo role, int type, int tab, int index) =>
        SendAsync(session, 3, 27, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, type);
            PacketHelper.Int(output, 2, tab);
            PacketHelper.Int(output, 3, index);
            PacketHelper.Int(output, 4, CompoundHelper.ProgressCount(role, type, tab, index));
            PacketHelper.Int(output, 5, -1);
            PacketHelper.Int(output, 6, CompoundHelper.Merged(role, type, tab, index) ? 1 : 0);
            PacketHelper.Int(output, 7, type == 79 ? CompoundHelper.FailCount(role, type, tab, index) :
                CompoundHelper.Count(role, type, tab, index));
        }));

    /// <summary>恢复原生概率面板的全量失败次数，固定S3/50只包含配置baseRate的配方。</summary>
    /// <param name="session">接收连接。</param><param name="role">已提交角色。</param>
    /// <returns>概率状态发送完成。</returns>
    private Task SendCompoundRatesAsync(ClientSession session, RoleInfo role)
    {
        JsonElement[] recipes = CompoundHelper.Types.SelectMany(type => CompoundHelper.Recipes(config, type))
            .Where(recipe => recipe.TryGetProperty("baseRate", out _)).ToArray();
        using GameByteWriter writer = new();
        writer.Int(recipes.Length);
        foreach (JsonElement recipe in recipes)
        {
            int type = recipe.GetProperty("comType").GetInt32(), tab = recipe.GetProperty("tab").GetInt32(),
                index = recipe.GetProperty("index").GetInt32();
            writer.Int(type);
            writer.Int(tab);
            writer.Int(index);
            writer.Int(CompoundHelper.FailCount(role, type, tab, index));
            writer.Int(0); // 固定配置没有可核实的吐槽补偿规则，不开放补偿按钮。
        }
        return SendAsync(session, 3, 50, writer.ToArray());
    }

    /// <summary>以原生S3/51五int布局更新概率配方当前失败次数。</summary>
    /// <param name="session">接收连接。</param><param name="role">已提交角色。</param>
    /// <param name="type">族。</param><param name="tab">页。</param><param name="index">配方。</param>
    /// <returns>单项概率状态发送完成。</returns>
    private Task SendCompoundRateAsync(ClientSession session, RoleInfo role, int type, int tab, int index) =>
        SendAsync(session, 3, 51, Integers(type, tab, index, CompoundHelper.FailCount(role, type, tab, index), 0));

    /// <summary>发送龙魂投入完整清单，客户端以本包替换当前配方投入缓存。</summary>
    /// <param name="session">接收连接。</param><param name="role">已提交角色。</param>
    /// <param name="type">族。</param><param name="tab">页。</param><param name="index">配方序号。</param>
    /// <returns>原生S3/62发送完成的任务。</returns>
    private Task SendCompoundInvestmentAsync(ClientSession session, RoleInfo role, int type, int tab, int index)
    {
        JsonElement recipe = CompoundHelper.Recipe(config, type, tab, index);
        int slots = recipe.GetProperty("investment").GetArrayLength();
        return SendAsync(session, 3, 62, PacketHelper.Write(output =>
        {
            PacketHelper.Int(output, 1, type);
            PacketHelper.Int(output, 2, tab);
            PacketHelper.Int(output, 3, index);
            for (int position = 1; position <= slots; position++)
                PacketHelper.Nested(output, 7, PacketHelper.Write(item =>
                {
                    PacketHelper.Int(item, 1, position);
                    PacketHelper.Int(item, 2, CompoundHelper.Invested(role, type, tab, index, position));
                }));
        }));
    }

    /// <summary>发送九五至尊两途径共用的角色次数，零值也下发以清除旧缓存。</summary>
    /// <param name="session">接收连接。</param><param name="role">真实角色事实。</param>
    /// <returns>原生S3/61完成的任务。</returns>
    private Task SendCompoundGroupsAsync(ClientSession session, RoleInfo role) =>
        SendAsync(session, 3, 61, PacketHelper.Write(output => PacketHelper.Nested(output, 1,
            PacketHelper.Write(item =>
            {
                PacketHelper.Int(item, 1, 2);
                PacketHelper.Int(item, 2, role.Game.Counters.GetValueOrDefault(CompoundHelper.GroupKey(2)));
            }))));
}
