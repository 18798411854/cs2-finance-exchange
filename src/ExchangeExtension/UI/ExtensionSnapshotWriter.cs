using Colossal.UI.Binding;
using FinanceExchange.ExchangeExtension.Domain;
using System.Collections.Generic;

namespace FinanceExchange.ExchangeExtension
{
    /// <summary>
    /// 把领域快照写成 cohtml 能读的 JSON。
    ///
    /// **字段名是冻结契约**：
    ///   * 契约 §2 的 `RegulationSnapshot` 字段（全小写：revision / statusMessage /
    ///     inflation / regulator / policies / listings）逐字照写；
    ///   * 骨架已有的字段（cityName / value / lastDelta / sampleCount / enabled /
    ///     bridgeReady / sourceIndexValue / sourceIndexChangePercent）一并保留，
    ///     这样旧面板不会失效、新面板只需要订阅同一个绑定。
    ///
    /// 数值一律以 double 原样输出（保留完整精度），需要几位小数由界面决定 ——
    /// 界面侧必须自己 `toFixed(2)`，**不要依赖 toLocaleString**
    /// （cohtml 不支持带 options 的调用，会直出原始浮点）。
    /// </summary>
    internal sealed class ExtensionSnapshotWriter : IWriter<ExtensionSnapshot>
    {
        public void Write(IJsonWriter writer, ExtensionSnapshot snapshot)
        {
            if (snapshot == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("ExchangeExtension.ExtensionSnapshot");

            // ===== 契约 §2：RegulationSnapshot 的字段 =====
            writer.PropertyName("revision");
            writer.Write(snapshot.Revision);

            writer.PropertyName("statusMessage");
            writer.Write(snapshot.StatusMessage == null ? string.Empty : snapshot.StatusMessage);

            // 契约 §十六 v2.1：小窗口模式（camelCase，界面据此切换外框尺寸）。
            writer.PropertyName("panelCompact");
            writer.Write(snapshot.PanelCompact);


            writer.PropertyName("inflation");
            WriteInflation(writer, snapshot.inflation);

            writer.PropertyName("regulator");
            WriteRegulator(writer, snapshot.regulator);

            writer.PropertyName("policies");
            WritePolicies(writer, snapshot.policies);

            writer.PropertyName("listings");
            WriteListings(writer, snapshot.listings);

            // ===== 契约 §3：金融法规（FINANCIAL_LAW-CONTRACT §3 的 `law`）=====
            writer.PropertyName("law");
            WriteLaw(writer, snapshot.law);

            // ===== 骨架既有字段（保留，避免旧面板失效）=====
            writer.PropertyName("cityName");
            writer.Write(snapshot.CityName == null ? string.Empty : snapshot.CityName);

            writer.PropertyName("value");
            writer.Write(snapshot.Value);

            writer.PropertyName("lastDelta");
            writer.Write(snapshot.LastDelta);

            writer.PropertyName("sampleCount");
            writer.Write(snapshot.SampleCount);

            writer.PropertyName("enabled");
            writer.Write(snapshot.Enabled);

            writer.PropertyName("bridgeReady");
            writer.Write(snapshot.BridgeReady);

            writer.PropertyName("sourceIndexValue");
            writer.Write(snapshot.SourceIndexValue);

            writer.PropertyName("sourceIndexChangePercent");
            writer.Write(snapshot.SourceIndexChangePercent);

            writer.TypeEnd();
        }

        private static void WriteInflation(IJsonWriter writer, InflationView inflation)
        {
            if (inflation == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("ExchangeExtension.InflationView");

            writer.PropertyName("index");
            writer.Write(inflation.index);

            writer.PropertyName("pressure");
            writer.Write(inflation.pressure);

            writer.PropertyName("injected");
            writer.Write(inflation.injected);

            writer.PropertyName("drained");
            writer.Write(inflation.drained);

            writer.PropertyName("net");
            writer.Write(inflation.net);

            writer.PropertyName("level");
            writer.Write(inflation.level == null ? string.Empty : inflation.level);

            writer.TypeEnd();
        }

        private static void WriteRegulator(IJsonWriter writer, RegulatorView regulator)
        {
            if (regulator == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("ExchangeExtension.RegulatorView");

            writer.PropertyName("priceLimitPercent");
            writer.Write(regulator.priceLimitPercent);

            writer.PropertyName("leverageCap");
            writer.Write(regulator.leverageCap);

            writer.PropertyName("stampDutyPercent");
            writer.Write(regulator.stampDutyPercent);

            writer.PropertyName("circuitBreakerThreshold");
            writer.Write(regulator.circuitBreakerThreshold);

            writer.PropertyName("circuitBroken");
            writer.Write(regulator.circuitBroken);

            writer.PropertyName("circuitBrokenUntilDay");
            writer.Write(regulator.circuitBrokenUntilDay);

            writer.PropertyName("suspendedCount");
            writer.Write(regulator.suspendedCount);

            writer.PropertyName("suspended");
            List<SuspendedAssetView> suspended = regulator.suspended;
            if (suspended == null)
            {
                writer.ArrayBegin(0u);
            }
            else
            {
                writer.ArrayBegin((uint)suspended.Count);
                for (int i = 0; i < suspended.Count; i++)
                {
                    SuspendedAssetView entry = suspended[i];
                    if (entry == null)
                    {
                        writer.WriteNull();
                        continue;
                    }

                    writer.TypeBegin("ExchangeExtension.SuspendedAssetView");
                    writer.PropertyName("assetId");
                    writer.Write(entry.assetId == null ? string.Empty : entry.assetId);
                    writer.PropertyName("symbol");
                    writer.Write(entry.symbol == null ? string.Empty : entry.symbol);
                    writer.PropertyName("reason");
                    writer.Write(entry.reason == null ? string.Empty : entry.reason);
                    writer.PropertyName("dayIndex");
                    writer.Write(entry.dayIndex);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();

            writer.PropertyName("collectedTotal");
            writer.Write(regulator.collectedTotal);

            // 契约 §八：交易时段状态（主模组闸门状态的只读同步）
            writer.PropertyName("tradingSessionState");
            writer.Write(regulator.tradingSessionState);

            writer.PropertyName("tradingSessionLabel");
            writer.Write(regulator.tradingSessionLabel == null ? string.Empty : regulator.tradingSessionLabel);

            writer.PropertyName("tradingSessionNextOpen");
            writer.Write(regulator.tradingSessionNextOpen == null ? string.Empty : regulator.tradingSessionNextOpen);

            // 契约 §八 v1.1：一键切换按钮所需的三个字段
            writer.PropertyName("tradingSessionEnabled");
            writer.Write(regulator.tradingSessionEnabled);

            writer.PropertyName("closeOnWeekends");
            writer.Write(regulator.closeOnWeekends);

            writer.PropertyName("tradingSessionToggleAvailable");
            writer.Write(regulator.tradingSessionToggleAvailable);

            writer.PropertyName("alertCount");
            writer.Write(regulator.alertCount);

            // 契约之外的附加信息（界面可选用，不影响契约字段）。
            writer.PropertyName("activePolicyCount");
            writer.Write(regulator.activePolicyCount);

            writer.PropertyName("tradingHalted");
            writer.Write(regulator.tradingHalted);

            // 契约 §5-R1：两套熔断互通（主模组 marketHalted / haltReason 的只读镜像
            // + 合并后的展示口径 haltActive）。
            writer.PropertyName("mainMarketHalted");
            writer.Write(regulator.mainMarketHalted);

            writer.PropertyName("mainHaltReason");
            writer.Write(regulator.mainHaltReason == null ? string.Empty : regulator.mainHaltReason);

            writer.PropertyName("haltActive");
            writer.Write(regulator.haltActive);

            writer.TypeEnd();
        }

        private static void WritePolicies(IJsonWriter writer, List<PolicyView> policies)
        {
            if (policies == null)
            {
                writer.ArrayBegin(0u);
                writer.ArrayEnd();
                return;
            }

            writer.ArrayBegin((uint)policies.Count);
            for (int i = 0; i < policies.Count; i++)
            {
                PolicyView policy = policies[i];
                if (policy == null)
                {
                    writer.WriteNull();
                    continue;
                }

                writer.TypeBegin("ExchangeExtension.PolicyView");
                writer.PropertyName("id");
                writer.Write(policy.id == null ? string.Empty : policy.id);
                writer.PropertyName("name");
                writer.Write(policy.name == null ? string.Empty : policy.name);
                writer.PropertyName("summary");
                writer.Write(policy.summary == null ? string.Empty : policy.summary);
                writer.PropertyName("remainingDays");
                writer.Write(policy.remainingDays);
                writer.PropertyName("totalDays");
                writer.Write(policy.totalDays);
                writer.PropertyName("direction");
                writer.Write(policy.direction == null ? string.Empty : policy.direction);
                writer.TypeEnd();
            }

            writer.ArrayEnd();
        }

        private static void WriteListings(IJsonWriter writer, ListingsView listings)
        {
            if (listings == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("ExchangeExtension.ListingsView");

            writer.PropertyName("ipoOpen");
            writer.Write(listings.ipoOpen);

            writer.PropertyName("threshold");
            writer.Write(listings.threshold);

            // 「一键审批」进度（契约 §2 的 listings.bulk*）
            writer.PropertyName("bulkActive");
            writer.Write(listings.bulkActive);

            writer.PropertyName("bulkApproved");
            writer.Write(listings.bulkApproved);

            writer.PropertyName("bulkSkipped");
            writer.Write(listings.bulkSkipped);

            writer.PropertyName("bulkPending");
            writer.Write(listings.bulkPending);

            writer.PropertyName("pending");
            List<ListingCandidateView> pending = listings.pending;
            if (pending == null)
            {
                writer.ArrayBegin(0u);
            }
            else
            {
                writer.ArrayBegin((uint)pending.Count);
                for (int i = 0; i < pending.Count; i++)
                {
                    ListingCandidateView candidate = pending[i];
                    if (candidate == null)
                    {
                        writer.WriteNull();
                        continue;
                    }

                    writer.TypeBegin("ExchangeExtension.ListingCandidateView");
                    writer.PropertyName("companyId");
                    writer.Write(candidate.companyId == null ? string.Empty : candidate.companyId);
                    writer.PropertyName("name");
                    writer.Write(candidate.name == null ? string.Empty : candidate.name);
                    writer.PropertyName("sector");
                    writer.Write(candidate.sector == null ? string.Empty : candidate.sector);
                    writer.PropertyName("scale");
                    writer.Write(candidate.scale);
                    writer.PropertyName("employees");
                    writer.Write(candidate.employees);
                    writer.PropertyName("suggestedSymbol");
                    writer.Write(candidate.suggestedSymbol == null ? string.Empty : candidate.suggestedSymbol);
                    writer.PropertyName("suggestedPrice");
                    writer.Write(candidate.suggestedPrice);
                    writer.PropertyName("eligible");
                    writer.Write(candidate.eligible);
                    writer.PropertyName("reason");
                    writer.Write(candidate.reason == null ? string.Empty : candidate.reason);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();

            writer.PropertyName("listed");
            List<ListingListedView> listed = listings.listed;
            if (listed == null)
            {
                writer.ArrayBegin(0u);
            }
            else
            {
                writer.ArrayBegin((uint)listed.Count);
                for (int i = 0; i < listed.Count; i++)
                {
                    ListingListedView company = listed[i];
                    if (company == null)
                    {
                        writer.WriteNull();
                        continue;
                    }

                    writer.TypeBegin("ExchangeExtension.ListingListedView");
                    writer.PropertyName("companyId");
                    writer.Write(company.companyId == null ? string.Empty : company.companyId);
                    writer.PropertyName("symbol");
                    writer.Write(company.symbol == null ? string.Empty : company.symbol);
                    writer.PropertyName("name");
                    writer.Write(company.name == null ? string.Empty : company.name);
                    writer.PropertyName("dayIndex");
                    writer.Write(company.dayIndex);
                    writer.PropertyName("price");
                    writer.Write(company.price);
                    writer.PropertyName("changePercent");
                    writer.Write(company.changePercent);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();

            writer.TypeEnd();
        }

        /// <summary>
        /// 金融法规视图（FINANCIAL_LAW-CONTRACT §3）。
        /// 字段名**逐字**照写（全小写）：enabled / crackdownActive / suspicionThreshold /
        /// jailDays / confiscationPercent / scannedToday / convictedTotal / jailedNow /
        /// confiscatedTotal / lastSweepDay / articles[] / convicted[]。
        /// </summary>
        private static void WriteLaw(IJsonWriter writer, LawView law)
        {
            if (law == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("ExchangeExtension.LawView");

            writer.PropertyName("enabled");
            writer.Write(law.enabled);

            writer.PropertyName("crackdownActive");
            writer.Write(law.crackdownActive);

            writer.PropertyName("suspicionThreshold");
            writer.Write(law.suspicionThreshold);

            writer.PropertyName("jailDays");
            writer.Write(law.jailDays);

            writer.PropertyName("confiscationPercent");
            writer.Write(law.confiscationPercent);

            writer.PropertyName("scannedToday");
            writer.Write(law.scannedToday);

            writer.PropertyName("convictedTotal");
            writer.Write(law.convictedTotal);

            writer.PropertyName("jailedNow");
            writer.Write(law.jailedNow);

            writer.PropertyName("confiscatedTotal");
            writer.Write(law.confiscatedTotal);

            writer.PropertyName("lastSweepDay");
            writer.Write(law.lastSweepDay);

            // ===== 契约 §7：因债务违约死亡 =====
            writer.PropertyName("debtDeathEnabled");
            writer.Write(law.debtDeathEnabled);

            writer.PropertyName("debtDeathsToday");
            writer.Write(law.debtDeathsToday);

            writer.PropertyName("debtDeathsTotal");
            writer.Write(law.debtDeathsTotal);

            writer.PropertyName("liquidationReady");
            writer.Write(law.liquidationReady);

            writer.PropertyName("liquidationCount");
            writer.Write(law.liquidationCount);

            writer.PropertyName("liquidationLoss");
            writer.Write(law.liquidationLoss);

            writer.PropertyName("articles");
            List<LawArticleView> articles = law.articles;
            if (articles == null)
            {
                writer.ArrayBegin(0u);
            }
            else
            {
                writer.ArrayBegin((uint)articles.Count);
                for (int i = 0; i < articles.Count; i++)
                {
                    LawArticleView article = articles[i];
                    if (article == null)
                    {
                        writer.WriteNull();
                        continue;
                    }

                    writer.TypeBegin("ExchangeExtension.LawArticleView");
                    writer.PropertyName("id");
                    writer.Write(article.id == null ? string.Empty : article.id);
                    writer.PropertyName("name");
                    writer.Write(article.name == null ? string.Empty : article.name);
                    writer.PropertyName("summary");
                    writer.Write(article.summary == null ? string.Empty : article.summary);
                    writer.PropertyName("enabled");
                    writer.Write(article.enabled);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();

            // 三套参数预设（契约 §4.1 的 law.presets[]）
            writer.PropertyName("presets");
            List<LawPresetView> presets = law.presets;
            if (presets == null)
            {
                writer.ArrayBegin(0u);
            }
            else
            {
                writer.ArrayBegin((uint)presets.Count);
                for (int i = 0; i < presets.Count; i++)
                {
                    LawPresetView preset = presets[i];
                    if (preset == null)
                    {
                        writer.WriteNull();
                        continue;
                    }

                    writer.TypeBegin("ExchangeExtension.LawPresetView");
                    writer.PropertyName("id");
                    writer.Write(preset.id == null ? string.Empty : preset.id);
                    writer.PropertyName("name");
                    writer.Write(preset.name == null ? string.Empty : preset.name);
                    writer.PropertyName("suspicionThreshold");
                    writer.Write(preset.suspicionThreshold);
                    writer.PropertyName("jailDays");
                    writer.Write(preset.jailDays);
                    writer.PropertyName("confiscationPercent");
                    writer.Write(preset.confiscationPercent);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();

            writer.PropertyName("convicted");
            List<LawConvictionView> convicted = law.convicted;
            if (convicted == null)
            {
                writer.ArrayBegin(0u);
            }
            else
            {
                writer.ArrayBegin((uint)convicted.Count);
                for (int i = 0; i < convicted.Count; i++)
                {
                    LawConvictionView record = convicted[i];
                    if (record == null)
                    {
                        writer.WriteNull();
                        continue;
                    }

                    writer.TypeBegin("ExchangeExtension.LawConvictionView");
                    writer.PropertyName("citizenId");
                    writer.Write(record.citizenId == null ? string.Empty : record.citizenId);
                    writer.PropertyName("name");
                    writer.Write(record.name == null ? string.Empty : record.name);
                    writer.PropertyName("articleId");
                    writer.Write(record.articleId == null ? string.Empty : record.articleId);
                    writer.PropertyName("articleName");
                    writer.Write(record.articleName == null ? string.Empty : record.articleName);
                    writer.PropertyName("suspicion");
                    writer.Write(record.suspicion);
                    writer.PropertyName("jailDays");
                    writer.Write(record.jailDays);
                    writer.PropertyName("confiscated");
                    writer.Write(record.confiscated);
                    writer.PropertyName("householdResources");
                    writer.Write(record.householdResources);
                    writer.PropertyName("dayIndex");
                    writer.Write(record.dayIndex);
                    writer.PropertyName("released");
                    writer.Write(record.released);
                    // 契约 §7：事由 / 债务金额 / 是否已死亡
                    writer.PropertyName("cause");
                    writer.Write(record.cause == null ? string.Empty : record.cause);
                    writer.PropertyName("debtAmount");
                    writer.Write(record.debtAmount);
                    writer.PropertyName("deceased");
                    writer.Write(record.deceased);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();

            writer.TypeEnd();
        }
    }
}
