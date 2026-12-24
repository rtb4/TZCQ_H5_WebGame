using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 行会（37 号系统）配置读取、协议正文编码与只读诊断。
/// 依据本地 1460 配置 GuildConfig/GuildCreateConfig/GuildLevelConfig/GuildCommonSkillConfig
/// 与客户端主包 Guild 数据类（模块 72250）的 postGuildInfo/postMembers/postSkillInfo 等解析顺序。
/// </summary>
internal static class GuildHelper
{
    private static readonly ConditionalWeakTable<GameConfig, GuildPublicState> publicStates = new();

    /// <summary>新宿主接入玩家前从本服数据库重新恢复行会公共实体。</summary>
    /// <param name="config">当前宿主配置。</param><param name="serverId">当前服务器编号。</param>
    public static void Initialize(GameConfig config, int serverId)
    {
        GuildPublicState restored = new(serverId);
        publicStates.Remove(config);
        publicStates.Add(config, restored);
    }

    /// <summary>取得本宿主行会公共事实；缺少初始化直接失败。</summary>
    /// <param name="config">宿主配置。</param><returns>行会公共状态服务。</returns>
    public static GuildPublicState PublicState(GameConfig config) =>
        publicStates.TryGetValue(config, out GuildPublicState? state) ? state :
            throw new InvalidOperationException("行会公共状态尚未初始化。");

