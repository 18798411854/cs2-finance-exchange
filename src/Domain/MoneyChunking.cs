using System;
using System.Collections.Generic;

namespace FinanceExchange.Domain
{
    /// <summary>
    /// 把 long 金额拆成若干 int 分块。
    /// CS2 的 <c>PlayerMoney.Add/Subtract</c> 只接受 <see cref="int"/>，而 <c>PlayerMoney.money</c>
    /// 是只读属性，直接写入不可行；单次传入超过 <see cref="int.MaxValue"/> 的金额会溢出
    /// （旧实现把 double 截断成 int，20 亿以上的资金就停止增长）。
    /// 这里集中实现分块算法，便于领域测试直接断言（不需要链接 CS2 的 ECS 程序集）。
    /// </summary>
    public static class MoneyChunking
    {
        /// <summary>每个分块允许的最大绝对值（= <see cref="int.MaxValue"/>）。</summary>
        public const long MaxChunk = int.MaxValue;

        /// <summary>把金额拆成 int 分块所需的分块数量；0 返回 0。</summary>
        public static int ChunkCount(long whole)
        {
            long magnitude = Abs(whole);
            if (magnitude == 0L)
            {
                return 0;
            }

            long count = magnitude / MaxChunk;
            if (magnitude % MaxChunk != 0L)
            {
                count += 1L;
            }

            return count > int.MaxValue ? int.MaxValue : (int)count;
        }

        /// <summary>
        /// 枚举分块：正数返回正块、负数返回负块、0 返回空序列。
        /// 每块绝对值不超过 <see cref="MaxChunk"/>，且所有块之和严格等于入参。
        /// </summary>
        public static IEnumerable<long> Chunks(long whole)
        {
            if (whole == 0L)
            {
                yield break;
            }

            bool negative = whole < 0L;
            long remaining = Abs(whole);

            while (remaining > 0L)
            {
                long chunk = remaining > MaxChunk ? MaxChunk : remaining;
                remaining -= chunk;
                yield return negative ? -chunk : chunk;
            }
        }

        /// <summary>把分块结果求和（供断言与自检使用）。</summary>
        public static long ChunkTotal(long whole)
        {
            long total = 0L;
            foreach (long chunk in Chunks(whole))
            {
                total += chunk;
            }

            return total;
        }

        private static long Abs(long value)
        {
            // long.MinValue 的绝对值溢出 long，按 long.MaxValue 处理（分块上限会截断，不影响正确性）。
            if (value == long.MinValue)
            {
                return long.MaxValue;
            }

            return value < 0L ? -value : value;
        }
    }
}
