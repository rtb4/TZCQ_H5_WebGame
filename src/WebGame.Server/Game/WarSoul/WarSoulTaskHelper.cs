using System.Globalization;
using System.Text.Json;

namespace WebGame.Server;

/// <summary>
/// 献祭魔鼎/战意熔炉前置：系统任务 type402（合成指定配方）与系统 1095 的 taskLimitOr 开放条件。
/// </summary>
internal static class WarSoulTaskHelper
{
    /// <summary>OpenSystemConfig[1095] 献祭魔鼎（WarSoulFurnaceBaseConfig.sysOpenId）。</summary>
    public const int SystemId = 1095;

    /// <summary>SystemTypeTaskConfig[124]/[129] 的 type=402。</summary>
    public const int RecipeTaskType = 402;

    /// <summary>绝对进度事件：按真实 compound:{type}:{tab}:{index}:count 重算。</summary>
    public const string RecipeEventKind = "compound-recipe";

    /// <summary>param 编码：type*1000000 + tab*1000 + index（111001001=111/1/1，123001001=123/1/1）。</summary>
    private const int RecipeCodeBase = 1000000;

    /// <summary>解析合成配方编码，仅接受三段正整数。</summary>
    /// <param name="code">任务 param 原始整数。</param>
    /// <param name="type">合成族。</param>
    /// <param name="tab">二级页。</param>
    /// <param name="index">配方序号。</param>
    /// <returns>编码形状有效时为真。</returns>
    public static bool TryDecodeRecipe(int code, out int type, out int tab, out int index)
    {
        type = tab = index = 0;
        if (code <= 0)
            return false;
        type = code / RecipeCodeBase;
        int rest = code % RecipeCodeBase;
        tab = rest / 1000;
        index = rest % 1000;
        return type > 0 && tab > 0 && index > 0;
    }

    /// <summary>核对系统任务确为指向真实配方记录的 type402、target=1 任务。</summary>
    /// <param name="config">固定配置。</param>
    /// <param name="type">任务类型。</param>
    /// <param name="target">任务目标值。</param>
    /// <param name="raw">任务原始记录。</param>
    /// <returns>可执行合成配方任务时为真。</returns>
    public static bool IsRecipeTask(GameConfig config, int type, int target, JsonElement raw)
    {
        if (type != RecipeTaskType || target != 1)
            return false;
        if (!raw.TryGetProperty("param", out JsonElement param) || param.ValueKind != JsonValueKind.Array ||
            param.GetArrayLength() != 1 || !param[0].TryGetInt32(out int code) ||
            !TryDecodeRecipe(code, out int recipeType, out int tab, out int index))
            return false;
        return config.Table("ItemComposeCostConfig")
                   .TryGetProperty(recipeType.ToString(CultureInfo.InvariantCulture), out JsonElement tabs) &&
               tabs.TryGetProperty(tab.ToString(CultureInfo.InvariantCulture), out JsonElement recipes) &&
               recipes.TryGetProperty(index.ToString(CultureInfo.InvariantCulture), out JsonElement recipe) &&
               TaskConfigCache.Int(recipe, "comType") == recipeType;
    }

    /// <summary>按真实合成成功次数计算任务绝对进度（重复合成不虚增，已达目标即完成）。</summary>
    /// <param name="role">候选角色。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="task">已分类的 type402 任务。</param>
    /// <returns>0..target 的进度。</returns>
    public static int Progress(RoleInfo role, GameConfig config, TaskDefinition task)
    {
        if (!task.Raw.TryGetProperty("param", out JsonElement param) || param.ValueKind != JsonValueKind.Array ||
            param.GetArrayLength() != 1 || !param[0].TryGetInt32(out int code) ||
            !TryDecodeRecipe(code, out int type, out int tab, out int index))
            return 0;
        int count = role.Game.Counters.GetValueOrDefault($"compound:{type}:{tab}:{index}:count");
        return Math.Min(task.Target, Math.Max(0, count));
    }

    /// <summary>客户端 checkSysTaskLimitOr 语义：任一列出的系统任务已领取即满足。</summary>
    /// <param name="role">候选角色。</param>
    /// <param name="config">固定配置。</param>
    /// <param name="triples">taskType/index/id 三元组数组。</param>
    /// <returns>至少一项已领取时为真。</returns>
    public static bool AnyTaskReceived(RoleInfo role, GameConfig config, JsonElement triples)
    {
        if (triples.ValueKind != JsonValueKind.Array)
            return false;
        TaskConfigCache catalog = TaskConfigCache.For(config);
        foreach (JsonElement triple in triples.EnumerateArray())
        {
            if (triple.ValueKind != JsonValueKind.Array || triple.GetArrayLength() != 3)
                continue;
            string key = $"SystemTypeTaskConfig/{triple[0].GetInt32()}/{triple[1].GetInt32()}/{triple[2].GetInt32()}";
            if (catalog.Find(key) is not TaskDefinition task)
                continue;
            if (role.Game.Claims.Contains(TaskHelper.ClaimKey(task)) ||
                role.Game.Tasks.TryGetValue(task.Key, out TaskInfo? state) && state.State >= 2)
                return true;
        }
        return false;
    }
}