    /// <summary>按表名与键读取配置行，不存在时返回 false。</summary>
    /// <param name="config">固定配置。</param><param name="table">配置表名。</param><param name="key">键。</param>
    /// <param name="row">配置行。</param>
    /// <returns>存在时为真。</returns>
    public static bool TryRow(GameConfig config, string table, string key, out JsonElement row)
    {
        row = default;
        try
        {
            if (config.Table(table).ValueKind != JsonValueKind.Object ||
                !config.Table(table).TryGetProperty(key, out row))
                return false;
            return row.ValueKind == JsonValueKind.Object;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>读取配置行整数字段。</summary>
    /// <param name="row">配置行。</param><param name="name">字段名。</param><param name="fallback">缺失回退。</param>
    /// <returns>整数值。</returns>
    public static int Int(JsonElement row, string name, int fallback = 0) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int result) ? result : fallback;

    /// <summary>读取 GuildConfig 整数字段。</summary>
    /// <param name="config">配置。</param><param name="name">字段名。</param><param name="fallback">回退。</param>
    /// <returns>整数值。</returns>
    public static int GuildConfigInt(GameConfig config, string name, int fallback)
    {
        try { return Int(config.Table("GuildConfig"), name, fallback); }
        catch (Exception) { return fallback; }
    }

    /// <summary>读取 GuildConfig 整数数组字段。</summary>
    /// <param name="config">配置。</param><param name="name">字段名。</param>
    /// <returns>整数数组。</returns>
    public static int[] GuildConfigInts(GameConfig config, string name)
    {
        try
        {
            JsonElement root = config.Table("GuildConfig");
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out JsonElement array) &&
                array.ValueKind == JsonValueKind.Array)
                return array.EnumerateArray().Select(value => value.TryGetInt32(out int number) ? number : 0).ToArray();
        }
        catch (Exception) { }
        return [];
    }

    /// <summary>客户端 GuildOffice 枚举与 GuildLang.office 文案：0 成员/1 精英/2 堂主/3 护法/4 长老/5 副帮主/6 帮主。</summary>
    public static readonly string[] OfficeNames = ["成员", "精英", "堂主", "护法", "长老", "副帮主", "帮主"];

    /// <summary>行会公告最大字符数（客户端 GuildNoticeWin 编辑后由 S37/1 notice 文本展示；服务端防超长与控制字符）。</summary>
    public const int NoticeMaxLength = 200;

    /// <summary>行会改名名称最大字符数（GuildConfig.guildNameRule：不超过6个字；客户端输入转小写后由 C37/31 提交）</summary>
    public const int NameMaxLength = 6;

    /// <summary>行会频道单条消息最大字符数（沿用 ChatHandler 普通文本策略 1..120 字，与客户端行会频道输入一致）。</summary>
    public const int ChatMaxLength = 120;

    /// <summary>读取行会频道发言冷却秒数（ChatConstConfig.chatCd，本地为 3 秒，最低 3 秒）。</summary>
    /// <param name="config">配置。</param>
    /// <returns>冷却秒数。</returns>
    public static int ChatCooldownSeconds(GameConfig config) =>
        Math.Max(3, TaskConfigCache.Int(config.Table("ChatConstConfig"), "chatCd", 3));

    /// <summary>读取行会频道历史保留/返回上限（ChatConstConfig.chatListLimit，本地为 100，限制 1..200）。</summary>
    /// <param name="config">配置。</param>
    /// <returns>历史条数上限。</returns>
    public static int ChatHistoryLimit(GameConfig config) =>
        Math.Clamp(TaskConfigCache.Int(config.Table("ChatConstConfig"), "chatListLimit", 100), 1, 200);

    /// <summary>读取行会频道解锁等级（GuildConfig.chatLv，本地为 40；客户端 ChatGuildPanel.openCheck 使用）。</summary>
    /// <param name="config">配置。</param>
    /// <returns>最低角色等级。</returns>
    public static int ChatLevel(GameConfig config) => GuildConfigInt(config, "chatLv", 40);

    /// <summary>弹劾会长消耗货币编号（客户端 RewardData.createSponsor → MoneyConst.sponsor=33 灵符）。</summary>
    public const int ImpeachCurrency = 33;
    /// <summary>弹劾会长默认消耗（GuildConfig.impeachCost=10000 灵符）。</summary>
    public const int DefaultImpeachCost = 10000;
    /// <summary>弹劾会长默认离线等待秒数（GuildConfig.impeachTime[*]=259200 秒=3 天）。</summary>
    public const int DefaultImpeachSeconds = 259200;
    /// <summary>仅测试进程可设置的离线等待秒数覆盖环境变量；正式进程不设置时严格读取 GuildConfig.impeachTime。</summary>
    public const string ImpeachWaitOverrideVariable = "WEBGAME_GUILD_IMPEACH_WAIT_OVERRIDE";

    /// <summary>读取弹劾会长消耗（GuildConfig.impeachCost，最低 0）。</summary>
    /// <param name="config">配置。</param>
    /// <returns>灵符数量。</returns>
    public static int ImpeachCost(GameConfig config) => Math.Max(0, GuildConfigInt(config, "impeachCost", DefaultImpeachCost));

    /// <summary>读取弹劾会长所需帮主离线秒数（GuildConfig.impeachTime[发起者职位]；客户端 RoleMiniMenu case16 以 impeachTime[myOffice] 判断）。</summary>
    /// <param name="config">配置。</param>
    /// <param name="office">发起弹劾者职位（0..5）。</param>
    /// <returns>所需离线秒数；配置缺失时回退 259200。</returns>
    public static int ImpeachWaitSeconds(GameConfig config, int office)
    {
        // 仅测试进程用于把 3 天等待缩短到秒级以实测真实弹劾成功路径；正式服务不设置该变量。
        if (int.TryParse(Environment.GetEnvironmentVariable(ImpeachWaitOverrideVariable), out int over) &&
            over >= 0 && over <= DefaultImpeachSeconds)
            return over;
        try
        {
            JsonElement root = config.Table("GuildConfig");
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("impeachTime", out JsonElement times) &&
                times.ValueKind == JsonValueKind.Object &&
                times.TryGetProperty(Math.Clamp(office, 0, 5).ToString(CultureInfo.InvariantCulture), out JsonElement value) &&
                value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int seconds) && seconds >= 0)
                return seconds;
        }
        catch (Exception) { }
        return DefaultImpeachSeconds;
    }

    /// <summary>客户端 Guild 模块（模块 72250）php 审核字段默认值（1460 与 9377 主包构造函数一致）：phpNotice=1/phpCreatePlayerLv=0/phpCreateMoney=0/phpChangeName=0/changeNameReviewing=1。</summary>
    public const int DefaultPhpNotice = 1;
    public const int DefaultPhpCreatePlayerLv = 0;
    public const int DefaultPhpCreateMoney = 0;
    public const int DefaultPhpChangeName = 0;
    public const int DefaultChangeNameReviewing = 1;

    /// <summary>本地模拟 PHP 审核后台下发 S37/75 phpNotice 的测试进程环境变量（正式进程不设置时使用客户端默认值 1）。</summary>
    public const string PhpNoticeVariable = "WEBGAME_GUILD_PHP_NOTICE";
    /// <summary>本地模拟 PHP 审核后台下发 S37/75 phpCreatePlayerLv 的测试进程环境变量（默认 0=不限制创建行会等级）。</summary>
    public const string PhpCreatePlayerLvVariable = "WEBGAME_GUILD_PHP_CREATE_PLAYER_LV";
    /// <summary>本地模拟 PHP 审核后台下发 S37/75 phpCreateMoney 的测试进程环境变量（默认 0=不限制创建行会累计充值）。</summary>
    public const string PhpCreateMoneyVariable = "WEBGAME_GUILD_PHP_CREATE_MONEY";
    /// <summary>本地模拟 PHP 审核后台下发 S37/76 phpChangeName 的测试进程环境变量（默认 0=本地直接 C37/31 改名，无外部审核队列）。</summary>
    public const string PhpChangeNameVariable = "WEBGAME_GUILD_PHP_CHANGE_NAME";
    /// <summary>本地模拟 PHP 审核后台下发 S37/76 changeNameReviewing 的测试进程环境变量（默认 1=客户端初始非审核中语义）。</summary>
    public const string ChangeNameReviewingVariable = "WEBGAME_GUILD_CHANGE_NAME_REVIEWING";

    /// <summary>S37/75 与 S37/76 审核字段组合（对应客户端 Guild.phpNotice/phpCreatePlayerLv/phpCreateMoney/phpChangeName/changeNameReviewing）。</summary>
    public sealed record GuildPhpReviewSettings(int PhpNotice, int PhpCreatePlayerLv, int PhpCreateMoney, int PhpChangeName, int ChangeNameReviewing);

    /// <summary>
    /// 读取本次下发的 PHP 审核字段：默认与客户端 Guild 构造函数默认值一致（phpNotice=1/phpCreatePlayerLv=0/phpCreateMoney=0/phpChangeName=0/changeNameReviewing=1）；
    /// 仅测试进程可通过 WEBGAME_GUILD_PHP_* 环境变量覆盖以验证客户端入口消费，非法值回退默认。
    /// </summary>
    /// <returns>审核字段设置。</returns>
    public static GuildPhpReviewSettings PhpReviewSettings() => new(
        ReadEnvInt(PhpNoticeVariable, DefaultPhpNotice, 0, 1),
        ReadEnvInt(PhpCreatePlayerLvVariable, DefaultPhpCreatePlayerLv, 0, 1000000),
        ReadEnvInt(PhpCreateMoneyVariable, DefaultPhpCreateMoney, 0, 1000000),
        ReadEnvInt(PhpChangeNameVariable, DefaultPhpChangeName, 0, 1),
        ReadEnvInt(ChangeNameReviewingVariable, DefaultChangeNameReviewing, 0, 1));

    /// <summary>读取测试进程整型环境变量覆盖；缺失/非整数/越界回退默认值。</summary>
    /// <param name="name">环境变量名。</param><param name="fallback">回退值。</param><param name="min">允许最小值。</param><param name="max">允许最大值。</param>
    /// <returns>生效值。</returns>
    private static int ReadEnvInt(string name, int fallback, int min, int max)
    {
        string? raw = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;
        return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) &&
               value >= min && value <= max ? value : fallback;
    }

    /// <summary>编码 S37/75 postPhpGuild：readInts(3) phpNotice/phpCreatePlayerLv/phpCreateMoney。</summary>
    /// <param name="writer">正文写入器。</param><param name="settings">审核字段设置。</param>
    public static void WritePhpGuild(GameByteWriter writer, GuildPhpReviewSettings settings)
    {
        writer.Int(settings.PhpNotice);
        writer.Int(settings.PhpCreatePlayerLv);
        writer.Int(settings.PhpCreateMoney);
    }

    /// <summary>编码 S37/76 postPhpGuildName：readInts(2) phpChangeName/changeNameReviewing。</summary>
    /// <param name="writer">正文写入器。</param><param name="settings">审核字段设置。</param>
    public static void WritePhpGuildName(GameByteWriter writer, GuildPhpReviewSettings settings)
    {
        writer.Int(settings.PhpChangeName);
        writer.Int(settings.ChangeNameReviewing);
    }

    /// <summary>客户端 Guild 模块（模块 72250）创建行会条件默认值：S37/66 postBuildGuildCond int[2] bgRecTime=0（无冷却）/bgNeedRch=0（无累计充值门槛）。</summary>
    public const int DefaultBuildGuildRecTime = 0;
    public const int DefaultBuildGuildNeedRch = 0;

    /// <summary>本地模拟 PHP/服务端下发 S37/66 bgRecTime 的测试进程环境变量（Unix 秒时间戳；0=无冷却，客户端 GameServer.timeDiff(bgRecTime)<=0 才允许提交创建）。</summary>
    public const string BuildGuildRecTimeVariable = "WEBGAME_GUILD_BUILD_REC_TIME";
    /// <summary>本地模拟 PHP/服务端下发 S37/66 bgNeedRch 的测试进程环境变量（累计充值门槛，单位元；0=不限制，客户端 toRMB(Recharge.realRecharge) < 值 时阻止创建）。</summary>
    public const string BuildGuildNeedRchVariable = "WEBGAME_GUILD_BUILD_NEED_RCH";

    /// <summary>S37/66 创建行会条件组合（对应客户端 Guild.bgRecTime/bgNeedRch）。</summary>
    public sealed record GuildBuildCondSettings(int BgRecTime, int BgNeedRch);

    /// <summary>
    /// 读取本次下发的创建行会条件：默认 0/0（无冷却、无累计充值门槛），对齐客户端 Guild 构造默认值；
    /// 仅测试进程可通过 WEBGAME_GUILD_BUILD_REC_TIME/WEBGAME_GUILD_BUILD_NEED_RCH 覆盖以验证客户端 GuildBuildWin.onTap 冷却与充值拦截，非法值回退默认。
    /// </summary>
    /// <returns>创建行会条件设置。</returns>
    public static GuildBuildCondSettings BuildCondSettings() => new(
        ReadEnvInt(BuildGuildRecTimeVariable, DefaultBuildGuildRecTime, 0, int.MaxValue),
        ReadEnvInt(BuildGuildNeedRchVariable, DefaultBuildGuildNeedRch, 0, 1000000));

    /// <summary>编码 S37/66 postBuildGuildCond：readInts(2) bgRecTime/bgNeedRch。</summary>
    /// <param name="writer">正文写入器。</param><param name="settings">创建行会条件设置。</param>
    public static void WriteBuildGuildCond(GameByteWriter writer, GuildBuildCondSettings settings)
    {
        writer.Int(settings.BgRecTime);
        writer.Int(settings.BgNeedRch);
    }

    /// <summary>行会篝火配置回退值（本地 GuildConfig：bonfireItem=200060/bonfireValue=5/bonfirecount=10/bonfireReward 货币5×30）。</summary>
    public const int DefaultBonfireItem = 200060;
    /// <summary>每个篝火道具增加的行会总篝火值（GuildConfig.bonfireValue=5）。</summary>
    public const int DefaultBonfireValue = 5;
    /// <summary>单次投入数量上限（GuildConfig.bonfirecount=10）。</summary>
    public const int DefaultBonfireCount = 10;
    /// <summary>每个篝火道具发放的个人行会贡献货币（GuildConfig.bonfireReward 货币5=行会贡献）。</summary>
    public const int BonfireContributionCurrency = 5;
    /// <summary>默认每单位贡献值（bonfireReward[{type:0,id:5,count:30}]）。</summary>
    public const int DefaultBonfireContribution = 30;
    /// <summary>行会篝火单次允许的最大数量（short 上限，防请求放大）。</summary>
    public const int BonfireRequestMax = short.MaxValue;

    /// <summary>行会篝火配置（GuildConfig.bonfireItem/bonfireValue/bonfirecount/bonfireReward）。</summary>
    public sealed record GuildBonfireSettings(int ItemId, int ValuePerItem, int CountLimit, RewardInfo[] Rewards, long ContributionPerItem);

    /// <summary>
    /// 读取行会篝火配置：仅消费 GuildConfig.bonfireItem/bonfireValue/bonfirecount/bonfireReward；
    /// bonfireReward 为空/非法回退货币5×30；未消费 bonfirecaution（无客户端/服务端语义证据，仅 Status 暴露原值）。
    /// </summary>
    /// <param name="config">配置。</param>
    /// <returns>行会篝火设置。</returns>
    public static GuildBonfireSettings BonfireSettings(GameConfig config)
    {
        int itemId = GuildConfigInt(config, "bonfireItem", DefaultBonfireItem);
        if (itemId <= 0) itemId = DefaultBonfireItem;
        int value = Math.Clamp(GuildConfigInt(config, "bonfireValue", DefaultBonfireValue), 0, 1_000_000);
        int countLimit = Math.Clamp(GuildConfigInt(config, "bonfirecount", DefaultBonfireCount), 1, BonfireRequestMax);
        RewardInfo[] rewards = [new RewardInfo(0, BonfireContributionCurrency, DefaultBonfireContribution)];
        try
        {
            JsonElement root = config.Table("GuildConfig");
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("bonfireReward", out JsonElement array) &&
                array.ValueKind == JsonValueKind.Array)
            {
                RewardInfo[] parsed = RewardHelper.Read(array);
                if (parsed.Length > 0 && parsed.All(row => row.Count > 0 && row.Count <= int.MaxValue &&
                        row.Type is 0 or 1 && (row.Type == 1 || row.Id > 0)))
                    rewards = parsed;
            }
        }
        catch (Exception) { }
        long perItem = rewards.Where(row => row.Type == 0 && row.Id == BonfireContributionCurrency)
            .Sum(row => row.Count);
        return new GuildBonfireSettings(itemId, value, countLimit, rewards, perItem);
    }

    /// <summary>编码 S37/30 与 S37/1 postUpdateFire：int[2] fireLvl/fireVal。</summary>
    /// <param name="writer">正文写入器。</param><param name="fireLvl">行会篝火等级。</param><param name="fireVal">行会总篝火值。</param>
    public static void WriteGuildFire(GameByteWriter writer, int fireLvl, int fireVal)
    {
        writer.Int(fireLvl);
        writer.Int(fireVal);
    }

    /// <summary>行会领地副本默认编号（GuildConfig.fbId=110001；InstanceConfig[110001] 行会领地 type=2 scenes=[110001]）。</summary>
    public const int DefaultManorFbId = 110001;
    /// <summary>C37/58 sendIntoManor(mode)：0=进入己方行会领地（返回己方领地），1=进入敌对行会领地（行会敌对任务）。</summary>
    public const int ManorModeOwn = 0;
    /// <summary>C37/58 进入敌对行会领地模式（GuildTaskNpcWin state0 敌对任务 sendIntoManor(1)）。</summary>
    public const int ManorModeEnemy = 1;

    /// <summary>读取行会领地副本编号（GuildConfig.fbId，缺失/非法回退 110001）。</summary>
    /// <param name="config">配置。</param>
    /// <returns>副本编号。</returns>
    public static int ManorFbId(GameConfig config)
    {
        int fbId = GuildConfigInt(config, "fbId", DefaultManorFbId);
        return fbId > 0 ? fbId : DefaultManorFbId;
    }

    /// <summary>读取行会领地场景编号：InstanceConfig[fbId].scenes[0]（本地 110001 仅 scenes=[110001]）。</summary>
    /// <param name="config">配置。</param><param name="fbId">行会领地副本编号。</param>
    /// <returns>场景编号；配置缺失回退副本编号。</returns>
    public static int ManorSceneId(GameConfig config, int fbId)
    {
        try
        {
            JsonElement instance = config.Table("InstanceConfig");
            if (instance.ValueKind == JsonValueKind.Object &&
                instance.TryGetProperty(fbId.ToString(CultureInfo.InvariantCulture), out JsonElement row) &&
                row.ValueKind == JsonValueKind.Object && row.TryGetProperty("scenes", out JsonElement scenes) &&
                scenes.ValueKind == JsonValueKind.Array)
                foreach (JsonElement scene in scenes.EnumerateArray())
                    if (scene.TryGetInt32(out int sceneId) && sceneId > 0)
                        return sceneId;
        }
        catch (Exception) { }
        return fbId;
    }

    /// <summary>编码 S37/58 postGuildName：先 string 行会名，再 double 行会编号（客户端按 curFbGuildName/curFbGuildId 顺序读取）。</summary>
    /// <param name="writer">正文写入器。</param><param name="name">领地归属行会名。</param><param name="guildId">领地归属行会编号。</param>
    public static void WriteGuildFbName(GameByteWriter writer, string name, long guildId)
    {
        writer.String(name ?? "");
        writer.Double(guildId);
    }

    /// <summary>
    /// 编码 S37/56 postAllGuildName：int[3]{i,o,n} + n×(double guildId + string name)。
    /// 客户端 i==1 时清空 guildNameMap，读 n 对写入 guildNameMap，i==o 时调用 updateRolesGuildName 刷新场景角色行会名并返回 true；本服单包 i=o=1。
    /// </summary>
    /// <param name="writer">正文写入器。</param><param name="guilds">行会编号与名称列表。</param>
    public static void WriteGuildAllNames(GameByteWriter writer, IReadOnlyList<(long GuildId, string Name)> guilds)
    {
        writer.Int(1);
        writer.Int(1);
        writer.Int(guilds.Count);
        foreach ((long guildId, string name) in guilds)
        {
            writer.Double(guildId);
            writer.String(name ?? "");
        }
    }

    /// <summary>行会任务扫荡默认开放开服日（GuildConfig.sweepDay=8；客户端 GuildActTaskItem 以 sweepDay &lt;= openDayAddOne 判断扫荡按钮）。</summary>
    public const int DefaultManorSweepDay = 8;

    /// <summary>读取行会任务扫荡开放开服日（GuildConfig.sweepDay，缺失/非法回退 8）。</summary>
    /// <param name="config">配置。</param>
    /// <returns>开放所需个人开服日（一基）。</returns>
    public static int ManorSweepDay(GameConfig config) =>
        Math.Clamp(GuildConfigInt(config, "sweepDay", DefaultManorSweepDay), 0, 100000);

    /// <summary>读取行会领地场景静态 NPC 配置编号（ScenesAreaConfig[sceneId].npc[].npcId，本地 6 个 70115-70120）。</summary>
    /// <param name="config">配置。</param>
    /// <returns>NPC 配置编号升序列表；场景或字段缺失时返回空数组。</returns>
    public static int[] ManorNpcs(GameConfig config)
    {
        try
        {
            int fbId = ManorFbId(config);
            SceneInfo scene = config.GetMap(fbId, ManorSceneId(config, fbId));
            if (scene.Area.ValueKind == JsonValueKind.Object &&
                scene.Area.TryGetProperty("npc", out JsonElement npcs) && npcs.ValueKind == JsonValueKind.Array)
                return npcs.EnumerateArray().Select(item => Int(item, "npcId", 0))
                    .Where(id => id > 0).Distinct().OrderBy(id => id).ToArray();
        }
        catch (Exception) { }
        return [];
    }

    /// <summary>行会管理记录（C37/22/S37/22）每行会内存保留上限（客户端 GuildManagePanel 最多展示最近事件）。</summary>
    public const int ManageHistoryLimit = 50;

    /// <summary>校验行会改名名称：非空、1..6 字符，禁止空白/控制字符、客户端 filterStr 字符与系统 emoji 码点（对齐主包 RoleMgr.checkName 与 GuildConfig.guildNameRule）。</summary>
    /// <param name="name">待校验名称。</param>
    /// <param name="error">失败时的提示文本；成功为空串。</param>
    /// <returns>名称规范时为真。</returns>
    public static bool ValidateName(string? name, out string error)
    {
        error = "";
        if (string.IsNullOrEmpty(name))
        {
            error = "请输入行会名字。";
            return false;
        }
        if (name.Length > NameMaxLength)
        {
            error = $"行会名称不能超过 {NameMaxLength} 个字。";
            return false;
        }
        foreach (char value in name)
        {
            if (char.IsWhiteSpace(value) || char.IsControl(value) ||
                value is '<' or '>' or '&' or '|' or '\'' or '"' or '\\' or ':' or '$')
            {
                error = "行会名称包含无效字符。";
                return false;
            }
        }
        if (TextHasSystemEmoji(name))
        {
            error = "行会名称包含无效字符。";
            return false;
        }
        return true;
    }

    /// <summary>对齐客户端 textHasSystemEmoji：按码点（代理对合并）检测系统保留/emoji 字符。</summary>
    /// <param name="text">待检测文本。</param>
    /// <returns>包含保留 emoji 码点时返回真。</returns>
    private static bool TextHasSystemEmoji(string text)
    {
        for (int index = 0; index < text.Length;)
        {
            int code = text[index];
            if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                code = char.ConvertToUtf32(text[index], text[index + 1]);
                index += 2;
            }
            else
                index++;
            if (IsSystemEmojiLikeCodePoint(code))
                return true;
        }
        return false;
    }

    /// <summary>逐项复刻客户端模块 814972 的 isSystemEmojiLikeCodePoint 码点范围。</summary>
    /// <param name="t">Unicode 码点。</param>
    /// <returns>命中客户端系统 emoji 范围时为真。</returns>
    private static bool IsSystemEmojiLikeCodePoint(int t) =>
        t is >= 126976 and <= 131071 or >= 9728 and <= 10175 or 8205 or 8419 or >= 65024 and <= 65039 or 8252 or
        8265 or 8505 or 10548 or 10549 or >= 8596 and <= 8601 or >= 8617 and <= 8618 or >= 8986 and <= 8987 or
        9000 or 9167 or >= 9193 and <= 9203 or >= 9208 and <= 9210 or 9410 or 9654 or 9664 or >= 9642 and <= 9643 or
        >= 9723 and <= 9726 or >= 11013 and <= 11015 or 11035 or 11036 or 11088 or 11093 or 12336 or 12349 or
        12951 or 12953;

    /// <summary>读取行会改名消耗（GuildConfig.guildNameCost，当前为道具 270009 行会改名卡 ×1）。</summary>
    /// <param name="config">配置。</param>
    /// <param name="costs">解析后的成本列表。</param>
    /// <returns>配置合法时返回真。</returns>
    public static bool TryNameCost(GameConfig config, out RewardInfo[] costs)
    {
        costs = [];
        try
        {
            JsonElement root = config.Table("GuildConfig");
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("guildNameCost", out JsonElement cost) ||
                cost.ValueKind != JsonValueKind.Object)
                return false;
            int type = Int(cost, "type", -1);
            int id = Int(cost, "id", 0);
            long count = cost.TryGetProperty("count", out JsonElement countValue) &&
                countValue.ValueKind == JsonValueKind.Number && countValue.TryGetInt64(out long parsed) ? parsed : 0;
            if (type is not (0 or 1) || id <= 0 || count <= 0)
                return false;
            costs = [new RewardInfo(type, id, count)];
            return true;
        }
        catch (Exception)
        {
            costs = [];
            return false;
        }
    }

    /// <summary>读取 GuildConfig 字符串字段，缺失或非字符串时返回回退值。</summary>
    /// <param name="config">配置。</param>
    /// <param name="name">字段名。</param>
    /// <param name="fallback">回退值。</param>
    /// <returns>配置字符串。</returns>
    public static string GuildConfigString(GameConfig config, string name, string fallback)
    {
        try
        {
            JsonElement root = config.Table("GuildConfig");
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out JsonElement value) &&
                value.ValueKind == JsonValueKind.String)
                return value.GetString() ?? fallback;
        }
        catch (Exception) { }
        return fallback;
    }

    /// <summary>编码 S37/57 postUpdateGuildName：double guildId + string name。</summary>
    /// <param name="writer">正文写入器。</param>
    /// <param name="guildId">行会编号。</param>
    /// <param name="name">新行会名称。</param>
    public static void WriteGuildNameUpdate(GameByteWriter writer, long guildId, string name)
    {
        writer.Double(guildId);
        writer.String(name);
    }

    /// <summary>读取行会职位名额（GuildConfig.posCounts[hallLevel-1]，每级按 BANGZHU-office 下标：副帮主/长老/护法/堂主/精英）。</summary>
    /// <param name="config">配置。</param>
    /// <returns>每级一行名额数组；缺失或格式异常时返回空数组。</returns>
    public static int[][] PosCounts(GameConfig config)
    {
        try
        {
            JsonElement root = config.Table("GuildConfig");
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("posCounts", out JsonElement rows) &&
                rows.ValueKind == JsonValueKind.Array)
                return rows.EnumerateArray()
                    .Select(row => row.ValueKind == JsonValueKind.Array
                        ? row.EnumerateArray().Select(value => value.TryGetInt32(out int number) ? number : 0).ToArray()
                        : [])
                    .ToArray();
        }
        catch (Exception) { }
        return [];
    }

    /// <summary>读取 GuildConfig 字符串数组字段。</summary>
    /// <param name="config">配置。</param><param name="name">字段名。</param>
    /// <returns>字符串数组。</returns>
    public static string[] GuildConfigStrings(GameConfig config, string name)
    {
        try
        {
            JsonElement root = config.Table("GuildConfig");
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out JsonElement array) &&
                array.ValueKind == JsonValueKind.Array)
                return array.EnumerateArray().Select(value => value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "").ToArray();
        }
        catch (Exception) { }
        return [];
    }

    /// <summary>读取入会申请默认等级门槛（GuildConfig.applyLvArr[0]，缺失回退 60）。</summary>
    /// <param name="config">配置。</param>
    /// <returns>等级门槛。</returns>
    public static int DefaultApplyLimit(GameConfig config)
    {
        int[] values = GuildConfigInts(config, "applyLvArr");
        return values.Length > 0 && values[0] > 0 ? values[0] : 60;
    }

    /// <summary>读取 C37/28 入会申请设置允许的等级门槛集合（GuildConfig.applyLvArr 正整数项；配置缺失回退默认门槛）。</summary>
    /// <param name="config">配置。</param>
    /// <returns>去重升序后的合法等级门槛；始终非空。</returns>
    public static int[] ApplyLimitValues(GameConfig config)
    {
        int[] values = GuildConfigInts(config, "applyLvArr").Where(value => value > 0).Distinct().Order().ToArray();
        return values.Length > 0 ? values : [DefaultApplyLimit(config)];
    }

    /// <summary>读取行会等级对应成员上限（GuildConfig.maxMember[guildLv-1]）。</summary>
    /// <param name="config">配置。</param><param name="hallLevel">管理大厅等级 1..6。</param>
    /// <returns>成员上限。</returns>
    public static int MaxMember(GameConfig config, int hallLevel)
    {
        int[] values = GuildConfigInts(config, "maxMember");
        if (values.Length == 0) return 120;
        return values[Math.Clamp(hallLevel - 1, 0, values.Length - 1)];
    }

    /// <summary>读取创建档位：初始管理大厅等级、初始行会资金、VIP 要求。</summary>
    /// <param name="config">配置。</param><param name="selectLevel">客户端发送的创建档位 1/2。</param>
    /// <returns>存在时为真。</returns>
    public static bool TryCreateRow(GameConfig config, int selectLevel, out int hallLevel, out int award, out int vipLv)
    {
        hallLevel = 0; award = 0; vipLv = 0;
        if (!TryRow(config, "GuildCreateConfig", selectLevel.ToString(), out JsonElement row))
            return false;
        hallLevel = Int(row, "level", selectLevel);
        award = Int(row, "award", 0);
        vipLv = Int(row, "vipLv", 0);
        return hallLevel is >= 1 and <= 6;
    }

    /// <summary>读取建筑升级所需资金（GuildLevelConfig[building][nextLevel].upFund）。</summary>
    /// <param name="config">配置。</param><param name="building">建筑索引 1..4。</param><param name="nextLevel">目标等级。</param>
    /// <returns>所需资金；配置缺失返回 -1。</returns>
    public static int BuildingUpFund(GameConfig config, int building, int nextLevel)
    {
        if (!TryRow(config, "GuildLevelConfig", building.ToString(), out JsonElement levels))
            return -1;
        if (!levels.TryGetProperty(nextLevel.ToString(), out JsonElement row) || row.ValueKind != JsonValueKind.Object)
            return -1;
        return Int(row, "upFund", -1);
    }

    /// <summary>读取建筑最高等级。</summary>
    /// <param name="config">配置。</param><param name="building">建筑索引 1..4。</param>
    /// <returns>最高等级；缺失返回 1。</returns>
    public static int BuildingMaxLevel(GameConfig config, int building)
    {
        if (!TryRow(config, "GuildLevelConfig", building.ToString(), out JsonElement levels))
            return 1;
        int max = 1;
        foreach (JsonProperty property in levels.EnumerateObject())
            if (property.Value.ValueKind == JsonValueKind.Object)
                max = Math.Max(max, Int(property.Value, "level", 1));
        return max;
    }

    /// <summary>读取练功房等级对应的行会技能等级上限（commonSkillLevels[studyLevel-1]）。</summary>
    /// <param name="config">配置。</param><param name="studyLevel">练功房等级 1..5。</param>
    /// <returns>等级上限。</returns>
    public static int CommonSkillCap(GameConfig config, int studyLevel)
    {
        int[] values = GuildConfigInts(config, "commonSkillLevels");
        if (values.Length == 0) return 50;
        return values[Math.Clamp(studyLevel - 1, 0, values.Length - 1)];
    }

    /// <summary>读取技能指定等级配置：贡献门槛与货币消耗。</summary>
    /// <param name="config">配置。</param><param name="index">技能索引 1..3。</param><param name="level">目标等级。</param>
    /// <param name="contribute">贡献门槛。</param><param name="costType">消耗类型（0 货币）。</param>
    /// <param name="costId">消耗编号。</param><param name="costCount">消耗数量。</param>
    /// <returns>配置存在时为真。</returns>
    public static bool TrySkillRow(GameConfig config, int index, int level, out int contribute,
        out int costType, out int costId, out int costCount)
    {
        contribute = 0; costType = 0; costId = 0; costCount = 0;
        if (index is < 1 or > 3 || level < 1) return false;
        if (!TryRow(config, "GuildCommonSkillConfig", index.ToString(), out JsonElement levels)) return false;
        if (!levels.TryGetProperty(level.ToString(), out JsonElement row) || row.ValueKind != JsonValueKind.Object) return false;
        contribute = Int(row, "contribute", 0);
        if (row.TryGetProperty("costItem", out JsonElement cost) && cost.ValueKind == JsonValueKind.Object)
        {
            costType = Int(cost, "type", 0);
            costId = Int(cost, "id", 0);
            costCount = Int(cost, "count", 0);
        }
        return true;
    }

    /// <summary>行会捐献每日业务日 Counter 键（yyyyMMdd，UTC+8）。</summary>
    public const string DonateDayCounter = "guild-donate:day";

    /// <summary>行会累计捐献次数 Counter 键（S37/31 donateNum）。</summary>
    public const string DonateNumCounter = "guild-donate:num";

    /// <summary>指定捐献档位今日已捐次数 Counter 键。</summary>
    /// <param name="index">GuildDonateConfig 索引。</param>
    /// <returns>Counter 键名。</returns>
    public static string DonateUsedKey(int index) => "guild-donate:used:" + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>当前行会业务日（yyyyMMdd，UTC+8；与 ImperiumBattlePassHelper.Now 测试时间覆盖一致）。</summary>
    /// <returns>业务日整数。</returns>
    public static int TodayDonateDay() => int.Parse(ImperiumBattlePassHelper.Now()
        .ToOffset(TimeSpan.FromHours(8)).ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>读取 GuildDonateConfig 中存在的捐献档位索引并升序返回。</summary>
    /// <param name="config">配置。</param>
    /// <returns>档位索引数组。</returns>
    public static int[] DonateIndexes(GameConfig config)
    {
        try
        {
            JsonElement table = config.Table("GuildDonateConfig");
            if (table.ValueKind != JsonValueKind.Object)
                return [];
            List<int> ids = [];
            foreach (JsonProperty property in table.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.Object &&
                    int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0)
                    ids.Add(id);
            ids.Sort();
            return [.. ids];
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>读取角色指定档位今日已捐献次数；业务日变化时按 0 计。</summary>
    /// <param name="role">角色存档事实。</param>
    /// <param name="index">GuildDonateConfig 索引。</param>
    /// <returns>今日已捐次数。</returns>
    public static int TodayDonateUsed(RoleInfo role, int index)
    {
        int today = TodayDonateDay();
        return role.Game.Counters.TryGetValue(DonateDayCounter, out int day) && day == today
            ? Math.Max(0, role.Game.Counters.GetValueOrDefault(DonateUsedKey(index)))
            : 0;
    }

    /// <summary>读取角色累计捐献次数（S37/31 donateNum）。</summary>
    /// <param name="role">角色存档事实。</param>
    /// <returns>累计次数。</returns>
    public static int DonateNum(RoleInfo role) =>
        Math.Max(0, role.Game.Counters.GetValueOrDefault(DonateNumCounter));

    /// <summary>行会累计捐献奖励已领取位图 Counter 键（bit1..4 对应 GuildDonRewardConfig 1..4 档，永久保留）。</summary>
    public const string DonateRewardCounter = "guild-donate:reward";

    /// <summary>累计捐献奖励档位位图比特（客户端 bitIsOne(mask, index)）。</summary>
    /// <param name="index">GuildDonRewardConfig 索引 1..4。</param>
    /// <returns>位值 1&lt;&lt;index。</returns>
    public static int DonateRewardBit(int index) => 1 << index;

    /// <summary>读取角色累计捐献奖励已领取位图（S37/32）。</summary>
    /// <param name="role">角色存档事实。</param>
    /// <returns>位图（bit1..4）。</returns>
    public static int DonateRewardMask(RoleInfo role) => Math.Max(0, role.Game.Counters.GetValueOrDefault(DonateRewardCounter));

    /// <summary>读取 GuildDonRewardConfig 中存在的累计捐献奖励档位索引并升序返回。</summary>
    /// <param name="config">配置。</param>
    /// <returns>档位索引数组。</returns>
    public static int[] DonateRewardIndexes(GameConfig config)
    {
        try
        {
            JsonElement table = config.Table("GuildDonRewardConfig");
            if (table.ValueKind != JsonValueKind.Object)
                return [];
            List<int> ids = [];
            foreach (JsonProperty property in table.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.Object &&
                    int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0)
                    ids.Add(id);
            ids.Sort();
            return [.. ids];
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>读取 GuildDonRewardConfig 指定档位：累计捐献次数门槛与奖励。</summary>
    /// <param name="config">配置。</param>
    /// <param name="index">档位索引（1..4）。</param>
    /// <param name="value">累计捐献次数门槛（donateNum）。</param>
    /// <param name="reward">奖励项（当前为 type0 货币5 行会贡献）。</param>
    /// <returns>配置存在且有效时为真。</returns>
    public static bool TryDonateRewardRow(GameConfig config, int index, out int value, out RewardInfo[] reward)
    {
        value = 0;
        reward = [];
        if (index <= 0 || !TryRow(config, "GuildDonRewardConfig", index.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            return false;
        value = Int(row, "value", 0);
        if (!row.TryGetProperty("reward", out JsonElement rewards) || rewards.ValueKind != JsonValueKind.Array)
            return false;
        reward = RewardHelper.Read(rewards);
        return value > 0 && reward.Length > 0 && reward.All(item => item.Count > 0);
    }

    /// <summary>编码 S37/32 累计捐献奖励已领取位图（int mask）。</summary>
    /// <param name="writer">正文写入器。</param>
    /// <param name="role">角色存档事实。</param>
    public static void WriteDonateRewardMask(GameByteWriter writer, RoleInfo role) => writer.Int(DonateRewardMask(role));

    /// <summary>读取 GuildDonateConfig 指定档位：消耗资源、每日次数、贡献与行会资金奖励。</summary>
    /// <param name="config">配置。</param>
    /// <param name="index">档位索引（1/2）。</param>
    /// <param name="donateItems">消耗的货币/物品数组。</param>
    /// <param name="dayCount">每日可捐献次数。</param>
    /// <param name="awardContri">贡献奖励（货币 5，同时写入成员贡献）。</param>
    /// <param name="awardFund">行会资金奖励。</param>
    /// <param name="donateType">配置 type 字段（当前均为 0）。</param>
    /// <returns>配置存在且有效时为真。</returns>
    public static bool TryDonateRow(GameConfig config, int index, out RewardInfo[] donateItems, out int dayCount,
        out RewardInfo[] awardContri, out int awardFund, out int donateType)
    {
        donateItems = [];
        awardContri = [];
        dayCount = 0;
        awardFund = 0;
        donateType = 0;
        if (index <= 0 ||
            !TryRow(config, "GuildDonateConfig", index.ToString(CultureInfo.InvariantCulture), out JsonElement row))
            return false;
        if (!row.TryGetProperty("donateItem", out JsonElement items) || items.ValueKind != JsonValueKind.Array)
            return false;
        donateItems = RewardHelper.Read(items);
        if (donateItems.Length == 0 || donateItems.Any(item => item.Count <= 0))
            return false;
        if (row.TryGetProperty("awardContri", out JsonElement contri) && contri.ValueKind == JsonValueKind.Array)
            awardContri = RewardHelper.Read(contri);
        dayCount = Int(row, "dayCount", 0);
        awardFund = Int(row, "awardFund", 0);
        donateType = Int(row, "type", 0);
        return dayCount > 0 && awardFund >= 0;
    }

    /// <summary>编码 S37/59 行会捐献次数：int count + count×(int index, int usedToday)。</summary>
    /// <param name="writer">正文写入器。</param>
    /// <param name="role">角色存档事实。</param>
    /// <param name="config">配置。</param>
    public static void WriteDonateUsed(GameByteWriter writer, RoleInfo role, GameConfig config)
    {
        int[] indexes = DonateIndexes(config);
        writer.Int(indexes.Length);
        foreach (int index in indexes)
        {
            writer.Int(index);
            writer.Int(TodayDonateUsed(role, index));
        }
    }

    /// <summary>编码 S37/1 行会信息完整包（hasGuild 字节 + 客户端 postGuildInfo 全部字段）。</summary>
    /// <param name="writer">正文写入器。</param><param name="snapshot">角色行会投影；空表示未加入行会。</param>
    public static void WriteGuildInfo(GameByteWriter writer, GuildActorSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            writer.Byte(0);
            return;
        }
        GuildPublicState.GuildRecord guild = snapshot.Guild;
        GuildPublicState.GuildMember? president = snapshot.Members.FirstOrDefault(value =>
            value.ActorId == guild.PresidentActorId) ?? snapshot.Members.FirstOrDefault();
        writer.Byte(1);
        writer.Double(guild.GuildId);
        writer.String(guild.Name);
        writer.Byte(4);
        writer.Byte((byte)Math.Clamp(guild.HallLevel, 0, 255));
        writer.Byte((byte)Math.Clamp(guild.StudyLevel, 0, 255));
        writer.Byte((byte)Math.Clamp(guild.ShopLevel, 0, 255));
        writer.Byte((byte)Math.Clamp(guild.CommentLevel, 0, 255));
        writer.Int(guild.Money);
        writer.String(guild.Notice ?? "");
        // doAddGuildLimit: unsignedByte isAuto + int attrLimit
        writer.Byte((byte)Math.Clamp(guild.IsAuto, 0, 255));
        writer.Int(guild.AttrLimit);
        // postUpdateFire: int[2] fireLvl, fireVal（r180 起读公共行会记录，不再固定 0/0）
        writer.Int(guild.FireLvl);
        writer.Int(guild.FireVal);
        writer.Int(guild.ChangeNameNum);
        writer.Byte((byte)Math.Clamp(guild.FlagState, 0, 255));
        writer.Int(guild.FlagIndex);
        writer.Int(guild.ColorIndex);
        writer.Int(guild.LogoIndex);
        writer.String(president?.Name ?? "");
        // SubRole.parser: byte job, byte sex, int[3] cloth/sword/wing, int wingValid(0=>-1),
        // int[4] pos1/pos2/pos3/deCirShowID, byte thirteenEquipLv
        writer.Byte((byte)Math.Clamp(president?.Job ?? 1, 0, 255));
        writer.Byte((byte)Math.Clamp(president?.Sex ?? 0, 0, 255));
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Byte(0);
    }

    /// <summary>编码 S37/2 行会成员列表（GuildMemberInfo 全部字段）：downTime 在线 0、离线为最后离线 Unix 秒时间戳（客户端弹劾按 turnMs(downTime) 计算离线时长）。</summary>
    /// <param name="writer">正文写入器。</param><param name="snapshot">行会投影。</param>
    /// <param name="isOnline">在线判定（downTime=0 在线；离线取成员记录的最后离线 Unix 秒，历史旧值回退 nowUnix）。</param>
    /// <param name="nowUnix">当前 Unix 秒（历史旧值兜底）。</param>
    public static void WriteMembers(GameByteWriter writer, GuildActorSnapshot? snapshot, Func<long, bool> isOnline, int nowUnix)
    {
        GuildPublicState.GuildMember[] members = snapshot?.Members ?? [];
        writer.Int(members.Length);
        foreach (GuildPublicState.GuildMember member in members)
        {
            writer.Double(member.ActorId);
            writer.String(member.Name ?? "");
            writer.Double(member.Power);
            writer.Int(member.Office);
            writer.Int(member.Job);
            writer.Int(member.Sex);
            writer.Int(member.VipLevel);
            writer.Int(member.MonthCard);
            writer.Int(member.Contribution);
            writer.Int(member.CurContribution);
            writer.Int(member.SevenContribution);
            int downTime = isOnline(member.ActorId) ? 0 :
                member.DownTime >= GuildPublicState.OfflineTimestampMin ? member.DownTime :
                Math.Max(GuildPublicState.OfflineTimestampMin, nowUnix);
            writer.Int(downTime);
            writer.Int(member.Lv);
            writer.Int(member.ZsLevel);
            writer.Int(member.LocationFbId);
            writer.Int(member.JobInherit);
            writer.Int(member.AscensionLv);
        }
    }

    /// <summary>编码 S37/3 行会列表（GuildListInfo 全部字段 + isSearch 字节）。</summary>
    /// <param name="writer">正文写入器。</param><param name="rows">行会摘要。</param><param name="isSearch">是否搜索结果。</param>
    public static void WriteGuildList(GameByteWriter writer, GuildListSnapshot[] rows, bool isSearch)
    {
        writer.Int(rows.Length);
        foreach (GuildListSnapshot row in rows)
        {
            GuildPublicState.GuildRecord guild = row.Guild;
            writer.Double(guild.GuildId);
            writer.Byte((byte)Math.Clamp(guild.HallLevel, 0, 255));
            writer.Byte((byte)Math.Clamp(guild.CommentLevel, 0, 255));
            writer.Int(row.MemberCount);
            writer.String(guild.Name);
            writer.String(row.President?.Name ?? "");
            writer.Int(guild.AttrLimit);
            writer.Int(guild.IsAuto);
            writer.Int(guild.FlagIndex);
            writer.Int(guild.ColorIndex);
            writer.Int(guild.LogoIndex);
            writer.Int(guild.CreateTime);
            writer.Int(0);
            writer.Int(1);
            writer.Int(row.President?.Job ?? 1);
            writer.Int(0);
        }
        writer.Byte((byte)(isSearch ? 1 : 0));
    }

    /// <summary>编码 S37/7 入会申请列表。</summary>
    /// <param name="writer">正文写入器。</param><param name="snapshot">行会投影。</param>
    public static void WriteApplyInfos(GameByteWriter writer, GuildActorSnapshot? snapshot)
    {
        GuildPublicState.GuildApply[] applies = snapshot?.Applies ?? [];
        writer.Int(applies.Length);
        foreach (GuildPublicState.GuildApply apply in applies)
        {
            writer.Double(apply.ActorId);
            writer.Double(apply.Attack);
            writer.Int(apply.VipLevel);
            writer.Int(apply.Job);
            writer.Int(apply.Sex);
            writer.String(apply.Name ?? "");
        }
    }

    /// <summary>编码 S37/15 行会技能信息（3 条技能等级 + 空属性段）。</summary>
    /// <param name="writer">正文写入器。</param><param name="snapshot">行会投影。</param>
    public static void WriteSkillInfo(GameByteWriter writer, GuildActorSnapshot? snapshot)
    {
        writer.Int(3);
        for (int index = 1; index <= 3; index++)
            writer.Int(snapshot?.Skills.FirstOrDefault(value => value.Index == index)?.Level ?? 0);
        writer.Byte(0);
    }

    /// <summary>编码 S37/25 我的行会信息（myCon/myTotalCon/myOffice）。</summary>
    /// <param name="writer">正文写入器。</param><param name="snapshot">行会投影。</param>
    public static void WriteMyGuildInfo(GameByteWriter writer, GuildActorSnapshot? snapshot)
    {
        int contribution = snapshot?.Self.Contribution ?? 0;
        writer.Int(contribution);
        writer.Int(contribution);
        writer.Int(snapshot?.Self.Office ?? 0);
    }

    /// <summary>
    /// 编码 S37/26/S37/27 的 ChatMessageInfo.Guild（客户端主包模块 627537 setGuildInfo）：
    /// guildType(1=chat) + time(int) + uid(int) + content(string)；guildType==chat 时继续 office(unsignedByte) +
    /// setSame{id double,name string,guildId double,guildName string,job short,sex byte,vip byte,zsLevel byte,
    /// lv int,power double,headPos short,pre string,city string,sameGuildCanLike byte} + ascensionLv(int) +
    /// servName(string) + 5×int{titleId,realmId,headFrameId,bgFrameId,pfVip}。所有身份字段取自公共成员表快照。
    /// </summary>
    /// <param name="writer">正文写入器。</param>
    /// <param name="message">已生成的行会消息。</param>
    /// <param name="serverName">本地区服名。</param>
    public static void WriteGuildChatMessage(GameByteWriter writer, GuildChatMessage message, string serverName)
    {
        // GuildChatType.chat = 1；0 为系统、3 为行会仓库提示（本地未接入行会仓库）。
        writer.Byte(1);
        writer.Int(message.Time);
        writer.Int(message.Uid);
        writer.String(message.Content ?? "");
        writer.Byte((byte)Math.Clamp(message.Office, 0, 255));
        // setSame
        writer.Double(message.ActorId);
        writer.String(message.Name ?? "");
        writer.Double(message.GuildId);
        writer.String(message.GuildName ?? "");
        writer.Short(checked((short)Math.Clamp(message.Job, 0, short.MaxValue)));
        writer.Byte((byte)Math.Clamp(message.Sex, 0, 255));
        writer.Byte((byte)Math.Clamp(message.VipLevel, 0, 255));
        writer.Byte((byte)Math.Clamp(message.ZsLevel, 0, 255));
        writer.Int(message.Level);
        writer.Double(message.Power);
        writer.Short(0);
        writer.String("");
        writer.String("");
        writer.Byte(0);
        // ascensionLv + servName + title/realm/headFrame/bgFrame/pfVip
        writer.Int(message.AscensionLv);
        writer.String(serverName ?? "");
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
        writer.Int(0);
    }

    /// <summary>
    /// 编码 S37/22 行会管理记录：int count + count×记录（与客户端主包模块 72250 Guild.postManageList/parserManage 一致）：
    /// 每条为 int time(Unix 秒) + int type + readInts(3){s,a,r} + string name + string extra；
    /// 客户端 parserManage 按 type 生成展示文案并 unshift 到 records，因此服务端按旧→新顺序下发。
    /// </summary>
    /// <param name="writer">正文写入器。</param>
    /// <param name="records">管理记录（旧→新）。</param>
    public static void WriteManageRecords(GameByteWriter writer, GuildManageRecord[] records)
    {
        writer.Int(records.Length);
        foreach (GuildManageRecord record in records)
        {
            writer.Int(record.Time);
            writer.Int(record.Type);
            writer.Int(record.S);
            writer.Int(record.A);
            writer.Int(record.R);
            writer.String(record.Name ?? "");
            writer.String(record.Extra ?? "");
        }
    }

    /// <summary>只读诊断：配置字段、协议覆盖、客户端契约与未实现项。</summary>
    /// <param name="config">配置。</param>
    /// <returns>可序列化诊断对象。</returns>
    public static object Status(GameConfig config)
    {
        JsonElement guildConfig = config.Table("GuildConfig");
        JsonElement createConfig = config.Table("GuildCreateConfig");
        JsonElement levelConfig = config.Table("GuildLevelConfig");
        JsonElement skillConfig = config.Table("GuildCommonSkillConfig");
        TryNameCost(config, out RewardInfo[] nameCosts);
        string nameRule = GuildConfigString(config, "guildNameRule", "");
        string nameReviewRule = GuildConfigString(config, "guildNameReviewRule", "");
        GuildPhpReviewSettings phpSettings = PhpReviewSettings();
        GuildBuildCondSettings buildCondSettings = BuildCondSettings();
        GuildBonfireSettings bonfire = BonfireSettings(config);
        int manorSweepDay = ManorSweepDay(config);
        int[] manorNpcs = ManorNpcs(config);
        return new
        {
            implemented = true,
            systemId = 37,
            packageId = "PackageID.Guild",
            protocols = new
            {
                c2s = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 14, 15, 16, 17, 19, 21, 22, 25, 26, 27, 28, 30, 31, 32, 58, 60, 62, 63, 64, 65, 66, 69, 70 },
                s2c = new[] { 1, 2, 3, 4, 6, 7, 8, 9, 12, 13, 14, 15, 16, 17, 19, 20, 22, 25, 26, 27, 28, 30, 31, 32, 56, 57, 58, 59, 60, 61, 62, 66, 69, 70, 73, 74, 75, 76 },
                warehouseC2s = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 },
                warehouseS2c = new[] { 1, 2, 3, 4, 5, 6, 7, 11 },
                warehouseNotRegisteredC2s = Array.Empty<int>()
            },
            config = new
            {
                phpReview = new
                {
                    phpNotice = phpSettings.PhpNotice,
                    phpCreatePlayerLv = phpSettings.PhpCreatePlayerLv,
                    phpCreateMoney = phpSettings.PhpCreateMoney,
                    phpChangeName = phpSettings.PhpChangeName,
                    changeNameReviewing = phpSettings.ChangeNameReviewing,
                    defaults = new
                    {
                        phpNotice = DefaultPhpNotice,
                        phpCreatePlayerLv = DefaultPhpCreatePlayerLv,
                        phpCreateMoney = DefaultPhpCreateMoney,
                        phpChangeName = DefaultPhpChangeName,
                        changeNameReviewing = DefaultChangeNameReviewing
                    },
                    environmentVariables = new[]
                    {
                        PhpNoticeVariable, PhpCreatePlayerLvVariable, PhpCreateMoneyVariable,
                        PhpChangeNameVariable, ChangeNameReviewingVariable
                    },
                    pushTrigger = "C37/1 响应后主动下发 S37/75 与 S37/76（含无行会登录，供创建行会入口、公告入口与改名入口消费）",
                    auditBackend = "本地未接入外部 PHP 敏感词/审核后台（SDK.checkUnion 无 window.checkUnion 回调）；默认 phpChangeName=0 不改名审核直接走 C37/31，phpNotice=1 公告可修改，phpCreatePlayerLv/Money=0 不设创建门槛（不伪造充值累计）"
                },
                applyLimit = new
                {
                    pushTrigger = "C37/28 修改后回 S37/28(byte isAuto + int attrLimit) 并向同会在线成员广播；S37/1 postGuildInfo 的 doAddGuildLimit(isAuto/attrLimit) 与 S37/3 行会列表 isAuto/attrLimit 字段同源",
                    c2s = "C37/28：Guild.sendAddGuildLimit(t,e) 写 getBytes(28).writeByte(isAuto).writeInt(attrLimit)（5 字节）；客户端 GuildApplyListWin 点击自动同意复选框或等级下拉项触发 onBtnClick → sendAddGuildLimit(checkbox?1:0, GuildConfig.applyLvArr[selectedIndex])",
                    s2c = "S37/28：doAddGuildLimit 读 unsignedByte isAuto + int attrLimit；客户端 GuildApplyListWin.open 以 checkBoxs.selected=1==isAuto、dropDown.selectedIndex=attrLimit 匹配 applyLvArr 项（60/70/80/90 级以上）初始化，Guild 列表/S37/1 同一字段",
                    allowedLimits = ApplyLimitValues(config),
                    defaultIsAuto = 1,
                    defaultAttrLimit = DefaultApplyLimit(config),
                    permission = "仅副帮主/帮主（Office>=5，客户端 GuildMemberPanel.applyGrp.visible=myOffice>=FUBANGZHU，入口 onLinkApply 打开 GuildApplyListWin）可修改；普通成员/无行会拒绝",
                    autoAcceptRule = "isAuto=1 时 C37/6 申请入会：等级>=attrLimit 且行会成员数<GuildConfig.maxMember[guildLv-1] → 自动同意直接加入成员（Office=0，写入真实战力/等级/转生/所在地图/职业分支，记录管理记录 type1，回 S37/6(double guildId) 后经 S37/12(2) 通知申请人客户端自动 C37/1 同步行会，帮主另收 S37/12(5) 刷新申请列表）；行会满员时退回普通申请登记等待 C37/8 审批；isAuto=0 时 C37/6 仅登记申请（等级<attrLimit 仍拒绝「等级过低，无法申请该行会。」）",
                    storage = "GuildPublicInfo.GuildPublicInfo_Guilds.IsAuto/AttrLimit（Entity 字段已随主表落库，重启/重登保持；S37/1/S37/3 同源）"
                },
                buildGuildCond = new
                {
                    c2s = "C37/66：Guild.sendBuildGuildCond(selectLevel)=sendInts(66, selectLevel) 写 1 个 LE int（4 字节）；GuildBuildPanel.open 打开 GuildBuildWin 时以默认 selectLevel=1 自动发送",
                    s2c = "S37/66：postBuildGuildCond 读 int[2] bgRecTime（冷却截止 Unix 秒）/bgNeedRch（累计充值门槛元）；无行会时也响应（创建行会入口使用）",
                    bgRecTime = buildCondSettings.BgRecTime,
                    bgNeedRch = buildCondSettings.BgNeedRch,
                    defaults = new { bgRecTime = DefaultBuildGuildRecTime, bgNeedRch = DefaultBuildGuildNeedRch },
                    environmentVariables = new[] { BuildGuildRecTimeVariable, BuildGuildNeedRchVariable },
                    clientRule = "GuildBuildPanel.onTap：bgNeedRch>0 且 bgNeedRch>toRMB(Recharge.realRecharge) → TipsCenter(langF(Lang.BuildGuild3,bgNeedRch))「充值达到N元才可创建行会」；否则 GameServer.timeDiff(bgRecTime)>0 → Tips(langF(Lang.BuildGuild4,剩余秒))「请勿频繁创建行会，冷却时间N秒」；通过后校验创建道具并 showComWarn 确认提交 C37/4；onBuildTime 每秒检查 timeDiff(bgRecTime)<=0 时移除计时器",
                    storage = "进程级条件值（默认 0/0 无限制；本地无外部 PHP 创建限制后台，测试进程 WEBGAME_GUILD_BUILD_REC_TIME/WEBGAME_GUILD_BUILD_NEED_RCH 环境变量模拟；不写库不伪造充值累计）"
                },
                bonfire = new
                {
                    c2s = "C37/30：Guild.sendToFire(t,e)=getBytes(30).writeShort(t)（2 字节 LE 数量）；e 仅客户端 sendToFireCount.push([t,e]) 本地入队不上行，postUpdateFire 用当前背包 bonfireItem 数量 l==e 匹配发送记录",
                    s2c = "S37/30 与 S37/1：postUpdateFire(int[2]) 读 fireLvl/fireVal 写入 fireDic；值变化且当前背包 bonfireItem 数量 l 等于某条 sendToFireCount[c][1]=e 时，shift 该记录 d=t 并 TipsCenter(langF(Lang.guild37, 5*d, 30*d))",
                    itemId = bonfire.ItemId,
                    valuePerItem = bonfire.ValuePerItem,
                    countLimit = bonfire.CountLimit,
                    rewards = bonfire.Rewards.Select(item => new { type = item.Type, id = item.Id, count = item.Count }).ToArray(),
                    contributionPerItem = bonfire.ContributionPerItem,
                    fireLvl = 0,
                    caution = guildConfig.ValueKind == JsonValueKind.Object && guildConfig.TryGetProperty("bonfirecaution", out JsonElement bonfireCaution) ? bonfireCaution : default,
                    fireLvlRule = "fireLvl 无等级升级/阈值消费证据（主包仅 postUpdateFire 读值并提示，无 UI 引用；bonfirecaution 未被客户端/已知服务端逻辑消费），本轮保持 0 不臆造",
                    clientRule = "Guild.sendToFire(t,e)：t=燃烧数量(short)；e 为调用方传入的预期扣除后 iBag.getItemById(bonfireItem).count（200060 为装备类火龙之心：无 overlayCount、overlay=1 不可叠加，每件独立占格且 count=1；登录还会由推荐装备逻辑自动穿戴 1 件，该件 EquipSlot>=0 不可作为篝火材料）；r180 实测 fixture 注入 7 件→1 件自动装备+6 件背包可消耗，g.sendToFire(2,1) 扣 2 后背包剩 4 格、getItemById.count=1 命中并提示行会总篝火值 +10 个人行会贡献 +60；g.sendToFire(4,0) 扣完背包 6→0、getItemById 为 null 使 l=0 命中并提示 +20/+120；主包仅定义 sendToFire/sendToFireCount/postUpdateFire，无 UI 调用点，本轮以真实 g.sendToFire 直接调用验证",
                    storage = "GuildPublicInfo.GuildPublicInfo_Guilds.FireLvl/FireVal（随公共状态主表落库，重启/重登经 S37/1 postUpdateFire 恢复）；角色背包 bonfireItem 扣除与 bonfireReward 发放走角色事务 RewardHelper.Consume/Apply，贡献货币5同步成员 Contribution/CurContribution/SevenContribution"
                },
                manor = new
                {
                    c2s = "C37/58：Guild.sendIntoManor(mode)=getBytes(58).writeInt(mode)（4 字节 LE int）；mode=0 进入己方行会领地（GuildActPanel.gotoBtn→sendIntoManor(0)、GuildTerritoryNpcWin、FireworkBossTipWin、OSATarget28TipsWin、GuildTaskNpcWin 现领地等入口），mode=1 进入敌对行会领地（GuildTaskNpcWin state0 敌对任务→sendIntoManor(1)）",
                    s2c = "S37/58 postGuildName：readString curFbGuildName + readDouble curFbGuildId；curFbGuildId==自身 guildID 时 Tips(addColorG(Lang.guild38=返回己方领地))，否则 Tips(langF(Lang.guild39=进入$$行会领地, addColorR(curFbGuildName)))；GameMap.getSceneName 在 fbType==Guild 且 fubenID==GuildConfig.fbId 时以 curFbGuildName 显示场景名（己方绿色，他方红色）",
                    s2cAllNames = "S37/56 postAllGuildName：readInts(3){i,o,n}；i==1 清空 guildNameMap；读 n×(double guildId + string name) 写入 guildNameMap；i==o 时 updateRolesGuildName() 刷新 Role/cloneRole 实体 guildName 并返回 true。本服单包 i=o=1；C37/1 有行会时下发自身行会 1 条，进入行会领地时下发全部行会",
                    fbId = ManorFbId(config),
                    sceneId = ManorSceneId(config, ManorFbId(config)),
                    clientRule = "Guild.postGuildName(S37/58) 直接更新 curFbGuildName/curFbGuildId 并按是否己方行会给出绿色/红色提示；Guild.postAllGuildName(S37/56) 重建 guildNameMap 并在 i==o 时刷新场景内角色头顶行会名；GuildTaskNpcWin.onList state0→sendIntoManor(1) 敌对任务、state1 现领地→sendGetTaskAward，GuildActPanel.gotoBtn→sendIntoManor(0)",
                    entryRule = "C37/58 校验已入会（否则「您尚未加入行会。」）与 mode∈{0,1}（否则「行会领地进入参数无效。」）；mode=0 目标为己方行会，已在己方行会领地再次请求 mode=0 拒绝「当前正在己方领地。」（客户端 GuildActPanel.gotoBtn 本地同文案拦截；服务端按会话内最近进入领地归属判断，从敌对行会领地 mode=0 可重进返回己方领地，登录/重连新会话无记录按己方处理）；mode=1 目标为 GuildPublicState.GuildList() 中 GuildId 升序首个非己方行会（无则「暂无可进入的其他行会领地。」；本地无行会战/领地归属指定系统，规则为本轮本地实现）；经专属入口 TransferSceneAsync 切入 fbId/sceneId 行会领地副本（绕过 MapEntryHelper 对副本类型 2 的专用进入拦截），成功后下发 S37/56 全量行会名与 S37/58",
                    storage = "不新增持久化：领地归属由请求 mode 与行会公共状态（GuildPublicInfo_Guilds / GuildList）实时决定，当前领地归属仅保存在会话内存（登录/重连清空）；角色位置按既有切图事务落库（重启后角色可在领地内登录，客户端 curFbGuildName/Id 需再次 C37/58 获取）",
                    npcIds = manorNpcs,
                    sweepDay = manorSweepDay,
                    actions = new
                    {
                        visitNpc = "C37/63（Guild.sendVisitNPC(npcId)=getBytes(63).writeDouble(npcId)，8 字节 LE double；调用点：GameLogic 在行会领地点击静态 NPC 且 GameMap.fubenID==GuildConfig.fbId 时发送、Guild.openGuildNpcPanel 打开任务 NPC 面板时发送）：校验 body 8 字节 double 为整数、已入会（「您尚未加入行会。」）、当前在行会领地 fbId/sceneId（「您不在行会领地内。」）、npcId 属于 ScenesAreaConfig[sceneId].npc（「行会领地 NPC 无效。」；本地 6 个 70115-70120）；成功记录会话 LastNpcId 与日志 r182 C37/63。客户端主包未注册 S37/63 下行，无回包；当前 GuildTaskConfig 9 项均为 type405/406 且无 npcId/npcDialogId（线上只读探针一致），故无 emFightGuildTravel 任务可推进",
                        plantFlag = "C37/64（Guild.sendPlantFlag()→sendBaseProto(64) 空包；调用点：Guild.doGuildTask 对首个未完成敌对任务 type=emFightGuildFlag(271) 先 moveForward 到 GuildConfig.collection.pos 任一坐标后回调发送，仅当在 GuildConfig.fbId 行会领地且 curFbGuildId!=guildID（敌方领地））：校验空包、已入会（「您尚未加入行会。」）、当前在行会领地（「您不在行会领地内。」）、会话最近进入领地归属为敌对行会（OwnerGuildId>0 且 != 自己行会，否则「只能在敌对行会领地内插旗。」；登录/重连无归属记录按己方处理）；成功累加会话 PlantCount 并写日志 r182 C37/64；客户端无 S37/64 下行，无回包；当前 GuildTaskConfig 无 type=emFightGuildFlag 任务，故无敌对任务进度/奖励推进，领地内也未生成怪物/NPC/采集物/雕像实体",
                        taskSweep = "C37/65（Guild.sendTaskSweep()→sendBaseProto(65) 空包；调用点：GuildActTaskItem.onSweep 点击扫荡按钮，按钮显示条件 mission==1（敌对任务）、GuildConfig.sweepDay(8)<=GameServer.openDayAddOne、已完成次数<任务数）：校验空包、已入会（「您尚未加入行会。」）、个人开服日 role.PersonalOpenDay>=sweepDay（否则「行会任务扫荡尚未开放。」）；开放时受理请求、重发 S37/19 当前任务列表并写日志 r182 C37/65（不修改任务 state/不发放奖励——原服 C37/65 任务推进与奖励规则无抓包/配置证据，不臆造）；本地基线个人开服日 3-6，线上只读探针 openDayAddOne=6，均小于 8，客户端扫荡按钮当前不显示"
                    }
                },
                guildConfig = new
                {
                    maxMember = GuildConfigInts(config, "maxMember"),
                    applyLvArr = GuildConfigInts(config, "applyLvArr"),
                    commonSkillNames = GuildConfigStrings(config, "commonSkillNames"),
                    commonSkillLevels = GuildConfigInts(config, "commonSkillLevels"),
                    commonSkillCount = GuildConfigInt(config, "commonSkillCount", 3),
                    rLoginLv = GuildConfigInt(config, "rLoginLv", 2000),
                    chatLv = ChatLevel(config),
                    noticeMaxLength = NoticeMaxLength,
                    nameMaxLength = NameMaxLength,
                    nameRule,
                    nameReviewRule,
                    nameCost = nameCosts.Select(item => new { type = item.Type, id = item.Id, count = item.Count }).ToArray(),
                    posCounts = guildConfig.ValueKind == JsonValueKind.Object && guildConfig.TryGetProperty("posCounts", out JsonElement posCounts) ? posCounts : default,
                    bonfireItem = bonfire.ItemId,
                    bonfireValue = bonfire.ValuePerItem,
                    bonfirecount = bonfire.CountLimit,
                    bonfireReward = bonfire.Rewards.Select(item => new { type = item.Type, id = item.Id, count = item.Count }).ToArray(),
                    bonfirecaution = guildConfig.ValueKind == JsonValueKind.Object && guildConfig.TryGetProperty("bonfirecaution", out JsonElement guildBonfireCaution) ? guildBonfireCaution : default,
                    fbId = ManorFbId(config),
                    collection = guildConfig.ValueKind == JsonValueKind.Object && guildConfig.TryGetProperty("collection", out JsonElement manorCollection) ? manorCollection : default,
                    monsterId = guildConfig.ValueKind == JsonValueKind.Object && guildConfig.TryGetProperty("monsterId", out JsonElement manorMonsterId) ? manorMonsterId : default,
                    guildActRewardTime = guildConfig.ValueKind == JsonValueKind.Object && guildConfig.TryGetProperty("guildActRewardTime", out JsonElement manorActRewardTime) ? manorActRewardTime : default,
                    guildRecommendOpenDay = GuildConfigInt(config, "guildRecommendOpenDay", 1),
                    sweepDay = manorSweepDay,
                    guildActNpcId = GuildConfigInts(config, "guildActNpcId"),
                    impeachCost = ImpeachCost(config),
                    impeachCurrency = ImpeachCurrency,
                    impeachTime = guildConfig.ValueKind == JsonValueKind.Object && guildConfig.TryGetProperty("impeachTime", out JsonElement impeachTime) ? impeachTime : default
                },
                chatConfig = new
                {
                    chatCd = ChatCooldownSeconds(config),
                    chatListLimit = ChatHistoryLimit(config),
                    chatMaxLength = ChatMaxLength,
                    historyStorage = "memory-only"
                },
                manageConfig = new
                {
                    historyLimit = ManageHistoryLimit,
                    historyStorage = "memory-only",
                    recordedEventTypes = new[] { 1, 2, 3, 4, 5, 7, 8, 11 },
                    unrecordedEventTypes = new[] { 6, 9, 10, 12, 13, 14, 15, 16 }
                },
                createConfig = createConfig.ValueKind == JsonValueKind.Object ? createConfig : default,
                levelConfig = levelConfig.ValueKind == JsonValueKind.Object ? levelConfig : default,
                commonSkillConfigCounts = new
                {
                    s1 = skillConfig.ValueKind == JsonValueKind.Object && skillConfig.TryGetProperty("1", out JsonElement s1) && s1.ValueKind == JsonValueKind.Object ? s1.EnumerateObject().Count() : 0,
                    s2 = skillConfig.ValueKind == JsonValueKind.Object && skillConfig.TryGetProperty("2", out JsonElement s2) && s2.ValueKind == JsonValueKind.Object ? s2.EnumerateObject().Count() : 0,
                    s3 = skillConfig.ValueKind == JsonValueKind.Object && skillConfig.TryGetProperty("3", out JsonElement s3) && s3.ValueKind == JsonValueKind.Object ? s3.EnumerateObject().Count() : 0
                },
                donateConfig = DonateIndexes(config).Select(index =>
                {
                    TryDonateRow(config, index, out RewardInfo[] items, out int dayCount, out RewardInfo[] contri,
                        out int fund, out int kind);
                    return new
                    {
                        index,
                        type = kind,
                        dayCount,
                        donateItem = items.Select(item => new { type = item.Type, id = item.Id, count = item.Count }).ToArray(),
                        awardContri = contri.Select(item => new { type = item.Type, id = item.Id, count = item.Count }).ToArray(),
                        awardFund = fund
                    };
                }).ToArray(),
                donateRewardConfig = DonateRewardIndexes(config).Select(index =>
                {
                    TryDonateRewardRow(config, index, out int value, out RewardInfo[] reward);
                    return new
                    {
                        index,
                        value,
                        reward = reward.Select(item => new { type = item.Type, id = item.Id, count = item.Count }).ToArray()
                    };
                }).ToArray(),
                guildTaskConfig = GuildTaskHelper.Rows(config).Select(row => new
                {
                    id = row.Id,
                    type = row.Type,
                    name = row.Name,
                    desc = row.Desc,
                    target = row.Target,
                    dayType = row.DayType,
                    mission = row.Mission,
                    isShow = row.IsShow ? 1 : 0,
                    ybTotal = new { id = row.YbId, type = row.YbType, count = row.YbCount },
                    redBagMin = row.RedBagMin,
                    redBagMax = row.RedBagMax
                }).ToArray(),
                redBagConfig = new
                {
                    storage = "memory-only",
                    taskSendStorage = "role StateJson.Counters guild-redbag:send:{taskId}=sendId",
                    expire = "EndTime=0（GuildConfig/GuildTaskConfig 未给出红包过期时长；0=不过期，对齐客户端 0!==endTime 判定）",
                    splitRule = "剩余个数>1：1..min(剩余金额-剩余个数+1, 剩余金额/剩余个数*2) 随机整数；最后一份取剩余全部；每个红包每角色一次",
                    currencySource = "GuildTaskConfig.ybTotal（当前 9 项均为 type=0 货币 id=33 灵符）"
                },
                treasuryConfig = new
                {
                    rewardWeekdays = GuildTreasuryHelper.RewardWeekdays(config),
                    rewardItemId = GuildTreasuryHelper.RewardItemId(config),
                    sealStorage = "role StateJson.Counters guild-treasury:seal（ItemConfig 无 10059 定义：本地 1460 与线上 9377 只读探针均 NO_ROW；宝库密卷以虚拟余额保存与扣除，不进入背包）",
                    costRule = "第 n 次抽取（treasuryTimes=n，从 0 起）扣除 2^n 个宝库密卷余额（GuildConfig.guildActRewardItem=10059）；本周最多抽满奖池项数",
                    poolSelectRule = "GuildTreasurePoolConfig 从后往前取第一个 personalOpenDay>=openDay 且 行会大厅等级>=guildLv 的池（客户端 getMinimumReward 同规则）",
                    poolStorage = "memory-only（GuildTreasuryStore 按行会编号隔离；周键=UTC+8 周一 yyyyMMdd，跨周首次访问清零；服务重启清空）",
                    dailyReward = GuildTreasuryHelper.DailyRows(config).Select(row => new
                    {
                        job = row.Job,
                        office = row.Job >= 0 && row.Job < GuildHelper.OfficeNames.Length ? GuildHelper.OfficeNames[row.Job] : "",
                        dayCount = row.DayCount,
                        weekCount = row.WeekCount,
                        item = row.Items.Select(item => new { type = item.Type, id = item.Id, count = item.Count }).ToArray()
                    }).ToArray(),
                    pools = GuildTreasuryHelper.Pools(config).Select(pool => new
                    {
                        sysId = pool.SysId,
                        openDay = pool.OpenDay,
                        guildLv = pool.GuildLv,
                        item = pool.Items.Select(item => new { id = item.Id, type = item.Type, rate = item.Rate, count = item.Count }).ToArray()
                    }).ToArray()
                },
                warehouse = GuildWarehouseHelper.Status(config)
            },
            storage = new
            {
                entity = "GuildPublicInfo",
                subTables = new[] { "guildpublicinfo_guilds", "guildpublicinfo_members", "guildpublicinfo_applies", "guildpublicinfo_skills" },
                roleSync = "RoleGameState.GuildId/GuildName 在 C37/1 时以公共成员表为准双向同步",
                chat = "行会频道聊天历史仅保存在本进程内存（按行会编号隔离，每行会最多保留 ChatConstConfig.chatListLimit 条，当前 100 条），不写入 GuildPublicInfo/数据库；服务重启后清空，创建行会时清理同编号旧历史",
                manage = "行会管理记录（C37/22/S37/22）仅保存在本进程内存 GuildManageHistory（按行会编号隔离，每行会最多保留 ManageHistoryLimit=50 条，旧→新编码供客户端 parserManage unshift 置顶），不写入 GuildPublicInfo/数据库；服务重启后清空，创建行会时清理同编号旧记录，解散单成员行会时清理",
                redBag = "行会红包本体仅保存在本进程内存 GuildRedBagStore（按行会编号隔离，服务重启清空，创建行会复用编号/解散行会时清理）；待发红包资格与任务领取事实存角色 StateJson.Counters（guild-redbag:send:{taskId}=sendId、guild-task:{id}:day/claimed），随角色落库",
                treasury = "行会宝库本周已抽记录与已抽次数仅保存在本进程内存 GuildTreasuryStore（按行会编号隔离；周键=UTC+8 周一 yyyyMMdd，跨周首次访问/快照自动清零；服务重启清空；创建行会复用编号/解散行会时清理）；角色宝库密卷虚拟余额与每日密卷领取事实/当日职位快照存 StateJson.Counters（guild-treasury:seal 余额、guild-treasury:fare-day/fare-job/fare-job-day，随角色落库）",
                donateReward = "累计捐献奖励已领取位图存角色 StateJson.Counters guild-donate:reward（int，bit1..4 对应档位1..4，永久不重置）；奖励货币5/成员贡献同步到角色存档与 GuildPublicInfo_Members",
                memberPresence = "GuildPublicInfo.GuildPublicInfo_Members.DownTime 存成员最后离线 Unix 秒时间戳（0=在线，合法时间戳下限 OfflineTimestampMin=1000000000）；进入场景上线置 0、断线下线写当前 Unix 秒，C37/2 与 C37/10 对历史旧值（0/3600）惰性归一化为当前时刻并落库；客户端 GuildMemberInfo.isOnline=0===downTime，RoleMiniMenu 弹劾按 turnMs(downTime) 计算离线天数",
                memberStats = "成员 Power 与申请 Attack 取 RoleAttrHelper.GetPower(role)（职业攻击上限：战士属性5/法师属性7/道士属性9，与客户端 iSubRoles.getAtk 及角色列表 power 同源）；成员 Lv=Level+ExtraLevel、ZsLevel=RebirthLevel+ExtraRebirthLevel、LocationFbId=MapId、JobInherit=SubJob、Job/Sex 来自角色存档。创建行会/申请/审批时写入；上线/断线（GuildHandler.SyncGuildMemberPresenceAsync）与 C37/2/C37/7/C37/10（NormalizeGuildPresenceAsync→GuildPublicState.SyncActorStats）对在线同会成员与在线申请者同步最新快照并持久化到 GuildPublicInfo；离线成员保留最后一次在线/下线同步值。VipLevel/MonthCard 本地无真实 VIP/月卡系统状态保持 0，不伪造",
                warehouse = "行会仓库（64 号系统 r184）：行会公共仓库物品/属性/操作记录持久化到 GuildPublicInfo_WarehouseItems（GuildId+Handle 唯一，含 ItemId/Count/Bind/CountryWarSeason/WhiteStar/GoldStar/SupId/Insured/AutoInsure/InsureFlag/DepositedByActorId/DepositedAt）、GuildPublicInfo_WarehouseAttrs（每属性一行 AttrKey/AttrValue）、GuildPublicInfo_WarehouseRecords（每行会保留最近 200 条）；首购次数/显示设置/存储设置/自动回收开关与回收偏好（guild-warehouse:buy-time、show-up、single-storage、auto-recycle、recycle:{index}）仍存角色 StateJson.Counters 随角色事务落库（r183）"
            },
            rules = new
            {
                create = "GuildCreateConfig[selectLevel] 校验等级/名称/旗帜；初始管理大厅=level、其余建筑=1、资金=award、3 条 0 级技能；帮主 Office=6；不扣创建道具 300003（本地既有规则）",
                guildInfo = "S37/1 完整包：hasGuild+guildID+guildName+4 建筑等级+money+notice+isAuto/attrLimit+fire+changeNameNum+flagState+3 旗帜+帮主名+SubRole；随后客户端自动发 C37/2/C37/15",
                apply = "C37/6 校验未入会/行会存在/等级>=attrLimit；isAuto=1 且成员数<maxMember[guildLv-1] 时自动同意直接加入成员（r178，Record type1，回 S37/6(double guildId) 后推送 S37/12(2) 给申请人与同会在线成员、S37/12(5) 给帮主；行会满员则退回普通申请）；否则校验未重复申请/申请上限20 登记申请；回 S37/6(double guildId) 并通知在线帮主 S37/12(5)",
                applyLimit = "C37/28(byte isAuto + int attrLimit，5 字节)：仅 Office>=5（副帮主/帮主，GuildMemberPanel.applyGrp.visible 与 GuildApplyListWin 入口同源）可修改；isAuto 只允许 0/1、attrLimit 必须是 GuildConfig.applyLvArr(60/70/80/90) 项，非法拒绝且不写库；同值幂等成功不写库；成功后更新 GuildRecord.IsAuto/AttrLimit（GuildPublicInfo_Guilds 主表字段随公共状态落库），回 S37/28(byte+int) 并向同会在线成员广播 S37/28；S37/1 doAddGuildLimit 与 S37/3 行会列表同步该字段；客户端 GuildApplyListWin 以 isAuto/attrLimit 初始化勾选框与等级下拉，点击即发送 C37/28",
                approve = "C37/8 仅 Office>=5；result=1 同意（校验成员上限 maxMember[guildLevel-1]）加入成员并通知申请人在线会话 S37/12(2)，result=0 拒绝；回 S37/8(double roleId,int result)",
                leave = "C37/5 退出行会：帮主退出时转让给职位最高/最早加入成员或解散；回 S37/11(double selfActorId)，通知其余在线成员 S37/12(2)",
                kick = "C37/11 仅 Office>=5，不能移出帮主或自己；被踢在线成员收 S37/11(double actorId)",
                office = "C37/9(double roleId+byte office)：GuildOffice MEMBER=0/JINGYING=1/TANGZHU=2/HUFA=3/ZHANGLAO=4/FUBANGZHU=5/BANGZHU=6；仅帮主可任命 0..5、副帮主可任命 0..4 且不能操作其他副帮主/帮主（客户端 getMyPermission）；帮主不可被经任命变更（target.Office>=6 拒绝）；非成员职位按 GuildConfig.posCounts[hallLevel-1][6-office] 校验名额，已占满拒绝「{职位}人数已达上限。」；同职位重复请求幂等成功；成功回 S37/9(double roleId+byte office) 向在线同会成员广播并推 S37/12(2) 刷新。禅让：客户端帮主对副帮主入口（GuildMemberItem2Render/RoleMiniMenu case15）调用 sendChangeOffice(target, BANGZHU=6)：仅帮主可发起、目标必须为副帮主（Office=5）、不能禅让自己；成功后目标 Office=6、原帮主接任目标原职位（副帮主）并更新 GuildRecord.PresidentActorId，广播两帧 S37/9（目标→6、原帮主→5）+ S37/12(2)，记录管理事件 type4；无权限/目标非副帮主拒绝",
                impeach = "C37/10(空包，Guild.sendDemise → sendBaseProto(10)，客户端 RoleMiniMenu case16 弹劾会长)：仅本会非帮主成员可发起（Office 0..5；帮主发起拒绝「只有非帮主成员可以弹劾会长。」）；帮主当前在线拒绝「会长当前在线，无法弹劾。」；帮主离线须达到 GuildConfig.impeachTime[发起者职位]（本地 0..5 均 259200 秒=3 天；离线不足拒绝「弹劾失败，需会长{离线天数}/{需求天数}天不上线才可弹劾成功。」）；消耗 GuildConfig.impeachCost=10000 灵符（MoneyConst.sponsor=33，不足拒绝「灵符不足。」）；先扣角色存档灵符，公共 Gate 内校验并执行，失败退还；成功后弹劾者成为帮主（Office=6），原帮主接任弹劾者原职位（两人职位互换，更新 PresidentActorId），向在线同会成员广播两帧 S37/9（弹劾者→6、原帮主→原职位）+ S37/12(2) 完整刷新，记录管理事件 type5；无 S37/10 回包（客户端 Guild 未注册 10 号下行，结果经 S37/9/S37/12(2) 生效）",
                presence = "S37/2 成员列表 downTime：在线 0；离线为最后离线 Unix 秒时间戳（GuildPublicInfo_Members.DownTime）；上线（MapHandler.EnterSceneAsync）写 0、真正断线（NetworkEngine.CleanupAsync 非停服且非离线机器人）写当前 Unix 秒并向同会在线成员推 S37/12(3)（客户端 doUpdateGuildInfo case3 → sendMembers）；C37/2/C37/10 对离线且 DownTime<OfflineTimestampMin（历史 0/3600）写当前时刻归一化；客户端 GuildMemberInfo.isOnline=0===downTime",
                notice = "C37/14(string notice)：仅 Office>=5（帮主/副帮主，客户端 GuildInfoPanel 入口另要求 GameServer.checkOpenDay(3) 且 Guild.phpNotice=1）可修改；拒绝无行会/非管理层；notice 最长 200 字符且不含控制字符，允许空字符串清空；成功回 S37/14(byte 0 + string notice) 并向在线同会成员推 S37/12(2) 触发 S37/1 完整包刷新 notice；同公告重复提交幂等成功不写库",
                name = "C37/31(string name)：仅帮主（Office=6，客户端 GuildInfoPanel.onChangeName 非帮主提示“仅会长可更改行会名称！”）可修改；名称按 GuildConfig.guildNameRule 不超过 6 字，拒绝空/超长/空白/控制字符/客户端 filterStr 字符/系统 emoji 码点；拒绝与当前名称相同或其他行会同名（忽略大小写）；消耗 GuildConfig.guildNameCost（道具 270009 行会改名卡×1，先校验并扣道具）；成功后行会名更新、changeNameNum+1、向所有在线会话广播 S37/57(double guildId+string name)（客户端 guildNameMap/guildName 刷新）并向同会在线成员推 S37/12(2) 触发 C37/1（客户端 postGuildInfo 检测 guildName 变化 → TipsSuc“改名成功”并关闭 GuildChangeNameWin）；角色存档 GuildName 在 C37/1 时以公共表同步；公共改名失败时退还本次已扣改名卡",
                skill = "C37/16(unsignedShort index) 校验练功房上限 commonSkillLevels[studyLevel-1] 与贡献/货币消耗，扣货币后升级；回 S37/16(int index,int level)",
                building = "C37/17(byte building) 仅 Office>=5；管理大厅上限 GuildLevelConfig[1] 最高级，其他建筑不能超过管理大厅；扣行会资金；回 S37/17(byte building,byte level)",
                roleSync = "C37/1 以公共成员表为准：加入后写回角色 GuildId/GuildName 并刷新任务 230081；退出/被踢后清 0",
                donate = "C37/13(int index)：GuildDonateConfig[index]（1档 元宝88888 日1次 贡献10000/资金150；2档 流通灵符5000 日5次 贡献5000/资金500）；校验已入会/今日次数 dayCount；先扣角色存档 donateItem 并发放 awardContri 货币5，再公共表同步成员 Contribution/CurContribution/SevenContribution + 行会 awardFund；Counters guild-donate:day/used:index/num（UTC+8 业务日跨日重置次数）；回 S37/13(int guildMoney)，推 S37/59 今日次数、S37/31 累计次数、S37/32 累计奖励位图、S37/25 贡献、S37/12(2) 刷新完整包",
                donateReward = "C37/32(int index)：GuildDonRewardConfig[index]（4 档 value=累计捐献次数门槛 500/1250/2500/4000、reward=货币5 行会贡献 50/50/100/200）；校验已入会、档位存在、DonateNum>=value（未达拒「累计捐献次数不足。」）、位图未含 bit(index)（已领拒「该累计捐献奖励已经领取。」）；角色事务 RewardHelper.Apply 奖励并写 Counters guild-donate:reward 永久位图，再公共表成员三贡献 + 奖励贡献；回 S37/32(int 位图)，推 S37/25 与 S37/12(2)；登录 C37/1 后与 C37/13 成功后补发 S37/59/S37/31/S37/32；客户端 postGetDonateData 按 bitIsOne(mask,1..4) 更新 donateRewardNum，getDonateCountRed 消费（当前主包仅定义 sendGetDonateData(t)=sendInts(32,t) 未见调用按钮）",
                chat = "C37/26（GameByteArray string 内容 + string 客户端安全校验结果，客户端 Guild.sendMsg 发送前已做 ReportData.msgSecCheck 并传入 Yes/No，本地忽略校验结果仅按长度上限 32 校验）：须已加入行会且角色等级 >= GuildConfig.chatLv(40)；正文 Trim 后 1..120 字，拒绝控制字符、| < >、$C 与 &E:/&T: 指令标记；按 ChatConstConfig.chatCd(3 秒) 独立节流；成功后生成 S37/26 ChatMessageInfo.Guild(guildType=1 chat) 广播给同会在线就绪成员（含发送者回显），并按 ChatConstConfig.chatListLimit(100) 写入该行会内存历史；C37/27 返回最近历史（int count + count×ChatMessageInfo.Guild），无行会返回 0 条（不弹提示，登录 initLogin 自动请求）；历史不落库，服务重启清空",
                manage = "C37/22（空包，Guild.sendManageList → sendBaseProto(22)）→ S37/22 int count + count×记录(time int,type int,ints(3) s/a/r,string name,string extra)，旧→新编码（客户端 parserManage unshift 最新置顶）；无行会返回 0 条不提示；已接入事件：type1 加入行会（创建行会/审批同意入会）、type2 离开行会（退出行会/被踢出）、type3 被任命（升职，r=新职位）、type4 受禅让成为新的会长（C37/9 office=6 禅让成功，name=新帮主名）、type5 弹劾成功成为新的会长（C37/10 弹劾成功，name=新帮主名）、type7 捐献了（s=捐献货币/道具编号，a=数量）、type8 把建筑升级到 a 级（s=建筑 1..4）、type11 被降职了（降职/降为成员），同职位重复请求幂等不记录；每行会内存最多 50 条，不落库，服务重启清空，行会创建/解散时清理",
                tasks = "C37/19（空包，客户端 GuildRedBagCC.initLogin 自动发送）→ S37/19 int count + count×GuildTaskInfo(taskId,param,npcId,state)；无行会返回 9 条 state=0；有行会按 GuildTaskConfig：id1 type405 财神日签 dayType1 每日（当日 FortuneSign.DayStamp=今日且 TodayLiteralUsed/TodayPracticalUsed → state 1，领取后当日 state 2，次日自动重置为 0/1）、id2..9 type406 官职达到 target(3/6/9/10/11/12/13/14)（OfficeHelper.Highest >= target → state 1，领取后永久 state 2 且不会再次可领）；state 0/1/2 对应客户端按钮 前往/领取/已完成；C37/21(int taskId) 仅 state=1 可领取，写 Counters guild-task:{id}:day/claimed 并下发 S37/73(int sendId,int taskId) 待发红包资格 + S37/20(taskId,param,npcId,state=2) 更新；重复领取/未完成/未入会/任务不存在拒绝",
                redBag = "C37/69(int sendId,int totalNum)：校验已入会、sendId 为当前角色 Counters guild-redbag:send:{taskId} 待发红包资格（不匹配拒绝「没有可发送的行会红包。」）、totalNum 必须在任务 redBagMin..redBagMax（9 项均 20..20）；成功删除资格键、回 S37/74(int sendId) 并从同会在线成员广播 S37/69(int count=1 + int id + GuildRedBagData)；C37/70(int id)：同一红包每角色一次、未抢完、未过期（EndTime=0 不过期），随机拆分新红包金额（最后一份取剩余），经角色事务 RewardHelper.Apply 按任务 ybTotal（type0/id33 灵符）入账，成功后同会在线广播 S37/70(int id,double roleId,string name,int cnt)；C37/19 响应后有行会时推 S37/69 全量（isGot 按查看者是否已抢）与当前角色 S37/73 资格列表",
                treasury = "C37/60(int type,int index)：校验已入会（无行会拒「您尚未加入行会。」）、type 0/1（否则「行会宝库抽取类型无效。」）、周六/周日开放（GuildConfig.guildActRewardTime=[6,7]，否则「行会宝库仅在周六、周日开放抽取。」）、奖池选择（personalOpenDay>=openDay 且大厅等级>=guildLv，无池拒「行会宝库奖池尚未开放。」）、参数（type=0 时 index 1..奖池项数+1；type=1 时 index=-1，否则「行会宝库抽奖参数无效。」）、本周未抽完（否则「本周行会宝库奖励已被抽取完毕。」）；预选未抽出的奖池项（按 rate 权重随机，不重复）后角色事务扣除宝库密卷虚拟余额 2^treasuryTimes（Counters guild-treasury:seal，不足拒「宝库密卷不足。」）并 RewardHelper.Apply 奖励（type0 货币/type1 道具），事务失败回滚预占；成功后 treasuryTimes+1、记录追加 TreasuryRewardData(itemId,name=抽中者角色名,count)，向同会在线成员广播 S37/60 全量记录 + S37/61(int 次数)（含抽奖者回显），抽中 type0/id5 行会贡献时同步公共成员三贡献并推 S37/25 与 S37/12(2)；C37/1 后有行会补发 S37/60/S37/61。C37/62（空包）：无行会回 S37/62(0,0)；有行会校验每日一次（Counters guild-treasury:fare-day=业务日 yyyyMMdd），按当日职位快照 fareJob（GuildOffice 0..6，对齐 GuildLang.office）取 GuilDailyRewardConfig[fareJob]（cnt=1；item 10059×1/1/2/2/2/3/4）把密卷数量累加到 Counters guild-treasury:seal（ItemConfig 无 10059 定义，不进入背包）并写 fare-day/fare-job/fare-job-day，回 S37/62(0,fareJob)；今日已领拒「今日宝库密卷已领取。」；C37/1 后有行会补发 S37/60/S37/61/S37/62（跨日首次访问写入当日职位快照）"
                ,
                buildCond = "C37/66(int selectLevel，GuildBuildPanel.open 自动发送) → S37/66(int[2] bgRecTime/bgNeedRch)：默认 0/0（无冷却、无累计充值门槛）对齐双端主包 Guild 构造默认；仅测试进程可用 WEBGAME_GUILD_BUILD_REC_TIME（Unix 秒冷却截止）/WEBGAME_GUILD_BUILD_NEED_RCH（累计充值门槛元）覆盖以验证 GuildBuildWin.onTap 拦截与 onBuildTime 计时，不改服务端 C37/4 本地创建规则",
                bonfire = "C37/30(2 字节 LE short count)：校验已入会（否则「您尚未加入行会。」）、count 在 1..GuildConfig.bonfirecount(10)（否则「行会篝火数量无效。」/「行会篝火单次数量无效。」）；角色事务 RewardHelper.Consume 扣 GuildConfig.bonfireItem(200060，overlay=1 不可叠加每件占一格)×count（不足提示「道具数量不足。」）并 RewardHelper.Apply 发放 GuildConfig.bonfireReward（货币5 行会贡献×30×count）；Gate 内 BurnBonfire 累加 GuildRecord.FireVal += GuildConfig.bonfireValue(5)×count 并将成员 Contribution/CurContribution/SevenContribution 各 +30×count（FireLvl 无证据保持 0）；成功后向同会在线成员广播 S37/30 int[2](FireLvl,FireVal) 并向操作者推 S37/25 与 S37/12(2)；重启后 S37/1 postUpdateFire 回填持久化 FireLvl/FireVal",
                phpReview = "S37/75 postPhpGuild(int[3] phpNotice/phpCreatePlayerLv/phpCreateMoney) 与 S37/76 postPhpGuildName(int[2] phpChangeName/changeNameReviewing) 在 C37/1 响应后主动下发（含无行会登录，供创建行会入口/公告入口/改名入口消费）；默认值取双端主包 Guild 构造函数默认 (1,0,0)/(0,1)，本地无外部 PHP 审核后台；仅测试进程可用 WEBGAME_GUILD_PHP_* 环境变量覆盖以验证客户端 GuildApplyPanel 创建行会拦截、GuildNoticeWin 公告入口、GuildChangeNameWin 改名审核文案/审核中提示/审核确认消费，不改服务端 C37/4/C37/14/C37/31 本地规则",
                manor = "C37/58(mode=int，4 字节 LE：0=己方领地，1=敌对行会领地；Guild.sendIntoManor)：校验已入会（否则「您尚未加入行会。」）与 mode∈{0,1}（否则「行会领地进入参数无效。」）；mode=0 目标为己方行会（已在己方行会领地再次 mode=0 拒绝「当前正在己方领地。」；会话内记录最近进入归属，从敌对行会领地 mode=0 可重进返回己方领地，登录/重连新会话无记录按己方处理）；mode=1 目标为 GuildList 中 GuildId 升序首个非己方行会（无则「暂无可进入的其他行会领地。」）；经专属入口 TransferSceneAsync 切入 GuildConfig.fbId(110001)/InstanceConfig.scenes[0](110001) 行会领地副本（绕过 MapEntryHelper 对副本类型 2 的专用进入拦截，落点 born0 71,66），成功后下发 S37/56 全部行会名映射（int[3]{1,1,n}+n×(double+string)）与 S37/58 postGuildName(string 行会名+double 行会编号，客户端按是否己方行会提示 Lang.guild38「返回己方领地」/Lang.guild39「进入$$行会领地」并用于 GameMap 行会领地场景名着色）；C37/1 有行会时另下发仅含自身行会的 S37/56（对齐线上只读探针 guildNameMap 含自己 guildID 的状态）",
                manorActions = "C37/63 sendVisitNPC(double npcId，8 字节 LE，在行会领地点击静态 NPC / openGuildNpcPanel 时发送)：校验整数 npcId、已入会、当前在行会领地、npcId∈ScenesAreaConfig[110001].npc(70115-70120)，成功记录会话 LastNpcId/日志，无下行回包；C37/64 sendPlantFlag(空包，敌方领地敌对任务 emFightGuildFlag 走到 collection.pos 后发送)：校验已入会、在行会领地、会话领地归属为敌对行会（OwnerGuildId>0 且 != 自己），成功累加会话 PlantCount/日志，无下行回包；C37/65 sendTaskSweep(空包，GuildActTaskItem 扫荡按钮点击发送，按钮显示条件 sweepDay=8<=openDayAddOne 且已完成<任务数)：校验已入会与 role.PersonalOpenDay>=GuildConfig.sweepDay(8)（未开放拒「行会任务扫荡尚未开放。」），开放时仅受理并重发 S37/19 当前任务列表+日志，不修改任务状态/不发放奖励（无原服推进与奖励证据）；当前 GuildTaskConfig 9 项均为 type405/406，无 emFightGuildFlag/Travel/Destroy/Donate/Join 任务配置",
                warehouse = "行会仓库 64 号系统（r183 基础 + r184 存取销毁）：C64/1 校验已入会并回 S64/1 行会公共仓库全部物品(flag=0,count,count×(double handle,int configID,int count))+S64/6 信息+S64/11 自动回收；C64/2 校验已入会并回 S64/2 公共操作记录(count,count×(optType,itemId,time,name,count)，optType 0 取出/1 存放/2 删除)；C64/3 存入(double handle+int count)：校验主背包未穿戴物品/数量/非绑定/ItemId∈GuildDepotItemConfig/容量<limit(999)，角色事务 BagHelper.Remove 扣背包，Gate 内 DepositWarehouse 写公共仓库与 optType=1 记录，广播 S64/3(double handle,int configID,int count)；C64/4 取出(double handle+int count)：校验仓内存在/数量/GuildDepotItemConfig 配置/mainLand(7) 大陆等级（MainlandHelper.DailyMainLandLevel，不足「达到第7大陆才能兑换。」），角色事务 RewardHelper.Consume 扣 costs（货币69 行会积分）并 BagHelper.AddInstance 返还完整实例，Gate 内 WithdrawWarehouse 删除/减量并写 optType=0 记录，广播 S64/4 与部分取出剩余 S64/3；C64/5 批量销毁(int count+count×double handles)：校验 count 1..limit、handle 正整数、操作者 myOffice>MEMBER(0)（普通成员拒「只有精英及以上成员可以销毁行会仓库物品。」），Gate 内 DestroyWarehouse 去重删除存在物品与属性行（不存在忽略）并写 optType=2 记录（不返还物品/货币），广播 S64/5 实际删除集合；C64/6 不限购特惠校验 buyTime<15 并事务扣 GuildDepotFirstConfig[buyTime+1].cost（货币69 10,000,000×2^(n-1)）发 rewards（货币33 灵符 200,000），buyTime+1 回 S64/6；C64/8 回收偏好校验 index∈1..648/state∈{0,1} 存 Counters；C64/9/10/11 保存 isShowUp/isSingleStorage/autoRecycle 并回 S64/6/S64/11"
            },
            clientContract = new
            {
                dataClass = "Guild（主包模块 72250，sysId=PackageID.Guild）",
                postGuildInfo = "readByte==1 → readDouble guildID + readString guildName + readUnsignedByte 建筑数 + 建筑等级 + readInt money + readString notice + doAddGuildLimit(isAuto/attrLimit) + sendMembers(C37/2) + sendSkillInfo(C37/15) + postUpdateFire(int[2]) + readInt changeNameNum + readByte flagState + readInts(3) flags + readString guildPresident + SubRole.parser",
                postMembers = "readInt count + GuildMemberInfo（roleID double/name/power double/office/job/sex/vip/monthCard/贡献3/downTime/等级5）",
                postGuildList = "readInt count + GuildListInfo（guildID double/guildLevel byte/commentLv byte/guildMember int/name/president/5 ints/3 flags/createTime int/4 ints power+online+job+jobInherit）+ readByte isSearch",
                postProcessJoin = "readDouble roleId + readInt result；1=同意，0=拒绝",
                addGuildLimit = "C37/28：Guild.sendAddGuildLimit(t,e) 写 getBytes(28).writeByte(isAuto).writeInt(attrLimit)；GuildApplyListWin.onBtnClick（checkBoxs touch / dropDown ITEM_TAP）发送当前勾选 1/0 与 GuildConfig.applyLvArr[selectedIndex]（60/70/80/90），跨服时客户端先提示「跨服中无法进行操作，请回到本服」不发包",
                doAddGuildLimit = "S37/28：doAddGuildLimit 读 unsignedByte isAuto + int attrLimit；同一读取函数也被 S37/1 postGuildInfo 内嵌调用（S37/1 在 notice 后写 isAuto/attrLimit，再接 fire/changNameNum/flagState/flags/guildPresident/SubRole），GuildApplyListWin.open 以 S37/1 字段初始化 checkBoxs.selected=1==isAuto 与 dropDown.selectedIndex 匹配 attrLimit",
                changeOffice = "C37/9：sendChangeOffice(roleID double, office byte) 写 9 字节 double+byte；S37/9 doChangeOffice 读 double roleID + readUnsignedByte office，更新 members[].office 与自身 myOffice；GuildMemberTipWin 用 getMyPermission()（帮主[0..5]/副帮主[0..4]/其他空）与 maxCapacity()（无一置顶 posCounts[guildLv-1][6-office]）；禅让入口 GuildMemberItem2Render 帮主对副帮主显示 demise 按钮、RoleMiniMenu case15 确认后 sendChangeOffice(target, GuildOffice.BANGZHU=6)，文案 Lang.guild3“是否禅让会长职位给$$[$$]”",
                impeach = "C37/10：Guild.sendDemise() → sendBaseProto(10) 空包（客户端 Guild 未注册 S37/10 下行，结果经 S37/9/S37/12(2) 生效）；RoleMiniMenu case16：GuildConfig.impeachCost=10000、_ = RewardData.createSponsor(f)（MoneyConst.sponsor=33 灵符）、P = impeachTime[myOffice]（0..5 均 259200）、k = P/86400、A = max(0, (serverTimeMs - turnMs(member.downTime)))；k 非 0 时若 A < P || !downTime 提示 guild9“弹劾失败，需会长$$/$$天不上线才可弹劾成功”，否则 isConsumeEnough(灵符10000) 后 sendDemise；Lang.guild8“确定是否消耗$$弹劾会长？”、guild44“$$弹劾成功，成为新的会长”；弹劾成功后发起者成为新会长（S37/9）并通过 S37/12(2) 刷新",
                presence = "GuildMemberInfo（模块 155310）：roleID double/name string/power double/office/job/sex/vipLevel/monthCard int/readInts(3) contribution/curContribution/sevenContribution/downTime int/readInts(5) lv/zsLevel/locationFbId/jobInherit/ascensionLv；isOnline getter = 0===this.downTime，memberSortFunc3/getOnlineMemberNum 同样以 downTime>0 判离线；RoleMiniMenu 弹劾以 downTime 作为最后离线 Unix 秒时间戳计算离线天数（turnMs(downTime)=downTime*1000）",
                changeNotice = "C37/14：Guild.sendChangeNotice(text) 经 ReportData.msgSecCheck(ChatMsgType.guild_notice) 后 getBytes(14).writeString(text)（ushort UTF-8 字节长+文本+0 终止字节）；S37/14 postChangeNotice 读 readUnsignedByte result + readString notice，result==0 更新 this.notice、Tips(Lang.guild35) 并返回 true；GuildNoticeWin.open 以 cc.notice 回填输入框，saveBtn 检查 Guild.phpNotice（S37/75 已主动下发，默认 1）；GuildInfoPanel.cityBtn 要求 myOffice>=FUBANGZHU(5) 且 GameServer.checkOpenDay(3)（客户端 serverOpenDay 来自 S0/23 首 int=个人日-1，即个人开服日>=4）",
                changeName = "C37/31：Guild.sendChangeName(text) 直接 getBytes(31).writeString(text)；真实 UI GuildChangeNameWin.onSureBtn 先查 phpChangeName/changeNameReviewing、iBag.isConsumeEnough(GuildConfig.guildNameCost,true)、非空、RoleMgr.checkName（空白/filterStr/系统 emoji），再 SDK.checkUnion → checkBack 经 Guild.checkChangeName(text)（ReportData.msgSecCheck ChatMsgType.guild_changeName）→ sendChangeName；入口 GuildInfoPanel.onChangeName 要求 myOffice>=BANGZHU(6)（否则 TipsFail“仅会长可更改行会名称！”），背包使用 270009 也校验会长权限。成功链路：S37/57(double guildId+string name) 更新 guildNameMap（非帮主成员同步 guildName）与角色实体显示，S37/12(2) 触发 C37/1，postGuildInfo 旧 guildName 非空且变化 → TipsSuc(“改名成功”)、closeWin(“GuildChangeNameWin”)、ReportUnion(name)；S37/1 读 changeNameNum 改名次数",
                postUpdateGuildName = "S37/57：readDouble guildId + readString name，写 guildNameMap[guildId]，对 guildID 匹配且在线的非帮主成员同步 this.guildName 并刷新场景角色 guildName 显示",
                postQuit = "readDouble actorId，等于自己时 clearInfo",
                postSkillInfo = "readInt count + count×readInt level + readUnsignedByte n + n×(readUnsignedByte s + s×readInts(2))",
                postMyGuildInfo = "readInt myCon + readInt myTotalCon + readInt myOffice",
                postMoney = "S37/13：readInt 行会资金（postMoney 更新 iCurrency guildMoney 与 this.money）",
                postUpdateGuildDonate = "S37/59：readInt count + count×(readInt index, readInt usedToday)，写入 _conCount；GuildActDonatePanel 以 getConCount(donateIdx) 显示今日剩余次数/按钮/红点",
                postUpdateDonateInfo = "S37/31：readInt donateNum（累计捐献次数，getDonateCountRed 对照 GuildDonRewardConfig）",
                postGetDonateData = "S37/32：readInt 位图（for i=1..4 push bitIsOne(mask,i) → donateRewardNum；bit(index)=1<<index 对应 GuildDonRewardConfig 1..4 奖励领取状态）；C37/32(int index)=Guild.sendGetDonateData(index) 领取该档并回 S37/32 新位图（当前主包未见调用按钮）",
                chat = "C37/26：Guild.sendMsg(text, checkResult) 先 iChat.emojiCodeChange(text)，再 getBytes(26).writeString(text).writeString(checkResult)（两段 ushort LE UTF-8 字节长+文本+0 终止；checkResult 来自 ReportData.msgSecCheck 的 MsgCheckResult.Yes/No，本地仅校验长度）；S37/26 doMsg → ChatMessageInfo.Guild(t)：channel=ChatChannel.guild(3)，读 guildType(unsignedByte)/time(int)/uid(int)/content(string)，guildType==GuildChatType.chat(1) 时继续 office(unsignedByte)+setSame{id double,name string,guildId double,guildName string,job short,sex byte,vip byte,zsLevel byte,lv int,power double,headPos short,pre string,city string,sameGuildCanLike byte}+ascensionLv(int)+servName(string)+5×int{titleId,realmId,headFrameId,bgFrameId,pfVip}；insertMessage→chatCC.insertChatMsg 进入 ChatPanelType.Guild(5)，insertChatMsg 对 id/uid/str 的 @ 与系统消息规则按通用聊天处理；C37/27 sendAllMsg 在 Guild.initLogin 自动发送（getMsgFlag 初始 true 仅发一次），S37/27 postAllMsg 读 int count + count×ChatMessageInfo.Guild 逐个插入；ChatGuildPanel.openCheck 要求 guildID>0 且 Actor.level>=GuildConfig.chatLv(40)",
                manage = "C37/22：Guild.sendManageList() → sendBaseProto(22) 空包；S37/22 postManageList 读 int count + count×parserManage（int time → Dates.fmtBySec(turnMs(time)) + int type + readInts(3){s,a,r} + string l + string d；switch type 1..16 用 LanguageConfig guild40..56 生成记录文本并 this.records.unshift 置顶）；GuildManagePanel（模块 333969，skin GuildManageBuildSkin）open 时关联 postManageList → update() setList(messageList, records) 并调用 sendManageList()；模块 175922 GuildTaskInfo 为行会任务 C37/19/20/21 结构（readInts(4) taskId/param/npcId/state）",
                tasks = "GuildTaskInfo（模块 175922）sortId: state1→1(可领) / state0→2 / 其他→3；Guild.postTaskInfoList 读 int count + count×GuildTaskInfo 并附 taskCfg=GuildTaskConfig.taskId；postTaskUpdate 读 4 ints 按 taskId 更新 param/npcId/state；GuildActTaskPanel/GuildActTaskItem（敌对任务/协助任务两格，mission==1 为 rivalry，配置 9 项均 mission=1，空协助格显示末条）、gotoBtn.label state?state1 领取(Lang.c10):已完成(Lang.c19):前往(Lang.c23)，state2 灰显，getHadFinishTaskLen 统计 state>1；GuildTaskNpcWin.onList state0→sendIntoManor(1)、state1 现领地→sendGetTaskAward(taskId)；C37/21 由 Guild.sendGetTaskAward(taskId)=sendInts(21,taskId) 发送后立即 openWin(OpenBoxAwardWin, GuildTaskConfig[taskId].awardList 空数组)；GuildTaskRedBagPanel（模块 628284）associated postTaskInfoList/postSendBagAdd/postSendBagReduce/postGuildRedBag/postUpdateGuildRedBag，getShowList= sendBagMap 待发资格项（GuildMyRedBagItem 可点击→cc.sendRedBag(id, redBagMin) 后 sendGetGuildTask）+ 未领取且 isShow 任务占位（id=-1，灰色，点击 TipsFail guildRedBagTip2）",
                redBag = "GuildRedBagCC（模块 988572，sysId=Guild）：initLogin 重置 sendBagMap/guildRedBag/addUpMoney 并自动 sendGetGuildTask()；C37/69 sendRedBag(id,num)=sendInts(69,id,num)；C37/70 sendRobRedBag(id)=sendInts(70,id)；S37/69 postGuildRedBag 读 int count + count×(int id + GuildRedBagData.parse：double belongId、string name、ints(9)=job/sex/subJob/taskId/totalNum/remainNum/endTime/totalMoney/isGot、int 记录数 + 记录(double roleId,string name,int cnt))，belongId==自己且 !isGot 且 remainNum>=1 时客户端自动 sendRobRedBag(id)；S37/70 postUpdateGuildRedBag 读 int id + double roleId + string name + int cnt，push record、remainNum--、isGot 按自己；S37/73 postSendBagAdd 读 ints(2)(id,taskId) 写入 sendBagMap[id]；S37/74 postSendBagReduce 读 int id 删除 sendBagMap[id]；GuildRedBagData（模块 748660）getSelfGot=isGot 时自身记录 cnt；GuildRedBagDetailsWin/GuildRedBagDetailItem 按 GuildTaskConfig[taskId].ybTotal 显示货币与金额、抢到记录、lucky 最高者",
                treasury = "Guild.sendTreasury(type,index) 写 getBytes(60).writeInt(type).writeInt(index)（GuildTreasuryPanel.onChange：点击列表追加未知格，type=0 时 index=追加格位置 e+1；追加项配置 type=1 时确认「此奖励无法抽出大奖，是否确认抽取」后 sendTreasury(1,-1)）；S37/60 postTreasureData 读 int count + count×TreasuryRewardData(模块 739471：int itemId, string name, int count)，GuildTreasuryItem(模块 137021) 以 name 非空判定 isGot 并显示 itemId/name/count；S37/61 postTreasuryTimes 读 int treasuryTimes（GuildTreasuryPanel 价格显示 2^treasuryTimes 个 GuildConfig.guildActRewardItem=10059）；Guild.sendGetFare()→sendBaseProto(62) 空包；S37/62 postGetFareTimes 读 ints(2)(fareTimes,fareJob)，GuildTreasuryPanel.getBtn 仅 fareTimes>0 可领取（标签 Lang.c10「领取」，否则「0点刷新」），canGetTxt=「【GuildLang.office[fareJob]】每日可领取以下奖励」+GuilDailyRewardConfig[fareJob].item；isTreasuryTime 用 GameServer.serverTime 星期（周日=7）判 guildActRewardTime=[6,7]；getMinimumReward 从 GuildTreasurePoolConfig 倒序取第一个 openDayAddOne>=openDay 且 guildLv>=guildLv 的池 item，updateTreasury 将其首项追加到列表末尾",
                initLogin = "sendGuildInfo(C37/1)+sendMyGuildInfo(C37/25)+sendApplyInfos(C37/7)+sendAllMsg(C37/27)；C37/1 响应后补发 S37/59 捐献次数与 S37/31 累计捐献次数，有行会时补发 S37/60/S37/61/S37/62 行会宝库状态；C37/1 响应后同时主动下发 S37/75/S37/76 行会 PHP 审核字段（含无行会）",
                postPhpGuild = "S37/75：readInts(3) → phpNotice/phpCreatePlayerLv/phpCreateMoney；GuildNoticeWin.saveBtn 检查 !getSys(\"Guild\").phpNotice 时 TipsFail(\"暂无法修改公告\")；GuildApplyPanel.onTap 检查 phpCreatePlayerLv>0 且角色等级<值 时 TipsFail(\"角色等级未满N级，无法创建行会\")，否则 phpCreateMoney>0 且 Recharge.allRmb<1000*值 时 TipsFail(\"当前累计充值不足N元，无法创建行会\")，均通过才 openWin(\"GuildBuildWin\")",
                postPhpGuildName = "S37/76：readInts(2) → phpChangeName/changeNameReviewing；GuildChangeNameWin.open 以 phpChangeName 切换 descLab（0=guildNameRule，>0=guildNameReviewRule）与 sureBtn.icon（changeNameReviewing?common_shz:gaiming1）；onSureBtn 先判 phpChangeName>0&&changeNameReviewing>0 → TipsFail(Lang.guild65)，否则有改名卡/非空/checkName 后 phpChangeName>0 先 showComWarn(guildNameReviewTxt) 再 SDK.checkUnion（不直接发 C37/31），phpChangeName=0 时 SDK.checkUnion→checkChangeName→sendChangeName；postPhpGuildName 检测 0→1 且帮主在线时 closeWin(GuildChangeNameWin)+showComWarn(Lang.guild68)",
                sendBuildGuildCond = "C37/66：Guild.sendBuildGuildCond(selectLevel) → sendInts(66, selectLevel) 写 1 个 int；GuildBuildPanel.open（GuildBuildWin 打开）自动调用 sendBuildGuildCond(this.selectLevel)，selectLevel 默认 1",
                postBuildGuildCond = "S37/66：postBuildGuildCond 读 int[2] → bgRecTime/bgNeedRch；GuildBuildPanel.onTap 用 bgNeedRch>0 且 toRMB(Recharge.realRecharge)<bgNeedRch 提示 BuildGuild3+元；否则 GameServer.timeDiff(bgRecTime)>0 提示 BuildGuild4+剩余秒；通过后才校验消耗并 showComWarn 确认 C37/4；onBuildTime 每秒在 timeDiff(bgRecTime)<=0 时移除计时器",
                sendToFire = "C37/30：Guild.sendToFire(t,e) 写 getBytes(30).writeShort(t)（2 字节 LE 数量）并 sendToFireCount.push([t,e])（e 不上行，仅客户端队列用于 postUpdateFire 匹配）；主包仅定义该函数未见 UI 调用点，本轮以真实 g.sendToFire(t,e) 调用验证",
                postUpdateFire = "S37/30 与 S37/1：postUpdateFire 读 int[2] fireLvl/fireVal；S37/1 postGuildInfo 在 isAuto/attrLimit 后内嵌调用同一读取；值变化（fireLvl/fireVal 任一变化）时读取背包 GuildConfig.bonfireItem 当前数量 l，遍历 sendToFireCount 若 l==[c][1]=e 则 shift d=[c][0]=t 并 TipsCenter(langF(Lang.guild37, 5*d, 30*d))（即时提示行会总篝火值与个人行会贡献均为 d 倍）",
                sendIntoManor = "C37/58：Guild.sendIntoManor(t) 写 getBytes(58).writeInt(t)（4 字节 LE int mode：0=进入己方领地/返回己方领地，1=进入敌对行会领地）；调用点 GuildActPanel.gotoBtn→sendIntoManor(0)（已在本方领地时本地先 Tips「当前正在己方领地」）、GuildTerritoryNpcWin.sendGoToGuild、FireworkBossTipWin.onSure、OSATarget28TipsWin.onSure、Guild.doGuildTask 己方领地状态、GuildTaskNpcWin.onList（state0→sendIntoManor(1) 敌对任务；state1 现领地或异地→sendIntoManor(0)）",
                postGuildName = "S37/58：postGuildName 读 readString curFbGuildName 后 readDouble curFbGuildId，写入 iGuild.curFbGuildName/curFbGuildId；curFbGuildId==this.guildID 时 Tips(addColorG(Lang.guild38))「返回己方领地」，否则 Tips(langF(Lang.guild39, addColorR(curFbGuildName)))「进入XX行会领地」；GameMap.getSceneName 在 fbType==Guild && fubenID==GuildConfig.fbId(110001) 时返回着色的 curFbGuildName（己方绿色/他方红色）；Guild.setEfigyName 用 curFbGuildName 给 GuildConfig.monsterId[2] 雕像改名",
                postAllGuildName = "S37/56：postAllGuildName 读 int[3]{i,o,n}；i==1 清空 guildNameMap；随后读 n 对 (double guildId, string name) 写入 guildNameMap；i==o 时调用 updateRolesGuildName() 按各实体 EnProp.guildID 刷新 Role/cloneRole 的 guildName 并 updateTitle，返回 i==o；本服单包 i=o=1，C37/1 后有行会下发自身 1 条，进入行会领地时下发全部行会",
                sendVisitNPC = "C37/63：Guild.sendVisitNPC(t)=getBytes(63).writeDouble(t)（8 字节 LE double npcId）；调用点 GameLogic 点击 NPC 后若 GameMap.fubenID==GuildConfig.fbId(110001) 则 a.iGuild.sendVisitNPC(c.id)（c 为被点击 NPC 实体，id=configId）；Guild.openGuildNpcPanel(t) 打开 GuildTaskNpcWin 同时 sendVisitNPC(i[0])；主包 regNetMsg 列表无 S37/63 下行",
                sendPlantFlag = "C37/64：Guild.sendPlantFlag()→sendBaseProto(64) 空包；调用点 Guild.doGuildTask 仅当在 GuildConfig.fbId 行会领地内且 curFbGuildId!=guildID（敌方领地）、首个未完成敌对任务 state!=1 且 type==TaskType.emFightGuildFlag(271) 时，moveForward 到 GuildConfig.collection.pos 随机点后回调发送；主包无 S37/64 下行",
                sendTaskSweep = "C37/65：Guild.sendTaskSweep()→sendBaseProto(65) 空包；调用点 GuildActTaskItem.onSweep（item 为敌对任务 mission==1，sweepBtn 在 GuildConfig.sweepDay(8)<=GameServer.openDayAddOne 且 getHadFinishTaskLen(mission)<任务数 时显示）；主包无 S37/65 下行，扫荡结果只能经 S37/19/S37/20 任务更新体现；当前 9 项任务无任务型推进证据",
                guildWarehouse = "GuildWarehouseCC（模块 533159，sysId=PackageID.GuildWarehouse=64，与 Guild 37 号系统独立）：sendBaseProto(1)=sendWarehouseData（reqServerData 自动发 C64/1+C64/7，2 秒冷却 force=true 绕过）；regNetMsg(1 doWarehouseData/2 postRecords/3 doPushToWarehouse/4 doTakeOutItem/5 doRecycleItems/6 postUpdateInfos/7 doUpdateRecycleStates/11 doAutoRecycleState)；sendNoLimitBuyItem C64/6 由不限购格（handle=-1，getCurNoLimitBuyCfg 取 GuildDepotFirstConfig[buyTime+1] 或回退 buyMaxCfgId）点击且 isConsumeEnough(cost) 后发送；sendSetShowUpItem C64/9 写 int isShowUp；sendSetSingleGet C64/10 写 int isSingleStorage；sendSetAutoRecycle C64/11 写 int autoRecycle；sendSetRecycleStates C64/8 写 int count + count×(GuildDepotItemConfig[itemId].index, state)；S64/1 flag==0 时客户端清空 itemDataDict/itemNum，随后读 count×GuildWarehouseItemData(double handle,int configID,int count)；S64/6 读 int[3] buyTime/isShowUp/isSingleStorage；S64/7 读 count×(int key,double bits) 还原 recycleChbMap；S64/11 读 int autoRecycle；r184 补齐存取销毁：sendPushToWarehouse(t,e)=getBytes(3).writeDouble(t)+writeInt(e)（GuildWarehouseBagIcon 双击 e.uid、单击 isSingleStorage 时 e.handle）；S64/3 doPushToWarehouse 调 addItem(t)：先 readDouble handle，若 itemDataDict[handle] 已存在则 readInts(2)[1] 更新 count，否则 GuildWarehouseItemData.parser 读 int[2](configID,count)；sendTakeOutItem(t,e) 本地校验 !iBag.isFull(!0)、itemDataDict[t]、GuildDepotItemConfig[o].mainLand（iSubRoles.mainLandLv<mainLand 提示 langF(Lang.guild61,WorldMapConfig[mainLand].btnText)）、isConsumeEnough(n.costs,!0) 后 getBytes(4).writeDouble(t)+writeInt(e)；S64/4 doTakeOutItem 读 double handle+int count 后无条件 delItem(handle)；sendRecycle 无选中提示 Lang.guild62，有选中弹 ComWarnWin Lang.guild63 确认后 sendRecycleToServer(handles)=getBytes(5).writeInt(len)+len×writeDouble(handle)；S64/5 doRecycleItems 读 int count+count×double handle 并逐个 delItem（不存在忽略）；GuildWarehouseRecordData(805557) 读 int[2](optType,itemId)+double time+string name+int count，getEventStr 按 0/1/2 取 Lang.guild59/58/69；GuildOffice(601085) MEMBER=0/JINGYING=1/TANGZHU=2/HUFA=3/ZHANGLAO=4/FUBANGZHU=5/BANGZHU=6，GuildWarehousePanel btnRecycle.visible=myOffice>MEMBER(0)；r183/r184 未登录线上抓包，审计依据为本地 1460 配置与主包模块 533159/923954/805557/305765/468229/830336/601085/462848"
            },
            onlineBasis = "本地 1460 decoded-config：GuildConfig（guildNameRule/guildNameCost=270009×1/guildNameReviewRule/changeNoticeDay/chatLv=40/impeachCost=10000/impeachTime[0..5]=259200）、GuildCreateConfig（1级 vipLv0 level1 award0 itemCost 300003×1；2级 vipLv4 level2 award5000 itemCost 货币5×1）、LanguageConfig BuildGuild3「充值达到$$元才可创建行会」/BuildGuild4「请勿频繁创建行会，冷却时间$$秒」、主包模块 72250 Guild（构造 bgRecTime=0/bgNeedRch=0；regNetMsg(66,postBuildGuildCond)；sendBuildGuildCond=sendInts(66,selectLevel)；postBuildGuildCond=readInts(2) 写 bgRecTime/bgNeedRch）与 GuildBuildPanel（模块 363089，GuildBuildWin 打开时自动 sendBuildGuildCond(this.selectLevel=1)；onTap 依次校验系统emoji/VIP/名称非空/bgNeedRch 对 toRMB(Recharge.realRecharge)/timeDiff(bgRecTime)/isConsumeEnough(GuildCreateConfig[selectLevel].itemCost)/RoleMgr.checkName 后 showComWarn 确认 C37/4；onBuildTime 每秒检查 timeDiff(bgRecTime)<=0 移除计时器；GameServer.timeDiff(t)=turnMs(t-utc8ZoneOffsetSec)-serverTime 剩余秒）、MoneyConfig[33]=灵符（MoneyConst.sponsor=33）、GuildCreateConfig、GuildLevelConfig、GuildCommonSkillConfig、GuildDonateConfig、GuildDonRewardConfig（1..4 档 value=500/1250/2500/4000、reward=货币5 行会贡献 50/50/100/200；MoneyConfig[5]=行会贡献）、GuildDepotItemConfig（未接入行会商店）、ChatConstConfig（chatCd=3/chatListLimit=100/saveChatListSize=50/channels 含行会 3）、ChatChannelConfig[3]（行会/chat_channel=3/ChatGuildPanel）、LanguageConfig（guild3 禅让确认、guild8/guild9 弹劾消耗与离线要求、guild40..56 管理记录文案、tip10 灵符不足、shopType_5=灵符商店）、GuildTaskConfig（行会任务 9 条：id1 type405 财神日签 target1 ybTotal 灵符33×88888 dayType1、id2..9 type406 官职达到太史/司马/将军/都督/丞相/皇帝/仙王/神王 target3/6/9/10/11/12/13/14 ybTotal5000/10000/50000/50000/80000/100000/200000/400000、redBagMin/Max=20、mission=1、id2..9 isShow=1、awardList 空）、EnnoblementUpConfig/OfficeHelper（最高已激活官职 1..16；本地 1460 官职系统）、FortuneSignStateInfo/活动 899 财神日签当日抽签事实；主包模块 72250 Guild（sendDemise C37/10、sendChangeOffice C37/9、sendManageList C37/22、sendMsg C37/26、sendGetGuildTask C37/19、sendGetTaskAward C37/21、parserManage 等）、模块 155310 GuildMemberInfo（isOnline/downTime）、模块 8019519 GuildMemberItem2Render（帮主对副帮主显示禅让→sendChangeOffice(target,6)）、模块 10903753 RoleMiniMenu case15 禅让/case16 弹劾（createSponsor=33×impeachCost、impeachTime[myOffice]、turnMs(downTime) 离线天数、isConsumeEnough→sendDemise）、模块 333969 GuildManagePanel、模块 175922 GuildTaskInfo、模块 988572 GuildRedBagCC（C37/69/C37/70/S37/69/70/71/72/73/74）、模块 748660 GuildRedBagData、模块 628284 GuildTaskRedBagPanel、模块 989696 GuildMyRedBagItem、模块 393969 GuildRedBagDetailItem、GuildActTaskPanel/GuildActTaskItem（行会任务面板 state 0 前往/1 领取/2 已完成）、模块 72250 checkFinishTask（taskInfoList state==2）；行会宝库/每日密卷（本轮 r158）：GuildConfig.guildActRewardTime=[6,7]、guildActRewardItem=10059、HelpInfoConfig[90]（每日宝库密卷按当天零点职位状态：会长4/副会长3/长老护法堂主2/精英成员1；周末打乱顺序开启奖励抽取；行会宝库每周一0:00清空）、GuildTreasurePoolConfig（2 池：sysId1 openDay1 guildLv1、sysId2 openDay30 guildLv1，各 5 项 rate=1151：货币5×1000/道具300006×20/280202×1/360005×1/360004×1）、GuilDailyRewardConfig（0..6 档 cnt=1 weekCnt=1/1/2/2/2/3/4 item 10059×1/1/2/2/2/3/4）、主包模块 722823 GuildTreasuryPanel、137021 GuildTreasuryItem、739471 TreasuryRewardData、72250 Guild.postTreasureData/postTreasuryTimes/postGetFareTimes/getMinimumReward/isTreasuryTime/sendTreasury/sendGetFare；线上 9377 只读探针（2026-12-22 13:15 +08，CDP 9237 仅 Runtime.evaluate 无点击无写入，保存 online-9377-treasury-probe-20261222.json）：ItemConfig[10059]=NO_ROW（线上 ItemConfig 25906 键也无 10059，与本地 25905 键一致缺该道具）、GuildConfig.guildActRewardItem=10059、guildActRewardTime=[6,7]、GuildTreasurePoolConfig 2 池 5 项 rate=1151 与 GuilDailyRewardConfig 7 档与本地完全一致、HelpInfoConfig[90] 存在、GuildTreasuryPanel 与 iGuild.sendTreasury/sendGetFare/getMinimumReward/isTreasuryTime 均为 function；线上采集账号当前行会状态 iGuild.guildID=3270300001 guildLv=1 treasuryData=[] treasuryTimes=0 fareTimes=1 fareJob=0（成员档）isTreasuryTime=false（周二）minimumReward=[]；线上只读未抓 C37/60/C37/62 回包与宝库密卷存储方式；本轮 r180 线上只读探针（CDP 9237 仅 Runtime.evaluate 只读，2026-12-23 04:07 +08，analysis/9377/guild-bonfire-r180-20261223/online-readonly-probe.json）：账号 3820568 当前行会「骷髅殿」guildID=3270300001/myOffice=0/members=43/hall=[1,0,0,0]，iGuild.fireDic={fireLvl:0,fireVal:0}/sendToFireCount=[]，GuildConfig bonfireItem=200060/bonfireValue=5/bonfirecount=10/bonfireReward=货币5×30/bonfirecaution={1:[0,10],60:[7000,100]} 与本地一致，iGuild.sendToFire/postUpdateFire 均为 function，背包 200060 handles=0；本地 1460 decoded-config 同配置、LanguageConfig.guild37「行会总篝火值 +$$ 个人行会贡献 +$$」、MoneyConfig[5]=行会贡献、ItemConfig[200060]=【十八大陆】火龙之心々63阶（useArg=0）；主包模块 72250 Guild：sendToFire(t,e)=getBytes(30).writeShort(t)+sendToFireCount.push([t,e])，postUpdateFire(t)=readInts(2) 写 fireDic，fireLvl/fireVal 变化时以当前背包 bonfireItem 数量 l==sendToFireCount[c][1] 匹配并 TipsCenter(langF(guild37,5*d,30*d))，除该处外主包无 sendToFire 调用点/fireDic 其他消费；r181 行会领地依据：本地 GuildConfig.fbId=110001/collection={monster:50004,pos:[[58,45],[38,27],[30,59],[114,121],[71,73]]}/monsterId=[59,61,50003]/guildActRewardTime=[6,7]/guildRecommendOpenDay=1，InstanceConfig[110001]={type:2,fbid:110001,scenes:[110001],name:行会领地,attackMode:3,isPublic:1}，ScenesConfig[110001]={sceneName:行会领地,mapfilename:map10098,transferLimit:1,cond:[[{type:21,limit:[{id:14,type:>=,value:40}]}]]}，ScenesAreaConfig[110001].born[0]={posX:71,posY:66}、6 个 NPC 70115-70120，LanguageConfig.guild38「返回己方领地」/guild39「进入$$行会领地」；地图覆盖报告 110001/110001 born(71,66) 可通行、blockers「副本类型 2 需要专用进入及结算流程」；主包模块 72250 Guild：sendIntoManor(t)=getBytes(58).writeInt(t)、postGuildName(S37/58)=readString curFbGuildName+readDouble curFbGuildId 并按 curFbGuildId==guildID 提示 guild38/guild39、postAllGuildName(S37/56)=readInts(3){i,o,n}+n×(double,string) 写 guildNameMap（i==1 清空、i==o 调 updateRolesGuildName）、GameMap.getSceneName 在 fbType==Guild && fubenID==GuildConfig.fbId 显示 curFbGuildName（己方绿/他方红）；线上只读探针（CDP 9237 Runtime.evaluate，analysis/9377/guild-manor-r181-20261223/online-readonly-probe.json）：账号 3820568 行会「骷髅殿」guildID=3270300001/curFbGuildName 为空/curFbGuildId=0/guildNameMap={3270300001}/GuildConfig.fbId=110001/collection/monsterId/guildActRewardTime 与本地一致/guild38=返回己方领地/guild39=进入$$行会领地/sendIntoManor+postGuildName+postAllGuildName 均为 function；未登录线上、未点击/写入线上；r182 行会领地协议依据：本地 1460 decoded-config GuildConfig.sweepDay=8/fbId=110001/collection={monster:50004,pos:[[58,45],[38,27],[30,59],[114,121],[71,73]]}/monsterId=[59,61,50003]/guildActNpcId=[90004,70317]；ScenesAreaConfig[110001].npc 6 个 70115-70120（pos 40,105/52,46/54,69/58,44/104,104/121,117）与 born 6 点；GuildTaskConfig 9 项（id1 type405、id2..9 type406，均 mission=1，无 emFightGuildFlag(271)/Destroy(272)/Travel(273)/DonateCnt(274)/JoinLeader(275) 任务，无 npcId/npcDialogId 配置）；主包模块 72250 Guild：sendVisitNPC(t)=getBytes(63).writeDouble(t)（8 字节 LE）、sendPlantFlag()=sendBaseProto(64)、sendTaskSweep()=sendBaseProto(65)，regNetMsg 1..76 列表无 63/64/65 下行；GameLogic 点击 NPC 后仅当 GameMap.fubenID==GuildConfig.fbId 发 sendVisitNPC(c.id)；Guild.openGuildNpcPanel 发 sendVisitNPC(i[0])；Guild.doGuildTask 仅当在行会领地且 curFbGuildId!=guildID、未完成敌对任务 type=emFightGuildFlag(271) 时移动至 collection.pos 随机点后回调 sendPlantFlag；GuildActTaskItem.onSweep 在 sweepBtn 显示（mission==1、sweepDay<=openDayAddOne、已完成<任务数）时调用 sendTaskSweep；线上只读探针（CDP 9237 Runtime.evaluate，analysis/9377/guild-manor-proto-r182-20261223/online-readonly-probe.json）：账号 3820568 行会「骷髅殿」guildID=3270300001/curFbGuildName 空/curFbGuildId 0/地图 400042 fbType 0，GuildConfig.sweepDay=8/fbId=110001/collection/monsterId/guildActRewardTime/guildActNpcId 与本地一致，GuildTaskConfig 9 项同本地（均 type405/406 mission=1 无 npcId/npcDialogId），taskInfoList 9 项（taskId2 state=2，finished=1，rivalry id1 type405），serverOpenDay=5/openDayAddOne=6（<sweepDay 8），sendPlantFlag/sendVisitNPC/sendTaskSweep 均为 function；未点击/写入线上；r183 行会仓库依据（详见 config.warehouse.onlineBasis）：GuildDepotBaseconfig={buyMaxCfgId:15,limit:999,minGridNum:20,scoreId:69}、GuildDepotFirstConfig 15 档（cost=货币69 行会积分 10,000,000×2^(n-1)，rewards=货币33 灵符 200000）、GuildDepotItemConfig 648 项 index 1..648、GuildDepotRecycleConfig tab1 17 组，MoneyConfig[69]=行会积分、[33]=灵符，主包模块 533159 GuildWarehouseCC（sysId=PackageID.GuildWarehouse=64；S64/1/2/6/7/11 与 C64/1/2/3/4/5/6/7/8/9/10/11 编解码、GuildWarehousePanel.open→reqServerData C64/1+C64/7、首购不限购格点击→C64/6、回收窗口自动回收→C64/11、回收勾选→C64/8）、数据类 923954 GuildWarehouseItemData 与 805557 GuildWarehouseRecordData，未登录线上/未做 CDP 探针；r184 行会仓库存取销毁依据（详见 config.warehouse.onlineBasis）：GuildDepotItemConfig 648 项全部为 EquipConfig 装备（overlay=1）、mainLand 全部=7、costs=[货币69 行会积分 10..500]（index1=1000551 costs=20、index33=1000591 costs=60、index34=1000592 costs=60）；WorldMapConfig[7].btnText=第7大陆；主包模块 533159 GuildWarehouseCC sendPushToWarehouse(double handle+int count)/sendTakeOutItem(double handle+int count)/sendRecycleToServer(int count+count×double handle) 与 doPushToWarehouse/doTakeOutItem/doRecycleItems 消费逻辑、GuildWarehouseBagIcon(305765)/GuildWarehouseIcon(468229)/GuildWarehouseRecycleWin(830336)/GuildWarehousePanel(btnRecycle.visible=myOffice>GuildOffice.MEMBER=0)/GuildOffice(601085)/ItemData(462848 handle=uid)；未登录线上/未做 CDP 探针",
            notImplemented = new[]
            {
                "行会仓库 64 号系统 C64/1/2/3/4/5/6/7/8/9/10/11 已接入（r183 基础协议 + r184 存取销毁与公共存储：仓库数据 S64/1 返回行会公共仓库全部物品(flag=0,count,count×(double handle,int configID,int count))并在 C64/1 后补发 S64/6/S64/11；记录 S64/2 返回公共操作记录(optType 0 取出/1 存放/2 删除，每行会保留最近 200 条)；C64/3 存入校验主背包未穿戴/数量/非绑定/ItemId∈GuildDepotItemConfig 648 项/容量<limit 999，事务扣背包并写公共物品/属性/optType=1 记录，广播 S64/3；C64/4 取出校验仓内物品/数量/mainLand=7 大陆等级(MainlandHelper.DailyMainLandLevel)/配置 costs，事务扣货币69 行会积分并返还完整实例（重新分配 UID、保留属性/绑定/星数/投保等），广播 S64/4 与部分取出剩余 S64/3；C64/5 批量销毁校验 count 1..limit 与操作者 myOffice>MEMBER(0)（普通成员拒绝），去重删除存在物品与属性行并写 optType=2 记录，广播 S64/5 实际删除集合，不返还任何物品/货币；C64/6 首购特惠 15 档；C64/8 回收偏好位图；C64/9/10/11 显示/存储/自动回收设置）；限制：设置项/buyTime/回收偏好仍按角色个人 Counters 持久化（原服是否行会共享未抓包）；记录上限 200 与记录时间服务器 UTC Unix 秒为本地实现；销毁仅删除不返还；未登录线上 9377 抓包（无 CDP 探针），未做真实鼠标点击/截图；测试仅 testuser01/testuser02 单页顺序操作，未测并发/多行会隔离/记录 200 条裁剪边界/非空装备属性行往返",
                "行会领地协议 C37/63 sendVisitNPC、C37/64 sendPlantFlag、C37/65 sendTaskSweep 已接入（r182：63 读 8 字节 LE double npcId 并校验整数/已入会/当前在行会领地 fbId=110001/属于 ScenesAreaConfig[110001] 6 个 NPC 70115-70120；64 空包校验已入会/在行会领地/会话最近进入领地归属为敌对行会；65 空包校验已入会/个人开服日>=GuildConfig.sweepDay(8)，开放时仅受理并重发 S37/19 任务列表不臆造任务推进；三者成功均写日志 r182 C37/63/64/65 并更新会话 LastNpcId/PlantCount/SweepCount）；限制：客户端主包无 S37/63/64/65 下行回包，仅以真实 iGuild.sendVisitNPC/sendPlantFlag/sendTaskSweep 调用与服务端日志/提示验证；本地 GuildTaskConfig 与线上只读探针一致仅 9 项 type405/406 任务，无 emFightGuildFlag(271)/emFightGuildTravel(273)/emFightGuildDestroy(272)/emGuildDonateCnt(274)/emJoinGuildLeaderCnt(275) 配置，故访问 NPC 不推进任务、插旗不推进任务且不发放奖励；C37/65 在个人开服日>=8 时仅受理并刷新 S37/19，扫荡推进/奖励无原服证据未实现；行会领地内未生成 NPC/怪物/采集物/雕像实体（客户端静态 NPC 由 ScenesAreaConfig 创建但服务端无对应实体交互）；未抓原服 C37/63/64/65 回包；未做真实鼠标坐标点击/截图",
                "行会领地进入 C37/58 与 S37/58/S37/56 已实现（r181：C37/58 读 4 字节 LE int mode，校验已入会与 0/1，mode=0 目标为己方行会（已在己方行会领地再次 mode=0 拒绝「当前正在己方领地。」；会话内记录最近进入领地归属，从敌对行会领地 mode=0 可重进返回己方领地，登录/重连新会话无记录按己方处理），mode=1 目标为 GuildList 中 GuildId 升序首个非己方行会（无则拒绝「暂无可进入的其他行会领地。」）；经专属入口 TransferSceneAsync 切到 GuildConfig.fbId=110001 行会领地副本 110001/110001（born0 71,66），成功后下发 S37/56 全部行会名映射与 S37/58 postGuildName(string 行会名+double 行会编号)，客户端按是否己方提示 guild38/guild39 并用于行会领地场景名着色；C37/1 有行会时另下发仅含自身行会的 S37/56 对齐线上只读探针 guildNameMap 含自己 guildID）；限制：未登录抓原服 C37/58/S37/58/S37/56 回包，仅 CDP 9237 Runtime.evaluate 只读探针；本地无行会战/领地归属指定系统，mode=1 敌会选择为本地实现（GuildList 中 GuildId 升序首个非己方行会）；当前所在领地归属仅存会话内存（不落库），已在己方领地再次 mode=0 拒绝、从敌对领地 mode=0 可重进返回己方领地，登录/重连新会话无记录按己方处理；行会领地内插旗 C37/64、访问 NPC C37/63、任务扫荡 C37/65 已由 r182 接入协议但领地雕像/采集物/任务型怪物与任务推进未实现；未做真实鼠标坐标点击/截图",
                "行会篝火 C37/30/S37/30 与 S37/1 fireVal 已实现（r180：C37/30 读 2 字节 LE short count，校验已入会与 1..bonfirecount(10)，角色事务扣 bonfireItem(200060)×count 并发 bonfireReward（货币5×30×count）；Gate 内 BurnBonfire 累加 FireVal += bonfireValue(5)×count、成员三贡献各 +30×count，FireLvl 无等级推导证据保持 0；回广播 S37/30 int[2](FireLvl,FireVal) 且 S37/1 postUpdateFire 读持久化 FireLvl/FireVal；GuildPublicInfo_Guilds 新增 FireLvl/FireVal 列自动迁移）；限制：fireLvl 语义/bonfirecaution 消费未证保持 0；客户端主包无 sendToFire UI 调用点，仅以真实 g.sendToFire(t,e) 验证协议与 postUpdateFire 提示匹配；未抓原服 C37/30 回包（线上只读探针 fireDic 0/0、配置/函数一致）",
                "行会创建条件 C37/66/S37/66 已实现（r179：C37/66 读 1 个 LE int selectLevel 并回 S37/66 int[2] bgRecTime/bgNeedRch；GuildBuildWin 打开自动发送 C37/66，默认 0/0 对齐双端主包 Guild 构造默认；测试进程 WEBGAME_GUILD_BUILD_REC_TIME/WEBGAME_GUILD_BUILD_NEED_RCH 环境变量模拟非默认冷却截止时间戳与累计充值门槛，验证 GuildBuildPanel.onTap 充值/冷却拦截与 onBuildTime 倒计时消费）；本地未接入外部 PHP 创建行会限制后台与真实充值累计（不伪造充值），非默认条件值仅测试进程环境变量生效，服务端 C37/4 本地创建规则未改；未登录线上 9377 抓 C37/66 回包",
                "行会入会申请设置 C37/28/S37/28 已实现（r178：isAuto/attrLimit 写入 GuildPublicInfo_Guilds 持久化、S37/28 回包并向同会在线成员广播、S37/1/S37/3 同源、仅 Office>=5 可改、attrLimit 只接受 GuildConfig.applyLvArr 60/70/80/90、isAuto=1 新申请自动同意直接入会/满员退回申请列表）；客户端 GuildApplyListWin 通过 openWin 后直接调用 checkBoxs/dropDown 回调与原生 sendAddGuildLimit 验证，未做真实鼠标坐标点击/截图；未登录线上 9377 抓 C37/28 回包核对原服自动同意语义（依据本地 GuildConfig.applyLvArr/主包 GuildApplyListWin/doAddGuildLimit 与既有 isAuto「自动同意入会申请」字段注释）",
                "行会捐献累计奖励领取 C37/32/S37/32 已实现（4 档位图与红点 getDonateCountRed 可消费）；客户端主包仅定义 sendGetDonateData(t)=sendInts(32,t)，未发现调用按钮，未做原生领取按钮鼠标点击",
                "行会任务 C37/19/S37/19/S37/20/C37/21 已实现（type405 财神日签每日/type406 官职达标 8 档；领取下发 S37/73 待发红包资格）；行会红包 C37/69/C37/70/S37/69/S37/70/S37/73/S37/74 已实现（进程内 GuildRedBagStore；S37/71 过期移除与 S37/72 addUpMoney 未推送，红包过期时长未对原服取证故 EndTime=0）；剩余行会领地任务型（GuildTaskConfig 未配置的 type emFightGuildFlag/emFightGuildTravel/emFightGuildDestroy/emGuildDonateCnt/emJoinGuildLeaderCnt，本地与线上只读探针均 9 项 type405/406 无该类型任务；依赖行会领地 fbId=110001 的入口 C37/58 与 S37/58/S37/56 已由 r181 接入，插旗 C37/64/访问 NPC C37/63/任务扫荡 C37/65 协议已由 r182 接入但无对应任务配置，故不推进任务/不发放奖励）",
                "行会管理记录未接入事件（客户端 parserManage type 6 行会副本首通/9 行会商店获得/10 行会强盗击杀/12-13 结盟/14-16 联盟与宣战未产生记录）",
                "行会改名 SDK 敏感词审核（r177：S37/75 phpNotice/phpCreatePlayerLv/phpCreateMoney 与 S37/76 phpChangeName/changeNameReviewing 审核字段已在 C37/1 响应后主动下发，默认 (1,0,0)/(0,1) 对齐双端主包 Guild 构造默认值，复现客户端公告/创建行会/改名入口消费；外部 PHP 敏感词审核后台与审核队列未接入（SDK.checkUnion 无 window.checkUnion 回调），默认 phpChangeName=0 直接走本地 C37/31 改名、phpNotice=1 公告可改、创建门槛 0；仅测试进程 WEBGAME_GUILD_PHP_* 环境变量可模拟非默认字段验证入口消费）",
                "行会聊天敏感词服务端审核、@ 提及专用提示、语音/表情码校验与行会仓库提示 GuildChatType.enGuildChatDepotTips(3)（客户端 msgSecCheck 在外层，本地只做普通文本规则）",
                "行会宝库 C37/60/S37/60/S37/61 与每日宝库密卷 C37/62/S37/62 已实现（GuildTreasurePoolConfig 2 池/GuilDailyRewardConfig 7 档/HelpInfoConfig[90]；进程内 GuildTreasuryStore 按周清空、重启清空；周末开放/2^times 消耗/奖池随机不重复/以当日首次访问时职位快照为 fareJob 均据本地与线上配置及主包消费逻辑实现；宝库密卷 10059 在线上与本地 ItemConfig 均 NO_ROW，本地以 Counters guild-treasury:seal 虚拟余额实现，未作为背包道具；未抓原服 C37/60/C37/62 回包，未做原生面板真实鼠标点击）",
                "行会战/联盟/商店/图腾/行会副本等扩展玩法（禅让/弹劾在行会战期间锁定文字 Lang.guild1 未接入行会战状态；行会红包已由 GuildRedBagStore 接入；行会宝库/密卷已接入；行会仓库 C64/1/2/3/4/5/6/7/8/9/10/11 r183+r184 已接入（含存入/取出/批量销毁与公共物品/属性/记录存储）；仍缺行会战/联盟/行会商店/图腾/行会副本/跨服/PK（行会领地进入 C37/58 与 S37/58/S37/56 已由 r181 接入；领地内 C37/63 访问 NPC/C37/64 插旗/C37/65 任务扫荡协议已由 r182 接入，但无行会战/领地归属与任务型配置））",
                "成员战力 Power 与申请 Attack 已接入真实 RoleAttrHelper.GetPower 并按在线快照同步（r174，创建/申请/审批/上线/断线/C37/2/C37/7/C37/10 刷新并落库）；剩余 VIP 等级与月卡标记：本地未实现 VIP 真实等级判定与月卡购买/到期系统，GuildMemberInfo.vipLevel/monthCard 保持 0 不伪造；离线成员保留最后一次在线/下线同步战力（离线期间角色不可登录变更，无需后台回算）"
            },
            verification = "analysis/9377/guild-warehouse-storage-r184-verification-20261223.json"
        };
    }
}
