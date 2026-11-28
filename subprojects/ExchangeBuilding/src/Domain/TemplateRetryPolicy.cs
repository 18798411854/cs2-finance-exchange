using System;

namespace ExchangeBuilding.Domain
{
    /// <summary>
    /// 模板探测失败的**重试与告警策略**（纯逻辑，离线可测）。
    ///
    /// 为什么需要：运行时系统每个 tick 都想确认 prefab 就绪；一旦失败，
    /// 如果照原样每帧打一条 WARN，日志会被刷爆（实测每 ~100ms 一条，几十秒上千条）。
    ///
    /// 规则：
    ///   * **告警只打一次**（同一个原因只报一次；原因变了才再报）；
    ///   * **重试退避**：5s → 10s → 20s → 30s（封顶），成功后 Reset。
    /// </summary>
    public sealed class TemplateRetryPolicy
    {
        /// <summary>首次重试间隔（帧）。60 帧 ≈ 1 秒。</summary>
        public const int kBaseRetryFrames = 300;

        /// <summary>最大重试间隔（帧）= 30 秒。</summary>
        public const int kMaxRetryFrames = 1800;

        private int m_Attempts;
        private string m_LastWarnedReason = string.Empty;

        /// <summary>已经失败了多少次（成功后会清零）。</summary>
        public int Attempts
        {
            get { return m_Attempts; }
        }

        public void Reset()
        {
            m_Attempts = 0;
            m_LastWarnedReason = string.Empty;
        }

        /// <summary>
        /// 这个原因是否应该打 WARN。**同一个原因只返回一次 true**。
        /// </summary>
        public bool ShouldWarn(string reason)
        {
            string key = reason == null ? string.Empty : reason;
            if (string.Equals(key, m_LastWarnedReason, StringComparison.Ordinal))
            {
                return false;
            }

            m_LastWarnedReason = key;
            return true;
        }

        /// <summary>记一次失败，并返回下一次重试的间隔（帧），指数退避、封顶 30 秒。</summary>
        public int RecordFailure()
        {
            m_Attempts += 1;

            int delay = kBaseRetryFrames;
            for (int i = 1; i < m_Attempts && delay < kMaxRetryFrames; i++)
            {
                delay *= 2;
            }

            return delay > kMaxRetryFrames ? kMaxRetryFrames : delay;
        }

        /// <summary>记一次失败并给出绝对的下一次重试帧号。</summary>
        public int NextFrame(int frame)
        {
            int delay = RecordFailure();
            return frame + delay;
        }
    }
}
