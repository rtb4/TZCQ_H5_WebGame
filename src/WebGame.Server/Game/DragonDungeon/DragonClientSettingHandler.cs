using System.Buffers.Binary;

namespace WebGame.Server;

/// <summary>客户端登录偏好、火龙界面确认及背包自动熔炼，复用Setting原生整数设置白名单。</summary>
public sealed partial class NetworkEngine
{
    /// <summary>角色已确认始祖法相界面解锁动画的永久显示事实。</summary>
    private const string AncestralPanelClaim = "fire-dragon:ancestral-panel";

    /// <summary>固定客户端已核实的普通设置及最大值；旧Acc设置只接受登录清零。</summary>
    /// <remarks>ClientSet枚举里的引导、红点和显示偏好编号均为纯客户端标记，保存它们
    /// 不影响任何经济或资格结算；此前白名单只覆盖十余个编号，其余设置项全部被
    /// “该客户端设置尚未接通”拒绝，表现为“设置里的配置无法保存”。208自动熔炼
    /// 与339始祖动画有独立资格校验，仍由下方分支处理，不在此表中。</remarks>
    private static readonly Dictionary<int, int> ClientSettingLimits = new()
    {
        [46] = 1106, // 商店红点日期：100 * getMonth() + getDay()。
        [207] = int.MaxValue, // 活动PersonalB的个人开服日显示标记。
        [230] = 1, [231] = 1, // 手机和PC登录显示标记，不作为领奖资格。
        [237] = int.MaxValue, [238] = 1, // 当日首次登录Unix秒及显示标记。
        [247] = 2, // 回收钱袋红点：未展示、已展示、已查看。
        [250] = 0, [251] = 0, [252] = 0,
        [270] = 0, [272] = 0, [328] = 0, // oldDataExchangeNewData2只清除旧设置。
        [329] = int.MaxValue, // 离线挂机地图偏好：客户端登录时重置为1，只保存显示选择。
        [256] = 1, // 副武器显示。
        [347] = 1 // 国战召唤确认的“今日不再提示”。
    };

    /// <summary>客户端ClientSet枚举里的纯显示/引导标记编号，统一按非负整数保存。</summary>
    /// <remarks>旧白名单只覆盖三段，设置面板新增的勾选/快捷键偏好编号落在空档
    /// （58~199、275~320、352以上）时被“该客户端设置尚未接通”拒绝，表现为
    /// “设置里的配置无法保存”。这些编号都是纯客户端偏好，不影响经济与资格，
    /// 统一放宽到0~1000；208自动熔炼、339始祖动画仍由下方资格分支单独处理。</remarks>
    private static bool IsDisplaySetting(int id) => id is >= 0 and <= 1000;

