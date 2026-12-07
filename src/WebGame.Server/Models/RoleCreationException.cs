namespace WebGame.Server
{
    /// <summary>区分可预期的建角业务拒绝与数据库故障，不依赖异常文案映射协议。</summary>
    public sealed class RoleCreationException : Exception
    {
        /// <summary>客户端建角结果码：角色槽已满为 -11，角色名称重复为 -4。</summary>
        public int Ret { get; }

        /// <summary>保存明确的客户端结果码，并保留内部原因供受控诊断。</summary>
        /// <param name="ret">已确认的客户端建角结果码。</param>
        /// <param name="message">不包含原始 SQL 或认证秘密的业务说明。</param>
        /// <param name="innerException">可选的内部错误；不得直接发送给客户端。</param>
        public RoleCreationException(int ret, string message, Exception? innerException = null)
            : base(message, innerException)
        {
            Ret = ret;
        }
    }
}
