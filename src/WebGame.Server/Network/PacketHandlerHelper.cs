using Google.Protobuf;
using Google.Protobuf.Reflection;

namespace WebGame.Server;

/// <summary>按真实正文类型登记请求，集中执行认证阶段与协议边界检查。</summary>
public sealed partial class NetworkEngine
{
    private readonly Dictionary<int, PacketHandler> packetHandlers = [];

    /// <summary>请求可以执行的最早阶段；入游业务同时受存档冻结保护。</summary>
    private enum PacketStage { Authentication, Authenticated, InGame }

    /// <summary>保存启动时确定的阶段和正文处理入口，接入连接后不再修改。</summary>
    /// <param name="Stage">该请求需要的连接阶段。</param><param name="Handle">已绑定的正文处理委托。</param>
    /// <param name="OwnsAccountLocks">战斗入口自行按稳定顺序获取所有参与账号门，分发器不得预锁攻击者。</param>
    private sealed record PacketHandler(PacketStage Stage, Func<ClientSession, byte[], Task> Handle,
        bool OwnsAccountLocks = false);

    /// <summary>在启动推进循环前注册全部模块；重复路由直接阻止启动。</summary>
    private void RegisterHandlers()
    {
        RegisterLoginHandlers();
        RegisterRoleHandlers();
        RegisterMapHandlers();
        RegisterItemHandlers();
        RegisterStorageHandlers();
        RegisterSmeltHandlers();
        RegisterEquipHandlers();
        RegisterDressHandlers();
        RegisterTitleHandlers();
        RegisterExpHandlers();
        RegisterChatHandlers();
        RegisterTaskHandlers();
        RegisterCombatHandlers();
        RegisterPkHandlers();
        RegisterNoviceGiftHandlers();
        RegisterFiveElementsGiftHandlers();
        RegisterSkillHandlers();
        RegisterRecycleHandlers();
        RegisterRecycleSetHandlers();
        RegisterRebirthHandlers();
        RegisterTreatHandlers();
        RegisterDragonSoulHandlers();
        RegisterRechargeHandlers();
        RegisterHeavenTreasureHandlers();
        RegisterBeastAreaHandlers();
        RegisterDragonSonInlayHandlers();
        RegisterTwinAwakingHandlers();
        RegisterActivityHandlers();
        RegisterActivityType67RankHandlers();
        RegisterCollectionHandlers();
        RegisterSponsorHandlers();
        RegisterChampionGiftHandlers();
        RegisterChangeJobHandlers();
        RegisterPrivilegeTransferHandlers();
        RegisterCompoundHandlers();
        RegisterMainlandHandlers();
        RegisterDragonDungeonHandlers();
        RegisterShenlongPersonalHandlers();
        RegisterYaochiRewardPreviewHandlers();
        RegisterAscensionHandlers();
        RegisterRuneAscensionHandlers();
        RegisterStrongerWelfareHandlers();
        RegisterDragonTreasureRankHandlers();
        RegisterTaoistDemonHandlers();
        RegisterZyDivinationHandlers();
        RegisterStrongerGrowthHandlers();
        RegisterEquipEnhanceHandlers();
        RegisterStrongerTreasureMapHandlers();
        RegisterShopHandlers();
        RegisterPlatformRewardHandlers();
        RegisterAutoPlayHandlers();
        RegisterFbEntityInfoHandlers();
        RegisterKeyboardHandlers();
        RegisterMailHandlers();
        RegisterCountryWarPassHandlers();
        RegisterFirstAchievementHandlers();
        RegisterRecycleBagHandlers();
        RegisterCountryWarHandlers();
        RegisterCountryWarGeneralHandlers();
        RegisterAstrolabeHandlers();
        RegisterSwordWallHandlers();
        RegisterOfficeHandlers();
        RegisterBladeHandlers();
        RegisterRedPacketHandlers();
        RegisterRedPacketActivityHandlers();
        RegisterMarkSixHandlers();
        RegisterFlippingFunHandlers();
        RegisterFlyingSwordHandlers();
        RegisterFlyingSwordCombatHandlers();
        RegisterFuryHandlers();
        RegisterMineHandlers();
        RegisterLandGiftHandlers();
        RegisterMingWenHandlers();
        RegisterSilentFbHandlers();
        RegisterWelfareBossHandlers();
        RegisterSmiteTempleHandlers();
        RegisterLeichijindiHandlers();
        RegisterAscentPlatformHandlers();
        RegisterWarGodPeakHandlers();
        RegisterPushTowerHandlers();
        RegisterCrossPlayStateHandlers();
        RegisterGuildCrossBattleHandlers();
        RegisterDragonBlessingHandlers();
        RegisterCrossSpyHandlers();
        RegisterCrossSeekDragonHandlers();
        RegisterWuShenHandlers();
        RegisterStarryTrailHandlers();
        RegisterSwordTowerHandlers();
        RegisterReliveTreasureHandlers();
        RegisterSwordTowerCollectHandlers();
        RegisterHolyEquipDrawHandlers();
        RegisterHolyEquipMergeHandlers();
        RegisterOreHireHandlers();
        RegisterCrossBattlePassHandlers();
        RegisterAiAssistHandlers();
        RegisterGuildHandlers();
        RegisterRankingHandlers();
        RegisterFiveRegionHandlers();
        RegisterValhallaHandlers();
        RegisterSingleValhallaHandlers();
        RegisterContendersRivalryHandlers();
        RegisterAttackCitiesHandlers();
    }

