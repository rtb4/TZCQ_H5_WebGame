using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>恢复模块532652的技能书学习和主角色技能列表协议。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>显式注册职业书和神话学习，保留真实消息号及各自正文结构。</summary>
    private void RegisterSkillHandlers()
    {
        RegisterBinary(2, 45, LearnRoleSkillAsync);
        RegisterBinary(2, 47, LearnGodRoleSkillAsync);
    }

    /// <summary>解析原始职业书请求，经角色聚合事务完成扣书和技能学习。</summary>
    /// <param name="session">已持有账号门的入游会话。</param><param name="body">roleId/index/lv/job/subJob五个小端int。</param>
    /// <returns>事务提交及统一技能差异通知完成的任务。</returns>
    private async Task LearnRoleSkillAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 20)
            throw new InvalidDataException("技能学习请求长度无效。");
        int roleId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        int level = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(8));
        int job = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(12));
        int subJob = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(16));
        await CommitGameplayAsync(session, role => SkillHelper.Learn(role, config, roleId, index, level, job, subJob));
    }

    /// <summary>按RoleSkillCC.sendGodLearn的两个Int32解析神话请求，提交后沿统一技能差异链同步。</summary>
    /// <param name="session">持有账号门的准确主角色会话。</param><param name="body">roleId和技能位置。</param>
    /// <returns>准确扣书、神话事实保存及既有差异同步完成的任务。</returns>
    private async Task LearnGodRoleSkillAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("神话学习请求长度无效。");
        int roleId = BinaryPrimitives.ReadInt32LittleEndian(body);
        int index = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        await CommitGameplayAsync(session, role => SkillHelper.LearnGod(role, config, roleId, index));
    }

    /// <summary>登录时建立主角色技能字典，零级条目用于客户端技能书和技能槽判断。</summary>
    /// <param name="session">当前会话。</param><param name="role">已提交角色。</param>
    /// <returns>真实S2/44全量发送完成的任务。</returns>
    private Task SendRoleSkillsAsync(ClientSession session, RoleInfo role)
    {
        RoleSkillInfo[] skills = SkillHelper.Entries(role, config);
        using GameByteWriter writer = new();
        writer.Int(0);
        writer.Int(1);
        writer.Int(skills.Length);
        foreach (RoleSkillInfo skill in skills)
        {
            writer.Int(skill.Index);
            writer.Int(skill.Level);
            writer.Int(skill.IsGod);
        }
        return SendAsync(session, 2, 44, writer.ToArray());
    }

    /// <summary>提交后同步已变更技能，再更新主控实体可用技能池；不在事务提交前展示学习成功。</summary>
    /// <param name="session">当前会话。</param><param name="before">提交前快照。</param><param name="after">已提交快照。</param>
    /// <returns>技能列表增量和战斗技能池发送完成的任务。</returns>
    private async Task SendSkillChangesAsync(ClientSession session, RoleInfo before, RoleInfo after)
    {
        if (before.Job != after.Job || before.Game.SubJob != after.Game.SubJob)
        {
            // 24/1先切职业，再重建全部技能字典，不能拿旧分支的单条更新覆盖新分支。
            await SendRoleSkillsAsync(session, after);
            await SendAsync(session, 2, 20, CombatSkills(after));
            return;
        }
        bool changed = false;
        foreach (RoleSkillInfo skill in after.Game.Skills.Values.OrderBy(skill => skill.Index))
        {
            if (before.Game.Skills.TryGetValue(skill.Index, out RoleSkillInfo? old) &&
                old.Level == skill.Level && old.IsGod == skill.IsGod)
                continue;
            await SendAsync(session, 2, 43, Integers(0, skill.Index, skill.Level, skill.IsGod));
            changed = true;
        }
        if (changed || !SkillHelper.SkillIds(before, config).SequenceEqual(SkillHelper.SkillIds(after, config)))
            await SendAsync(session, 2, 20, CombatSkills(after));
    }
}
