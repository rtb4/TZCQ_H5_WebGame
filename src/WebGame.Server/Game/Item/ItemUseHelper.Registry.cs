namespace WebGame.Server;

/// <summary>道具使用类型注册及专属系统保留入口。</summary>
internal sealed partial class ItemUseHelper
{
    //常用道具记录：
    // 10150 388w灵符+神兽内丹
    // 270085 黄金

    /// <summary>为固定快照的全部76种类型显式登记分支，再绑定已经核实的通用效果。</summary>
    private void RegisterEffects()
    {
        // 预留项只说明接入位置；补玩法时替换同一注册项，不能凭名称直接发放属性或货币。
        foreach ((int type, string name) in new (int, string)[]
        {
            (0, "材料、展示和系统入口"), (1, "随机礼包"), (2, "称号激活"),
            (3, "固定资源奖励及专属系统"), (4, "目标等级与经验转换"),
            (5, "经验或随机技能书"), (6, "养成系统直升"),
            (7, "自选礼包"), (8, "系统解锁"), (9, "固定奖励及专属入口"),
            (20, "技能觉醒"), (21, "伙伴与红颜"), (24, "神祇部件与变身"),
            (26, "技能学习"), (27, "药品效果与冷却"), (28, "传送与回城"),
            (29, "拾取精灵"), (30, "会员与渡劫"), (33, "神祇激活"),
            (34, "组队与行会召唤"), (35, "未鉴定装备"), (36, "跟宠激活"),
            (37, "坐骑与装扮"), (38, "特权"), (42, "跨服争霸"),
            (43, "专属外观"), (44, "离线挂机"), (45, "专属副本"),
            (46, "精英赛"), (48, "特殊宝箱"), (49, "魔族材料"),
            (50, "仙环直升"), (52, "行会与全服红包"), (53, "步影直升"),
            (54, "墓碑BOSS召唤"), (56, "副本次数"), (58, "灵符专属奖励"),
            (59, "至尊外观与签名"), (60, "矿工与矿锄"), (61, "等级增量"),
            (62, "通天之路"), (63, "真实充值"), (64, "大陆直飞"),
            (65, "转生"), (66, "矿洞特权"), (67, "最终转生"),
            (68, "白嫖会员"), (69, "养成丹药"), (71, "法象个人BOSS"),
            (72, "法象高级BOSS"), (73, "怪物图鉴"), (74, "魔盒与乾坤袋"),
            (75, "鬼域与古器"), (76, "专属成长丹药"), (77, "古器直升"),
            (78, "福利BOSS次数"), (79, "大陆任务"), (80, "登仙台神魂"),
            (81, "天罚殿"), (82, "登仙台个人副本"), (83, "轩辕剑魄"),
            (84, "飞剑经验"), (86, "神话技能"), (87, "兽魂与兽骨"),
            (88, "专属体力"), (89, "跨服战令"), (90, "圣龙传送"),
            (91, "五域灵力"), (92, "不灭战魂"), (93, "国战武将"),
            (94, "国战战令"), (95, "宝彩加注"), (96, "国战兵力"),
            (97, "创灭龙魂"), (98, "专属战令经验"), (99, "拾取体验特权")
        })
            handlers.Add(type, new ItemUseRegistration(name, null));

        Register(1, UseRandomGift);
        Register(3, UseFixedGift);
        Register(4, UseTargetLevel);
        Register(5, UseExperience);
        Register(6, context => ChangeJobHelper.UseTargetRebirth(context.Role, config, context.Entry,
            context.Request.Count));
        Register(7, UseOptionalGift);
        Register(8, UseSystemOpen);
        Register(9, UseFixedGift);
        Register(27, context => ItemMedicineHelper.Use(context.Role, config, context.Entry, context.Request.Count));
        Register(28, context => ItemTravelHelper.Apply(context.Role, config, context.Entry, context.Request.Count));
        Register(38, UsePrivilege);
        Register(61, UseLevelIncrement);
        Register(63, context => RechargeHelper.UseItem(context.Role, config, context.Entry, context.Request.Count));
        Register(65, context => RebirthHelper.UseNormalItem(context.Role, config, context.Entry, context.Request.Count));
        Register(67, context => RebirthHelper.UseExtraItem(context.Role, config, context.Entry, context.Request.Count));
        Register(69, context => GrowthPillHelper.Use(context.Role, config, context.Entry, context.Request.Count));
        Register(74, UseRandomGift);
        Register(48, context => context.Rewards.AddRange(
            FlippingFunHelper.BoxRewards(config, context.Entry, context.Request.Count)));
        Register(95, context => MarkSixHelper.UseTicket(context.Role, config,
            context.Entry, context.Request.Count));
    }

    /// <summary>将预留类型替换成已核实处理函数，保留原始类型名和明确的一对一分发关系。</summary>
    /// <param name="type">真实ItemConfig.useType。</param><param name="effect">只变更候选的效果处理。</param>
    private void Register(int type, Action<ItemUseContext> effect) =>
        handlers[type] = new ItemUseRegistration(handlers[type].Name, effect);
}
