using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>国战个人事实与固定配置业务条件。</summary>
internal static partial class CountryWarHelper
{
    /// <summary>为当前赛期建立个人事实，历史共享日志保留供服务器重建。</summary>
    /// <param name="role">候选角色。</param><param name="config">本服配置。</param><returns>当前可修改状态。</returns>
    public static CountryWarStateInfo Prepare(RoleInfo role, GameConfig config)
    {
        int season = Phase(role, config).Season;
        if (season <= 0) throw new GameplayException("国战赛程尚未开始。");
        if (role.Game.CountryWar.Season != season)
            role.Game.CountryWar = new CountryWarStateInfo { Season = season,
                Events = role.Game.CountryWar.Events.Select(value => value.Clone()).ToList(),
                Projections = role.Game.CountryWar.Projections.Select(value => value.Clone()).ToList() };
        return role.Game.CountryWar;
    }

    /// <summary>读取当前赛期个人事实，查询不修改角色。</summary>
    /// <param name="role">权威角色。</param><param name="config">本服配置。</param><returns>当前赛期状态。</returns>
    public static CountryWarStateInfo Current(RoleInfo role, GameConfig config) =>
        role.Game.CountryWar.Season == Phase(role, config).Season ? role.Game.CountryWar : new CountryWarStateInfo { Season = Phase(role, config).Season };

    /// <summary>按固定报名条件登记剧本，报名奖励同次保存且不可重复领取。</summary>
    /// <param name="role">候选角色。</param><param name="config">配置。</param><param name="story">剧本编号。</param>
    public static void Apply(RoleInfo role, GameConfig config, int story)
    {
        var phase = Phase(role, config);
        if (phase.Phase != 1) throw new GameplayException("当前不在国战报名阶段。");
        GameplayConditionHelper.Require(role, config, Prop(config.Table("NationalWarBaseConfig"), "signUpCond"));
        JsonElement schedule = Row(config, "NationalWarTimeConfig", phase.Season);
        JsonElement allowed = Prop(schedule, "openStory");
        if (story <= 0 || allowed.ValueKind != JsonValueKind.Array || !allowed.EnumerateArray().Any(value => value.GetInt32() == story))
            throw new GameplayException("国战剧本未开放。");
        CountryWarStateInfo state = Prepare(role, config);
        if (state.Story != 0)
        {
            if (state.Story != story) throw new GameplayException("报名后不能更换国战剧本。");
            return;
        }
        RewardHelper.Apply(role, config, RewardHelper.Read(Prop(Row(config, "NationalWarStoryConfig", story), "applyRewards")));
        state.Story = story;
    }

    /// <summary>登记手动阵营选择意图，最终人数边界由共享提交门复核。</summary>
    /// <param name="role">候选角色。</param><param name="config">配置。</param><param name="camp">阵营编号。</param>
    public static void Choose(RoleInfo role, GameConfig config, int camp)
    {
        CountryWarStateInfo state = Prepare(role, config);
        if (Phase(role, config).Phase != 2 || state.Story == 0 || camp is < 1 or > 7)
            throw new GameplayException("当前不能选择国战阵营。");
        if (state.Camp != 0 && state.Camp != camp) throw new GameplayException("已经加入阵营，不能更换。");
        state.Camp = camp;
    }

    /// <summary>验证正在参加争夺期，不允许通过任意消息提前取得资格。</summary>
    /// <param name="role">角色。</param><param name="config">配置。</param><returns>已报名且有阵营的状态。</returns>
    public static CountryWarStateInfo RequireCapture(RoleInfo role, GameConfig config)
    {
        CountryWarStateInfo state = Prepare(role, config);
        if (Phase(role, config).Phase != 3 || state.Story == 0 || state.Camp == 0)
            throw new GameplayException("当前不具备国战争夺资格。");
        return state;
    }

    /// <summary>登记只有真实国战任务或战斗结算可调用的当日参与意图。</summary>
    /// <param name="role">当前独立角色候选。</param><param name="config">固定国战配置。</param>
    public static void RecordParticipation(RoleInfo role, GameConfig config)
    {
        CountryWarStateInfo state = RequireCapture(role, config);
        state.PendingParticipation = true;
    }

    /// <summary>读取常驻面板职业攻击上限作为玩法战力，排除所有临时Buff。</summary>
    /// <param name="role">已重算分层属性的角色。</param><returns>协议可精确表示的非负整数战力。</returns>
    public static long Power(RoleInfo role)
    {
        int attack = role.Job switch { 1 => 5, 2 => 7, 3 => 9, _ => 0 };
        double value = role.AttributeLayers.WithoutBuff.GetValueOrDefault(attack);
        if (!double.IsFinite(value) || value < 0 || value > BagHelper.MaximumExactInteger)
            throw new InvalidDataException("国战常驻战力无效。");
        return checked((long)Math.Truncate(value));
    }

    /// <summary>判断配置每日攻城时间窗。</summary>
    /// <param name="config">固定配置。</param><returns>当前位于允许夺城时段。</returns>
    public static bool CaptureTime(GameConfig config)
    {
        JsonElement windows = Prop(config.Table("NationalWarBaseConfig"), "warTime");
        TimeSpan now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).TimeOfDay;
        return windows.ValueKind == JsonValueKind.Array && windows.EnumerateArray().Any(value =>
        {
            string[] range = (value.GetString() ?? "").Split('-');
            return range.Length == 2 && TimeSpan.TryParse(range[0], CultureInfo.InvariantCulture, out TimeSpan from) &&
                TimeSpan.TryParse(range[1], CultureInfo.InvariantCulture, out TimeSpan to) && now >= from && now < to;
        });
    }

    /// <summary>读取国战某剧本地图标记。</summary>
    /// <param name="config">配置。</param><param name="story">剧本。</param><param name="fb">副本。</param>
    /// <returns>标记配置列表。</returns>
    public static IEnumerable<JsonElement> MapRows(GameConfig config, int story, int fb)
    {
        JsonElement rows = Prop(Row(config, "NationalWarMapConfig", story), fb.ToString(CultureInfo.InvariantCulture));
        return rows.ValueKind == JsonValueKind.Object ? rows.EnumerateObject().Select(value => value.Value).ToArray() : [];
    }

    /// <summary>读取某剧本的城池编号目录。</summary>
    /// <param name="config">配置。</param><param name="story">剧本。</param><returns>已配置城池列表。</returns>
    public static int[] Cities(GameConfig config, int story)
    {
        JsonElement rows = Row(config, "NationalWarMapConfig", story);
        return rows.ValueKind == JsonValueKind.Object ? rows.EnumerateObject().Select(value => int.Parse(value.Name, CultureInfo.InvariantCulture)).Order().ToArray() : [];
    }

    /// <summary>读取国战配置对象行。</summary>
    /// <param name="config">配置。</param><param name="table">表。</param><param name="id">行编号。</param><returns>配置行。</returns>
    public static JsonElement Row(GameConfig config, string table, int id) => Prop(config.Table(table), id.ToString(CultureInfo.InvariantCulture));
    /// <summary>读取可选对象字段。</summary><param name="value">对象。</param><param name="key">字段。</param><returns>字段值。</returns>
    public static JsonElement Prop(JsonElement value, string key) => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out JsonElement result) ? result : default;
    /// <summary>读取可选整数字段。</summary><param name="value">对象。</param><param name="key">字段。</param><returns>整数或零。</returns>
    public static int Int(JsonElement value, string key)
    {
        JsonElement field = Prop(value, key);
        return field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out int result) ? result : 0;
    }
}
