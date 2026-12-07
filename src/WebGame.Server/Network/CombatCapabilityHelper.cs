using System.Globalization;

namespace WebGame.Server;

/// <summary>让本地启动适配与服务端攻击入口共用战斗机制支持范围。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>列举已接通执行机制的技能配置，客户端仍只从角色实际已学列表中选择。</summary>
    /// <returns>稳定排序的真实技能编号，不授予技能或绕过服务端学习校验。</returns>
    public int[] GetExecutableCombatSkillIds() =>
        config.Table("SkillsConfig").EnumerateObject()
            .Where(entry => IsExecutableCombatSkill(entry.Value))
            .Select(entry => int.Parse(entry.Name, CultureInfo.InvariantCulture))
            .Order().ToArray();
}
