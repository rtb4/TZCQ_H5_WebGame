namespace WebGame.Server;

public sealed partial class NetworkEngine
{
    private static readonly object AccountGateProbeLock = new();
    private static string accountGateHolder = "空闲";
    private static long accountGateHeldSince;

    private static void MarkAccountGateHolder(string label)
    {
        lock (AccountGateProbeLock)
        {
            accountGateHolder = label;
            accountGateHeldSince = Environment.TickCount64;
        }
    }

    private static string DescribeAccountGateHolder()
    {
        lock (AccountGateProbeLock)
            return accountGateHolder.Length == 0 ? "空闲" :
                $"{accountGateHolder}（已持 {Environment.TickCount64 - accountGateHeldSince}ms）";
    }

    private static void ClearAccountGateHolder(string label)
    {
        lock (AccountGateProbeLock)
            if (accountGateHolder == label)
                accountGateHolder = "";
    }
}
