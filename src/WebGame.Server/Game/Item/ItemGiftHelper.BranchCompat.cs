using System.Text.Json;

namespace WebGame.Server;

/// <summary>合并 local-20261222 分支新增的 awardPreview 展示箱解析。</summary>
internal static partial class ItemGiftHelper
{
    public static bool TryResolvePreview(GameConfig config, JsonElement entry,
        out ItemRandomRule? rule, out string reason)
    {
        rule = null;
        reason = "展示箱缺少可核对的awardPreview候选。";
        if (!entry.TryGetProperty("awardPreview", out JsonElement preview) ||
            preview.ValueKind != JsonValueKind.Array || preview.GetArrayLength() < 2)
            return false;
        RewardInfo[] candidates;
        try { candidates = ReadRewards(config, preview, 1); }
        catch (GameplayException exception)
        {
            reason = exception.Message;
            return false;
        }
        if (candidates.Length < 2 || candidates.Distinct().Count() != candidates.Length)
        {
            reason = "展示箱预览为空、只有一个候选或含重复候选。";
            return false;
        }
        rule = new ItemRandomRule(candidates, Enumerable.Repeat(1, candidates.Length).ToArray(),
            "按awardPreview完整候选等概率抽取一件。");
        reason = "";
        return true;
    }
}
