using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 智能辅助绑定状态与阶段/每日奖励。协议取自固定客户端系统80（SmallFunc）：
/// 168 查询状态、169 推进阶段、170 领取每日奖励，下行全部为 s2cAIAssistInfo。
/// </summary>
public sealed partial class NetworkEngine
{
    /// <summary>绑定智能辅助的查询与领取入口。</summary>
    private void RegisterAiAssistHandlers()
    {
        // AiSecretaryCC.initLogin → sendPb(168,{})；不回包时绑定按钮与剩余时间都不出现。
        RegisterEmpty(80, 168, SendAiAssistInfoAsync);
        // AiAssistantPanel.onClickAct → sendAiAssistantAct()。
        RegisterEmpty(80, 169, AdvanceAiAssistStageAsync);
        // AiAssistantPanel.onClickGetReward → sendAiAssistantGetReward()。
        RegisterEmpty(80, 170, ClaimAiAssistDailyAsync);
    }

    /// <summary>下发 s2cAIAssistInfo：已完成阶段、每日奖励状态与续费次数。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>80/168 发送完成的任务。</returns>
    private Task SendAiAssistInfoAsync(ClientSession session) =>
        SendAsync(session, AiAssistHelper.SystemId, 168, AiAssistInfoPacket(roles.Get(session)));

    /// <summary>按固定客户端字段号编码绑定状态。</summary>
    /// <param name="role">已提交角色。</param>
    /// <returns>可直接发送的 Protobuf 正文。</returns>
    private static byte[] AiAssistInfoPacket(RoleInfo role) => PacketHelper.Write(output =>
    {
        PacketHelper.Int(output, 1, AiAssistHelper.ActCount(role));
        PacketHelper.Int(output, 2, AiAssistHelper.DailyAwarded(role) ? 1 : 0);
        PacketHelper.Double(output, 3, AiAssistHelper.RenewCount(role));
    });

    /// <summary>推进一个阶段：满足任务或灵符条件后累计已完成阶段数。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>保存与状态重发完成的任务。</returns>
    private async Task AdvanceAiAssistStageAsync(ClientSession session)
    {
        await CommitGameplayAsync(session, candidate =>
        {
            if (!AiAssistHelper.Bound(candidate))
                throw new GameplayException("智能辅助尚未绑定。");
            JsonElement stages = config.Table("TeQuanMiscConfig").GetProperty("AITequanActive");
            // 阶段数已满时重复请求只回权威状态，不重复扣灵符。
            if (AiAssistHelper.ActCount(candidate) >= stages.GetArrayLength())
                return;
            JsonElement stage = AiAssistHelper.Stage(config, candidate);
            int kind = CombatEffectHelper.Number(stage, "t");
            int[] values = stage.GetProperty("v").EnumerateArray()
                .Select(value => value.GetInt32()).ToArray();
            if (kind == 1)
            {
                if (values.Length < 3)
                    throw new InvalidDataException("智能辅助阶段任务配置无效。");
                TaskHelper.Refresh(candidate, config);
                TaskDefinition? definition = TaskConfigCache.For(config)
                    .Find($"SystemTypeTaskConfig/{values[0]}/{values[1]}/{values[2]}");
                if (definition is null)
                    throw new GameplayException("智能辅助阶段任务尚未接入。");
                int progress = candidate.Game.Tasks.GetValueOrDefault(definition.Key)?.Progress ?? 0;
                if (progress < definition.Target)
                    throw new GameplayException("累计登录天数不满足。");
            }
            else if (kind == 2)
            {
                if (values.Length < 1 || values[0] <= 0)
                    throw new InvalidDataException("智能辅助灵符阶段配置无效。");
                long need = values[0];
                long have = candidate.Game.Currencies
                    .Where(currency => currency.Type == AiAssistHelper.LingFu)
                    .Sum(currency => currency.Amount);
                if (have < need)
                    throw new GameplayException("灵符不足。");
                RewardHelper.Consume(candidate, config,
                    [new RewardInfo(0, AiAssistHelper.LingFu, need)]);
            }
            else
                throw new GameplayException("该阶段条件尚未接入。");
            candidate.Game.Counters[AiAssistHelper.ActKey] = AiAssistHelper.ActCount(candidate) + 1;
        });
        await SendAiAssistInfoAsync(session);
    }

    /// <summary>领取智能辅助每日奖励，每个上海自然日一次。</summary>
    /// <param name="session">当前会话。</param>
    /// <returns>保存与状态重发完成的任务。</returns>
    private async Task ClaimAiAssistDailyAsync(ClientSession session)
    {
        await CommitGameplayAsync(session, candidate =>
        {
            if (!AiAssistHelper.Bound(candidate))
                throw new GameplayException("智能辅助尚未绑定。");
            if (AiAssistHelper.DailyAwarded(candidate))
                throw new GameplayException("今日智能辅助奖励已经领取。");
            RewardInfo[] rewards = AiAssistHelper.DailyRewards(config, candidate);
            if (rewards.Length == 0)
                throw new GameplayException("当前开服日没有可领取的每日奖励。");
            RewardHelper.Apply(candidate, config, rewards);
            candidate.Game.Counters[AiAssistHelper.DailyDayKey] = ItemUseCountHelper.CurrentDay();
        });
        await SendAiAssistInfoAsync(session);
    }
}