    /// <summary>保存白名单显示偏好、339永久动画标记或208自动熔炼，拒绝未知编号及非法值。</summary>
    /// <param name="session">持有账号门的准确角色会话。</param>
    /// <param name="body">Setting.sendSave的两个int：ClientSet编号及值。</param>
    /// <returns>同次角色保存完成任务；原请求没有独立应答包。</returns>
    private async Task SaveDragonClientSettingAsync(ClientSession session, byte[] body)
    {
        if (body.Length != 8)
            throw new InvalidDataException("客户端设置请求长度无效。");
        int id = BinaryPrimitives.ReadInt32LittleEndian(body);
        int value = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(4));
        // 208自动熔炼、339始祖动画由下方资格分支处理，不能当作普通显示偏好保存。
        bool display = id is not (208 or 339) && IsDisplaySetting(id);
        if (ClientSettingLimits.TryGetValue(id, out int maximum) || display)
        {
            int limit = ClientSettingLimits.TryGetValue(id, out maximum) ? maximum : int.MaxValue;
            if (value < 0 || value > limit)
                throw new GameplayException("客户端设置参数无效。");
            string key = $"client-setting:{id}";
            RoleInfo current = roles.Get(session);
            // 客户端已乐观更新本地值；仅保存显示偏好，不能回发会重启引导的全量初始化。
            if (!current.Game.Counters.TryGetValue(key, out int saved) || saved != value)
                await CommitGameplayAsync(session, candidate => candidate.Game.Counters[key] = value);
            return;
        }
        if (id == 208)
        {
            if (value is not (0 or 1))
                throw new GameplayException("自动熔炼开关参数无效。");
            RoleInfo current = roles.Get(session);
            if (value == 1 && PrivilegeHelper.SpecialAttributes(current, config).GetValueOrDefault(4) < 1)
                throw new GameplayException("尚未激活自动熔炼特权。");
            // 设置仅启动原客户端检查，不建立服务端计时器，也不替玩家勾选材料。
            if (current.Game.Counters.GetValueOrDefault(SmeltHelper.AutoKey) != value)
                await CommitGameplayAsync(session, candidate => candidate.Game.Counters[SmeltHelper.AutoKey] = value);
            else
                await SendDragonClientSettingStateAsync(session, current);
            return;
        }
        if (id != 339 || value != 1)
            throw new GameplayException("该客户端设置尚未接通。");
        RoleInfo role = roles.Get(session);
        if (role.Game.Claims.Contains(AncestralPanelClaim))
            return;
        await CommitGameplayAsync(session, candidate =>
        {
            // 339只代表已确认解锁动画；BOSS八件资格仍由独立996入口验证。
            if (!candidate.Game.OpenSystems.Contains(990))
                throw new GameplayException("始祖法相系统尚未开放。");
            candidate.Game.Claims.Add(AncestralPanelClaim);
        });
    }

    /// <summary>按Setting.parser整数布局恢复339、208及已保存的白名单偏好，与0/61字符串设置分开。</summary>
    /// <param name="session">初始化接收会话。</param><param name="role">已提交角色。</param>
    /// <returns>条数及ClientSet编号、整数值组成的S0/19发送任务。</returns>
    private Task SendDragonClientSettingStateAsync(ClientSession session, RoleInfo role)
    {
        // 完成996表示已经通过真实始祖界面；独立动画确认和BOSS解锁都可恢复显示标记。
        bool unlocked = role.Game.Claims.Contains(AncestralPanelClaim) ||
            role.Game.Claims.Contains(DragonDungeonHelper.AncestralBossClaim);
        int automatic = EffectiveAutoSmelt(role);
        session.AutoSmeltSent = automatic;
        List<int> values = [2, 339, unlocked ? 1 : 0, 208, automatic];
        // 仅追加已保存且仍合法的显示值；业务资格继续从服务端事实单独结算。
        // 遍历全部已保存键而非白名单，确保扩展后的自定义设置项也能跨登录恢复。
        foreach ((string key, int value) in role.Game.Counters
                     .Where(pair => pair.Key.StartsWith("client-setting:", StringComparison.Ordinal) &&
                         int.TryParse(pair.Key["client-setting:".Length..], out int id) && id is not (208 or 339) &&
                         IsDisplaySetting(id))
                     .OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (value < 0) continue;
            int id = int.Parse(key["client-setting:".Length..], System.Globalization.CultureInfo.InvariantCulture);
            values.Add(id);
            values.Add(value);
        }
        values[0] = (values.Count - 1) / 2;
        return SendAsync(session, 0, 19, Integers(values.ToArray()));
    }

    /// <summary>在真实特权4仍有效时恢复自动熔炼偏好，失效不清除玩家保存的偏好。</summary>
    /// <param name="role">真实角色和特权事实。</param><returns>客户端可执行的零或一。</returns>
    private int EffectiveAutoSmelt(RoleInfo role) =>
        role.Game.Counters.GetValueOrDefault(SmeltHelper.AutoKey) == 1 &&
        PrivilegeHelper.SpecialAttributes(role, config).GetValueOrDefault(4) > 0 ? 1 : 0;
}
