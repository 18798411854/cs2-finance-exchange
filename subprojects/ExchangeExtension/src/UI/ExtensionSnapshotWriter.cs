using Colossal.UI.Binding;
using ExchangeExtension.Domain;
using System.Collections.Generic;

namespace ExchangeExtension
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

            // ===== 风险警示与退市（参照上交所/深交所规则）的 `risk` =====
            writer.PropertyName("risk");
            WriteRisk(writer, snapshot.risk);

            // ===== 股价异动：已异动名单 `abnormal`（ABNORMAL-TAB-CONTRACT.md §2.1）=====
            writer.PropertyName("abnormal");
            WriteAbnormal(writer, snapshot.abnormal);

            // ===== 股价异动：预告 `abnormalForecast`（在「股价异动」页签顶部渲染）=====
            writer.PropertyName("abnormalForecast");
            WriteAbnormalForecast(writer, snapshot.abnormalForecast);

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

        /// <summary>
        /// 写出「风险警示与退市」视图（参照上交所/深交所《股票上市规则》第九章）。
        ///
        /// 口径：这是**主模组的只读镜像**。子项目不保存任何风险状态，
        /// 因此这里写出的每个值都来自主模组快照的 assets[]，不存在"两个真相"。
        /// </summary>
        private static void WriteRisk(IJsonWriter writer, RiskWarningView risk)
        {
            if (risk == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("ExchangeExtension.RiskWarningView");

            writer.PropertyName("bridgeReady");
            writer.Write(risk.bridgeReady);

            // 三态判定（界面据此分三句文案，不要混成一句"需要主模组"）：
            //   readFailed = false && bridgeReady = false  ⇒ 主模组未加载
            //   readFailed = true                          ⇒ 主模组已加载但读取失败（看 failureReason）
            //   bridgeReady = true                         ⇒ 读取成功（assets 为空就是"暂无上市公司"）
            writer.PropertyName("readFailed");
            writer.Write(risk.readFailed);

            writer.PropertyName("failureReason");
            writer.Write(risk.failureReason == null ? string.Empty : risk.failureReason);

            writer.PropertyName("warningCount");
            writer.Write(risk.warningCount);

            writer.PropertyName("delistingCount");
            writer.Write(risk.delistingCount);

            writer.PropertyName("delistedCount");
            writer.Write(risk.delistedCount);

            writer.PropertyName("message");
            writer.Write(risk.message == null ? string.Empty : risk.message);

            writer.PropertyName("assets");
            List<RiskAssetView> assets = risk.assets;
            if (assets == null)
            {
                writer.ArrayBegin(0u);
            }
            else
            {
                writer.ArrayBegin((uint)assets.Count);
                for (int i = 0; i < assets.Count; i++)
                {
                    RiskAssetView row = assets[i];
                    if (row == null)
                    {
                        writer.WriteNull();
                        continue;
                    }

                    writer.TypeBegin("ExchangeExtension.RiskAssetView");
                    writer.PropertyName("assetId");
                    writer.Write(row.assetId == null ? string.Empty : row.assetId);
                    writer.PropertyName("symbol");
                    writer.Write(row.symbol == null ? string.Empty : row.symbol);
                    writer.PropertyName("name");
                    writer.Write(row.name == null ? string.Empty : row.name);
                    writer.PropertyName("price");
                    writer.Write(row.price);
                    writer.PropertyName("changePercent");
                    writer.Write(row.changePercent);
                    writer.PropertyName("state");
                    writer.Write(row.state);
                    writer.PropertyName("stateName");
                    writer.Write(row.stateName == null ? string.Empty : row.stateName);
                    writer.PropertyName("prefix");
                    writer.Write(row.prefix == null ? string.Empty : row.prefix);
                    writer.PropertyName("reason");
                    writer.Write(row.reason == null ? string.Empty : row.reason);
                    writer.PropertyName("sinceDay");
                    writer.Write(row.sinceDay);
                    writer.PropertyName("delistingDaysRemaining");
                    writer.Write(row.delistingDaysRemaining);
                    writer.PropertyName("delistingDayIndex");
                    writer.Write(row.delistingDayIndex);
                    writer.PropertyName("blocksOpening");
                    writer.Write(row.blocksOpening);

                    // ===== 退市口径（本轮修复：并购退市的标的以前完全没有下发）=====
                    // delisted       主模组底层的"已停止交易"标记（并购退市只有它会置位）；
                    // displayState   展示状态 0..4（已退市折算成 4，由领域层算好，界面不重算）；
                    // mergerDelisted true = 被并购退市（界面标签写「已退市（被并购）」）；
                    // visibleActions 该行允许显示的操作按钮代码（已退市 / 整理期只剩 restructure）。
                    writer.PropertyName("delisted");
                    writer.Write(row.delisted);
                    writer.PropertyName("displayState");
                    writer.Write(row.displayState);
                    writer.PropertyName("mergerDelisted");
                    writer.Write(row.mergerDelisted);
                    writer.PropertyName("visibleActions");
                    List<string> visibleActions = row.visibleActions;
                    if (visibleActions == null)
                    {
                        writer.ArrayBegin(0u);
                    }
                    else
                    {
                        writer.ArrayBegin((uint)visibleActions.Count);
                        for (int a = 0; a < visibleActions.Count; a++)
                        {
                            string code = visibleActions[a];
                            writer.Write(code == null ? string.Empty : code);
                        }
                    }

                    writer.ArrayEnd();

                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();

            // ===== 风险执行日志（镜像自主模组的 RiskActionLog()，由新到旧，最多 40 条）=====
            // 键名已与界面冻结：dayIndex / revision / assetId / symbol / action /
            //                  fromState / toState / reason / manual
            writer.PropertyName("actions");
            List<RiskActionEntryView> actions = risk.actions;
            if (actions == null)
            {
                writer.ArrayBegin(0u);
            }
            else
            {
                writer.ArrayBegin((uint)actions.Count);
                for (int i = 0; i < actions.Count; i++)
                {
                    RiskActionEntryView entry = actions[i];
                    if (entry == null)
                    {
                        writer.WriteNull();
                        continue;
                    }

                    writer.TypeBegin("ExchangeExtension.RiskActionEntryView");
                    writer.PropertyName("dayIndex");
                    writer.Write(entry.dayIndex);
                    writer.PropertyName("revision");
                    writer.Write(entry.revision);
                    writer.PropertyName("assetId");
                    writer.Write(entry.assetId == null ? string.Empty : entry.assetId);
                    writer.PropertyName("symbol");
                    writer.Write(entry.symbol == null ? string.Empty : entry.symbol);
                    writer.PropertyName("action");
                    writer.Write(entry.action == null ? string.Empty : entry.action);
                    writer.PropertyName("fromState");
                    writer.Write(entry.fromState);
                    writer.PropertyName("toState");
                    writer.Write(entry.toState);
                    writer.PropertyName("reason");
                    writer.Write(entry.reason == null ? string.Empty : entry.reason);
                    writer.PropertyName("manual");
                    writer.Write(entry.manual);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();

            writer.TypeEnd();
        }

        /// <summary>
        /// 股价异动名单（顶层键 `abnormal`）。字段名逐字照 docs\ABNORMAL-TAB-CONTRACT.md §2.1/§2.2，
        /// 界面 `types.ts` 的 `readAbnormal()` 按这套名字读 —— 两边改动必须同步。
        /// </summary>
        private static void WriteAbnormal(IJsonWriter writer, AbnormalView view)
        {
            if (view == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("ExchangeExtension.AbnormalView");

            writer.PropertyName("ready");
            writer.Write(view.ready);

            writer.PropertyName("failureReason");
            writer.Write(view.failureReason == null ? string.Empty : view.failureReason);

            writer.PropertyName("rows");
            List<AbnormalMoveView> rows = view.rows;
            writer.ArrayBegin(rows == null ? 0u : (uint)rows.Count);
            if (rows != null)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    AbnormalMoveView row = rows[i];
                    if (row == null)
                    {
                        writer.WriteNull();
                        continue;
                    }

                    writer.TypeBegin("ExchangeExtension.AbnormalMoveView");
                    writer.PropertyName("assetId");
                    writer.Write(row.assetId == null ? string.Empty : row.assetId);
                    writer.PropertyName("symbol");
                    writer.Write(row.symbol == null ? string.Empty : row.symbol);
                    writer.PropertyName("name");
                    writer.Write(row.name == null ? string.Empty : row.name);
                    writer.PropertyName("price");
                    writer.Write(row.price);
                    writer.PropertyName("changePercent");
                    writer.Write(row.changePercent);
                    writer.PropertyName("direction");
                    writer.Write(row.direction == null ? string.Empty : row.direction);
                    writer.PropertyName("windowDays");
                    writer.Write(row.windowDays);
                    writer.PropertyName("cumulativeDeviationPercent");
                    writer.Write(row.cumulativeDeviationPercent);
                    writer.PropertyName("detectedDay");
                    writer.Write(row.detectedDay);
                    writer.PropertyName("releaseDay");
                    writer.Write(row.releaseDay);
                    writer.PropertyName("released");
                    writer.Write(row.released);
                    writer.PropertyName("severity");
                    writer.Write(row.severity == null ? string.Empty : row.severity);
                    writer.PropertyName("trigger");
                    writer.Write(row.trigger == null ? string.Empty : row.trigger);
                    writer.PropertyName("turnoverPercent");
                    writer.Write(row.turnoverPercent);
                    writer.PropertyName("suspended");
                    writer.Write(row.suspended);
                    writer.PropertyName("announcementTitle");
                    writer.Write(row.announcementTitle == null ? string.Empty : row.announcementTitle);
                    writer.PropertyName("announcementBody");
                    writer.Write(row.announcementBody == null ? string.Empty : row.announcementBody);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();

            writer.TypeEnd();
        }

        /// <summary>
        /// 异动预告（顶层键 `abnormalForecast`）。等级 / 两个距离 / **窗口天数** / 触发类型 /
        /// 锁定日共 6 个字段**原样下发**，界面负责阈值判定（≤5 个百分点才显示）、
        /// 「临近 / 接近」分档，以及按 `windowDays` 把口径写成「一般（±20%）/ 严重（±60%）」。
        /// </summary>
        private static void WriteAbnormalForecast(IJsonWriter writer, AbnormalForecastView view)
        {
            if (view == null)
            {
                writer.WriteNull();
                return;
            }

            writer.TypeBegin("ExchangeExtension.AbnormalForecastView");

            writer.PropertyName("ready");
            writer.Write(view.ready);

            writer.PropertyName("failureReason");
            writer.Write(view.failureReason == null ? string.Empty : view.failureReason);

            writer.PropertyName("rows");
            List<AbnormalForecastRowView> rows = view.rows;
            writer.ArrayBegin(rows == null ? 0u : (uint)rows.Count);
            if (rows != null)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    AbnormalForecastRowView row = rows[i];
                    if (row == null)
                    {
                        writer.WriteNull();
                        continue;
                    }

                    writer.TypeBegin("ExchangeExtension.AbnormalForecastRowView");
                    writer.PropertyName("assetId");
                    writer.Write(row.assetId == null ? string.Empty : row.assetId);
                    writer.PropertyName("symbol");
                    writer.Write(row.symbol == null ? string.Empty : row.symbol);
                    writer.PropertyName("name");
                    writer.Write(row.name == null ? string.Empty : row.name);
                    writer.PropertyName("price");
                    writer.Write(row.price);
                    writer.PropertyName("changePercent");
                    writer.Write(row.changePercent);
                    writer.PropertyName("moveLevel");
                    writer.Write(row.moveLevel);
                    writer.PropertyName("percentToUpTrigger");
                    writer.Write(row.percentToUpTrigger);
                    writer.PropertyName("percentToDownTrigger");
                    writer.Write(row.percentToDownTrigger);
                    writer.PropertyName("windowDays");
                    writer.Write(row.windowDays);
                    writer.PropertyName("forecastTriggerKind");
                    writer.Write(row.forecastTriggerKind == null ? string.Empty : row.forecastTriggerKind);
                    writer.PropertyName("lockedUntilDay");
                    writer.Write(row.lockedUntilDay);
                    writer.TypeEnd();
                }
            }

            writer.ArrayEnd();

            writer.TypeEnd();
        }
    }
}