    /// <summary>绑定真实生成的Protobuf类型，解析与校验通过后才调用强类型业务方法。</summary>
    /// <typeparam name="T">固定客户端对应的生成消息类型。</typeparam>
    /// <param name="system">系统号。</param><param name="message">消息号。</param>
    /// <param name="parser">该消息生成的Parser。</param><param name="handler">强类型处理方法。</param>
    /// <param name="stage">允许执行的连接阶段。</param>
    /// <param name="rejectUnknownFields">是否沿用该请求不接受额外字段的约束。</param>
    /// <param name="ownsAccountLocks">是否由处理器核对归属并按顺序获取多角色账号门。</param>
    private void RegisterProtobuf<T>(byte system, byte message, MessageParser<T> parser,
        Func<ClientSession, T, Task> handler, PacketStage stage = PacketStage.InGame,
        bool rejectUnknownFields = false, bool ownsAccountLocks = false) where T : IMessage<T>
    {
        RegisterBinary(system, message, (session, body) =>
        {
            T request = parser.ParseFrom(body);
            // 生成解析器会接受缺少required和重复标量，需保留原入口的严格校验。
            ValidateProtobufRequest(body, request.Descriptor, rejectUnknownFields);
            return handler(session, request);
        }, stage, ownsAccountLocks);
    }

    /// <summary>登记自定义二进制请求；正文布局由对应模块独立验证，不伪造Protobuf。</summary>
    /// <param name="system">系统号。</param><param name="message">消息号。</param>
    /// <param name="handler">固定正文格式处理方法。</param><param name="stage">允许执行的连接阶段。</param>
    /// <param name="ownsAccountLocks">是否由业务入口自行获取所需账号门；仅用于多角色战斗。</param>
    private void RegisterBinary(byte system, byte message, Func<ClientSession, byte[], Task> handler,
        PacketStage stage = PacketStage.InGame, bool ownsAccountLocks = false)
    {
        if (!packetHandlers.TryAdd((system << 8) | message, new PacketHandler(stage, handler, ownsAccountLocks)))
            throw new InvalidOperationException($"协议处理器重复注册：{system}/{message}。");
    }

    /// <summary>登记已确认无正文的自定义请求，拒绝把额外数据解释为空查询。</summary>
    /// <param name="system">系统号。</param><param name="message">消息号。</param>
    /// <param name="handler">无正文处理方法。</param><param name="stage">允许执行的连接阶段。</param>
    private void RegisterEmpty(byte system, byte message, Func<ClientSession, Task> handler,
        PacketStage stage = PacketStage.InGame) => RegisterBinary(system, message, (session, body) =>
        {
            RequireEmpty(body);
            return handler(session);
        }, stage);

    /// <summary>按真实描述符验证标量、独立或重复嵌套请求，保留必填和wire约束。</summary>
    /// <param name="body">原始Protobuf正文。</param><param name="descriptor">生成消息描述符。</param>
    /// <param name="rejectUnknownFields">是否拒绝未定义字段。</param>
    private static void ValidateProtobufRequest(byte[] body, MessageDescriptor descriptor, bool rejectUnknownFields)
    {
        HashSet<int> repeated = descriptor.Fields.InFieldNumberOrder().Where(field => field.IsRepeated)
            .Select(field => field.FieldNumber).ToHashSet();
        Dictionary<int, object> fields = PacketHelper.Read(body, repeated);
        if (rejectUnknownFields && fields.Keys.Any(number => descriptor.FindFieldByNumber(number) is null))
            throw new InvalidDataException("请求包含未知Protobuf字段。");
        foreach (FieldDescriptor field in descriptor.Fields.InFieldNumberOrder())
        {
            if (!fields.TryGetValue(field.FieldNumber, out object? value))
            {
                if (field.IsRequired)
                    throw new InvalidDataException($"请求缺少必需字段：{field.FullName}。");
                continue;
            }
            // 原生encode对太乙炉等数字列表逐项写出；保留每项wire校验，不将packed字节解释为数字。
            if (field.IsRepeated && field.FieldType is not (FieldType.Message or FieldType.Int32 or FieldType.Double))
                throw new InvalidOperationException($"尚未支持此重复请求字段：{field.FullName}。");
            IEnumerable<object> occurrences = field.IsRepeated ? (List<object>)value : new[] { value };
            foreach (object occurrence in occurrences)
            {
                // 每项独立验证，不信生成解析器合并后的身份或物品字段。
                Dictionary<int, object> single = new() { [field.FieldNumber] = occurrence };
                switch (field.FieldType)
                {
                    case FieldType.Int32:
                        _ = PacketHelper.Int(single, field.FieldNumber, required: true);
                        break;
                    case FieldType.Double:
                        _ = PacketHelper.Double(single, field.FieldNumber);
                        break;
                    case FieldType.String:
                        _ = PacketHelper.Text(single, field.FieldNumber, true);
                        break;
                    case FieldType.Message when occurrence is byte[] nested:
                        ValidateProtobufRequest(nested, field.MessageType, rejectUnknownFields);
                        break;
                    default:
                        throw new InvalidDataException($"请求字段类型不受支持或wire错误：{field.FullName}。");
                }
            }
        }
    }
}
