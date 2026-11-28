using System;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// 交易所账户（契约「拆账」）：钱包到达软上限之后，多出来的钱存在这里。
    ///
    /// 为什么需要它：CS2 的 <c>Game.City.PlayerMoney.money</c> 在 200 亿（2e10）附近有
    /// **游戏本体**的实际上限（不是本模组的 <see cref="MoneyChunking"/> 分块问题，也不是
    /// 存档字段问题 —— 分块写入早已改成 int 分批）。超过这条线的入账会被游戏吞掉，
    /// 本模组的交易盈亏 / 平仓回款都会凭空消失。
    ///
    /// 因此采用「拆账」：钱包只保留到 <see cref="SoftCap"/>（190 亿），
    /// 超出部分转入交易所账户（<see cref="ExchangeAccountData.Reserve"/>，long，无上限），
    /// 玩家总资产 = 钱包 + 交易所账户。支出时钱包不足则自动从交易所账户赎回补足。
    ///
    /// 注意：结构名不能叫 <c>ExchangeAccount</c> —— 那个名字已被「交易账户」
    /// （<c>Models.cs</c> 的 <c>ExchangeAccount</c>，含 Cash / Equity / 保证金）占用。
    /// </summary>
    [Serializable]
    public sealed class ExchangeAccountData
    {
        /// <summary>交易所账户余额（拆账后留在钱包之外的钱）。</summary>
        public long Reserve;

        /// <summary>累计从钱包转入交易所账户的金额（只增不减，流水口径）。</summary>
        public long TotalCredited;

        /// <summary>累计从交易所账户赎回补足钱包的金额（只增不减，流水口径）。</summary>
        public long TotalRedeemed;
    }

    /// <summary>
    /// 拆账算法（纯函数 + 常量，便于领域测试直接断言，不依赖游戏 ECS 程序集）。
    ///
    /// 口径：
    /// - 入账：钱包最多填到 <see cref="SoftCap"/>，差额进交易所账户；
    /// - 支出：先扣钱包，不足部分从交易所账户赎回补足；两边都不够时钱包允许变负
    ///   （与改动前完全一致 —— 交易所账户为 0 时本类必须**恒等**返回原金额）；
    /// - 所有金额都是 long，刻意不用 double：2e10 以上 double 的整数精度会先失效。
    /// </summary>
    public static class WalletLedger
    {
        /// <summary>钱包软上限 = 190 亿（1.9e10）。留 10 亿余量避开与游戏结算的时序竞争。</summary>
        public const long SoftCap = 19000000000L;

        /// <summary>游戏本体的实际上限（200 亿），仅用于注释与诊断，本模组不写入这个值。</summary>
        public const long GameMoneyLimit = 20000000000L;

        /// <summary>一次钱包收支的拆账结果。</summary>
        public struct Transfer
        {
            /// <summary>真正应写入 <c>PlayerMoney</c> 的增量（可能小于 <c>amount</c>）。</summary>
            public long WalletDelta;

            /// <summary>交易所账户的增量（正 = 转入，负 = 赎回）。</summary>
            public long ReserveDelta;
        }

        /// <summary>
        /// 计算一次钱包收支的拆账方案。
        /// </summary>
        /// <param name="wallet">当前钱包余额（可负：游戏本体支出可能把余额扣成负数）。</param>
        /// <param name="reserve">当前交易所账户余额（负值按 0 处理，防御坏档）。</param>
        /// <param name="amount">本次收支：正 = 入账，负 = 支出。</param>
        public static Transfer Plan(long wallet, long reserve, long amount)
        {
            if (reserve < 0L)
            {
                reserve = 0L;
            }

            Transfer transfer = new Transfer();
            if (amount == 0L)
            {
                return transfer;
            }

            // 用 decimal 做中间运算：SoftCap - wallet 在 wallet 接近 long.MinValue 时会溢出 long。
            if (amount > 0L)
            {
                decimal room = (decimal)SoftCap - wallet;
                if (room < 0m)
                {
                    room = 0m;
                }

                if (room > amount)
                {
                    room = amount;
                }

                transfer.WalletDelta = (long)room;
                transfer.ReserveDelta = amount - transfer.WalletDelta;
                return transfer;
            }

            // amount < 0：先扣钱包，不足再从交易所账户赎回。
            decimal needed = -(decimal)amount;
            if ((decimal)wallet >= needed)
            {
                // 钱包够付：与改动前完全一致（交易所账户为 0 时也走这里）。
                transfer.WalletDelta = amount;
                return transfer;
            }

            decimal shortfall = needed - wallet;
            decimal redeem = shortfall < reserve ? shortfall : reserve;
            if (redeem < 0m)
            {
                redeem = 0m;
            }

            transfer.ReserveDelta = -(long)redeem;
            // amount + redeem ∈ [amount, 0]，不会溢出 long。
            transfer.WalletDelta = (long)((decimal)amount + redeem);
            return transfer;
        }

        /// <summary>总资产 = 钱包 + 交易所账户（饱和到 long 边界，避免溢出成负数）。</summary>
        public static long Total(long wallet, long reserve)
        {
            if (reserve > 0L && wallet > long.MaxValue - reserve)
            {
                return long.MaxValue;
            }

            if (reserve < 0L && wallet < long.MinValue - reserve)
            {
                return long.MinValue;
            }

            return wallet + reserve;
        }
    }
}
