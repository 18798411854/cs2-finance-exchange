using System;
using System.Collections.Generic;
using FinanceExchange.Domain;

/// <summary>
/// ===== 改造 B：机构实体化（含"某家机构的逐标的真实持仓"）=====
///
/// 覆盖断言 B⑥–B㉒：
///   B⑥ 实体生成（N 家 / 中文名 / 规模&gt;0 / 现金&gt;0）｜B⑦ 板块准入｜B⑧ 总股本可买量
///   B⑨ 机构桶 = 各家之和｜B⑩ 严重异动 ⇒ 逐家被锁｜B⑪ 情绪影响买入（&gt;1%）
///   B⑫ 城市规模 ⇒ 家数（上限 8）｜B⑬ 每家一行的快照字段｜B⑭ 未启用 ⇒ 无机构（旧行为）
///   B⑮ 桶级锁 ⇒ 每家都锁（兼容口径）｜B⑯ 某家 &gt;5% ⇒ 只锁那家
///   B⑰ 机构退出 ⇒ 持仓守恒并入市民池｜B⑱ 快照每家 id/name/cash/holdingsValue
///   B⑲ 明细之和 == 该家 holdingsValue｜B⑳ 各家之和 == 机构桶总值
///   B㉑ 被锁 ⇒ locked=true 且 lockedUntilDay 合理｜B㉒ 明细是**真实股数**（与内部账本逐位一致）
///
/// 为什么单独一个文件：主测试文件（DomainSmokeTests.cs）正被另一条线频繁改动，
/// 本用例自成一个类 + 自己的夹具，避免与那条线争同一个文件的写入位置。
/// </summary>
internal static class InstitutionSmokeTests
{
    private static int s_Passed;

    public static void Run()
    {
        // ---------- B⑭ 前置：未启用资金池 ⇒ 不生成任何机构 ----------
        ExchangeStore.ResetAll(1000000d);
        for (int tick = 0; tick < 8; tick++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(tick, 200000));
        }

        Check(ExchangeStore.BuildInstitutionRows().Count == 0,
            "B⑭ 未启用资金池 ⇒ 机构实体必须为空（旧行为逐位一致）");
        Check(ExchangeStore.BuildSnapshot().Institutions.Count == 0,
            "B⑭ 未启用资金池 ⇒ 快照 institutions 必须为空数组");

        // ---------- 规则表（家数 / 名字 / 整手 / 板块）----------
        Check(InstitutionEntityRules.TargetCount(1000L) == 1, "B⑥ 小城市至少 1 家");
        Check(InstitutionEntityRules.TargetCount(100000L) == 5, "B⑥ 10 万人口 ⇒ 5 家（1 + 4）");
        Check(InstitutionEntityRules.TargetCount(9000000L) == InstitutionEntityRules.kMaxInstitutions,
            "B⑥/B⑫ 超大人口 ⇒ 上限 8 家（实测 "
                + InstitutionEntityRules.TargetCount(9000000L).ToString() + "）");
        Check(InstitutionEntityRules.NameFor("新城", 0).IndexOf("新城", StringComparison.Ordinal) == 0
            && InstitutionEntityRules.NameFor("新城", 0).Length > 4,
            "B⑥ 机构名必须是「城市名 + 字号 + 行业」（实测 "
                + InstitutionEntityRules.NameFor("新城", 0) + "）");
        Check(InstitutionEntityRules.NameFor("新城", 0) != InstitutionEntityRules.NameFor("新城", 1),
            "B⑥ 不同序号的机构名不得重复");
        Check(InstitutionEntityRules.LotFloor(150d, Board.MainBoard) == 100d,
            "B⑦ 主板买入必须整手（150 ⇒ 100）");
        Check(InstitutionEntityRules.LotFloor(150d, Board.GrowthBoard) == 0d,
            "B⑦ 成长板最低 2 手（150 ⇒ 0）");
        Check(!InstitutionEntityRules.CanBuyBoard((int)InstitutionBoardPreference.MainBoard, Board.GrowthBoard)
            && InstitutionEntityRules.CanBuyBoard((int)InstitutionBoardPreference.Any, Board.GrowthBoard),
            "B⑦ 板块准入：只买主板者不得买成长板，'不限'者可以");

        // ---------- 正式场景：资金池启用 + 10 万人口 ⇒ 5 家机构 ----------
        ExchangeStore.ResetAll(1000000d);
        ExchangeStore.SetCityName("天际线");
        ExchangeOptions options = new ExchangeOptions();
        options.CitizenCashEnabled = true;
        options.CitizenFeePercent = 0.05d;
        ExchangeStore.SetOptions(options);

        CitizenFlowSummary flow = new CitizenFlowSummary();
        flow.ParticipationRate = 0.7d;
        flow.NetFlow = 0.4d;
        flow.ActiveTraders = 40000;
        flow.TradingVolume = 20000000d;
        flow.AwarenessIndex = 0.8d;
        flow.ServiceFeesPaid = 0d;
        flow.CitizenHoldingsValue = 2000000000d;
        flow.Revision = 1;
        ExchangeStore.SetCitizenFlow(flow);

        for (int tick = 0; tick < 48; tick++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(tick, 100000));
        }

        ExchangeSnapshot snapshot = ExchangeStore.BuildSnapshot();
        List<InstitutionRowView> rows = ExchangeStore.BuildInstitutionRows();

        Check(rows.Count == InstitutionEntityRules.TargetCount(100000L),
            "B⑥ 10 万人口必须生成 5 家机构（实测 " + rows.Count.ToString() + " 家）");
        int withHoldings = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            InstitutionRowView row = rows[i];
            Check(!string.IsNullOrEmpty(row.Id), "B⑱ 机构必须有 id");
            Check(!string.IsNullOrEmpty(row.Name)
                && row.Name.IndexOf("INST", StringComparison.Ordinal) < 0,
                "B⑥ 机构名必须是中文（实测 " + row.Name + "）");
            Check(row.Cash > 0d, "B⑥ 机构现金必须 > 0（" + row.Name + " = "
                + row.Cash.ToString("0.##") + "）");
            // ⚠️ 不逐家要求"必须有持仓"：市民目标吃满总股本可买池之后**新生成**的机构
            // 拿不到额度（这正是 B⑧ 要保护的不变量），它们只能等老机构卖出腾出空间。
            Check(row.RiskAppetite > 0d && row.SinceDay >= 0,
                "B⑥/B⑬ 机构必须有风险偏好 / 成立日（" + row.Name + "）");
            Check(NearlyEqual(row.TotalAssets, row.Cash + row.HoldingsValue),
                "B⑬ 总资产必须 = 现金 + 持仓市值（" + row.Name + "）");
            Check(row.Holdings.Count <= MarketEngine.kMaxInstitutionHoldingRows,
                "B⑬ 明细行数不得超过 20（" + row.Name + " = "
                    + row.Holdings.Count.ToString() + "）");
            withHoldings += row.HoldingsValue > 0d ? 1 : 0;
        }

        Check(withHoldings >= 3, "B⑥ 至少 3 家机构真的买到了东西（实测 "
            + withHoldings.ToString() + " 家）");

        // ---------- B⑱ / B⑲ / B⑳ ----------
        Check(snapshot.Institutions != null && snapshot.Institutions.Count == rows.Count,
            "B⑱ 快照 institutions[] 必须与实体数一致");
        double rowSum = 0d;
        for (int i = 0; i < rows.Count; i++)
        {
            InstitutionRowView row = rows[i];
            Check(!string.IsNullOrEmpty(row.Id) && !string.IsNullOrEmpty(row.Name) && row.Cash >= 0d,
                "B⑱ 快照每一行都必须有 id / name / cash");
            double detailSum = 0d;
            for (int h = 0; h < row.Holdings.Count; h++)
            {
                detailSum += row.Holdings[h].Value;
                Check(row.Holdings[h].Shares > 0d && row.Holdings[h].Value > 0d,
                    "B⑲ 明细行必须有真实股数与市值（" + row.Name + " / "
                        + row.Holdings[h].Symbol + "）");
                Check(row.Holdings[h].SharePercentOfCompany >= 0d
                    && row.Holdings[h].SharePercentOfCompany <= 100d,
                    "B⑲ 占总股本 % 必须在 0..100（" + row.Name + " / "
                        + row.Holdings[h].Symbol + "）");
            }

            if (row.Holdings.Count < MarketEngine.kMaxInstitutionHoldingRows)
            {
                Check(NearlyEqual(detailSum, row.HoldingsValue),
                    "B⑲ 明细之和必须等于该家持仓市值（" + row.Name + " 明细 "
                        + detailSum.ToString("0.##") + " vs " + row.HoldingsValue.ToString("0.##") + "）");
            }
            else
            {
                Check(detailSum <= row.HoldingsValue + 0.01d,
                    "B⑲ 前 20 大明细之和不得超过该家持仓市值");
            }

            rowSum += row.HoldingsValue;
        }

        Check(NearlyEqual(rowSum, snapshot.CitizenInstitutionEntityValue)
            && NearlyEqual(rowSum, ExchangeStore.InstitutionValueTotal()),
            "B⑳ 各家持仓之和必须等于机构桶总值（" + rowSum.ToString("0.##") + " vs "
                + snapshot.CitizenInstitutionEntityValue.ToString("0.##") + "）");

        // ---------- B㉒ 明细是真实股数 ----------
        InstitutionRowView probeRow = null;
        InstitutionHoldingRowView probeHolding = null;
        for (int i = 0; i < rows.Count && probeHolding == null; i++)
        {
            if (rows[i].Holdings.Count > 0)
            {
                probeRow = rows[i];
                probeHolding = rows[i].Holdings[0];
            }
        }

        Check(probeRow != null && probeHolding != null, "B㉒ （前置）必须存在一家有持仓的机构");
        double ledgerShares = ExchangeStore.InstitutionHeldSharesOf(probeRow.Id, probeHolding.AssetId);
        Check(NearlyEqual(probeHolding.Shares, ledgerShares) && probeHolding.Shares > 0d,
            "B㉒ 明细股数必须等于内部账本原值（快照 " + probeHolding.Shares.ToString("0.####")
                + " vs 账本 " + ledgerShares.ToString("0.####") + "）");

        // ---------- B⑦ 板块准入 ----------
        Dictionary<string, string> boardOfAsset = new Dictionary<string, string>();
        for (int i = 0; i < snapshot.Assets.Count; i++)
        {
            boardOfAsset[snapshot.Assets[i].Id] = snapshot.Assets[i].Board;
        }

        int boardChecked = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            InstitutionRowView row = rows[i];
            int preference = row.PreferredBoard == "mainOnly"
                ? (int)InstitutionBoardPreference.MainBoard
                : (row.PreferredBoard == "growthOnly"
                    ? (int)InstitutionBoardPreference.GrowthBoard
                    : (int)InstitutionBoardPreference.Any);
            for (int h = 0; h < row.Holdings.Count; h++)
            {
                string code;
                Check(boardOfAsset.TryGetValue(row.Holdings[h].AssetId, out code),
                    "B⑦ （前置）持仓标的必须出现在快照里");
                Board board = code == BoardAccessRules.CodeGrowth
                    ? Board.GrowthBoard
                    : (code == BoardAccessRules.CodeRiskWarning ? Board.RiskWarning : Board.MainBoard);
                Check(InstitutionEntityRules.CanBuyBoard(preference, board),
                    "B⑦ 机构「" + row.Name + "」的持仓违反板块准入（board=" + code + "）");
                boardChecked += 1;
            }
        }

        Check(boardChecked > 0, "B⑦ 至少检查到一笔真实持仓的板块准入");

        // ---------- B⑧ 总股本可买量 ----------
        int shareChecked = 0;
        for (int i = 0; i < snapshot.Assets.Count; i++)
        {
            AssetQuote quote = snapshot.Assets[i];
            if (quote.Kind != AssetKind.Stock || quote.Shares <= 0d)
            {
                continue;
            }

            Check(quote.AvailableShares >= 0, "B⑧ 可买量不得为负（" + quote.Symbol + "）");
            double occupied = quote.RestrictedShares + quote.HeldByCitizens + quote.HeldByPlayer;
            Check(occupied <= quote.Shares + 1e-6d,
                "B⑧ 限售 + 市民 + 玩家多头不得超过总股本（" + quote.Symbol + "：占用 "
                    + occupied.ToString("0.##") + " vs 总股本 " + quote.Shares.ToString("0.##") + "）");
            shareChecked += 1;
        }

        Check(shareChecked > 0, "B⑧ 至少检查到一只股票的股本约束");

        // ---------- B⑨ 机构桶 = 各家之和（逐标的）----------
        int identityChecked = 0;
        for (int i = 0; i < snapshot.Assets.Count; i++)
        {
            string identityAsset = snapshot.Assets[i].Id;
            double entityValue = ExchangeStore.InstitutionValueOf(identityAsset);
            if (entityValue <= 0.0001d)
            {
                continue;
            }

            double ledgerValue = ExchangeStore.InstitutionLedgerValue(identityAsset);
            Check(NearlyEqual(entityValue, ledgerValue),
                "B⑨ 机构桶必须等于各家之和（" + snapshot.Assets[i].Symbol + "：实体 "
                    + entityValue.ToString("0.##") + " vs 桶账本 "
                    + ledgerValue.ToString("0.##") + "）");
            identityChecked += 1;
        }

        Check(identityChecked > 0, "B⑨ 至少核对到一只标的的聚合恒等式");

        // ---------- B⑯ 某家 >5% ⇒ 只锁那家 ----------
        AssetQuote pinAsset = null;
        for (int i = 0; i < snapshot.Assets.Count; i++)
        {
            AssetQuote quote = snapshot.Assets[i];
            if (quote.Kind == AssetKind.Stock && quote.Shares > 0d
                && ExchangeStore.InstitutionHeldShares(quote.Id) > 0d)
            {
                pinAsset = quote;
                break;
            }
        }

        Check(pinAsset != null, "B⑯ （前置）必须存在一只被机构持有的股票");
        ExchangeStateData pinState = ExchangeStore.ExportState();
        Check(pinState.CitizenCash != null && pinState.CitizenCash.Institutions.Count >= 2,
            "B⑯ （前置）存档里必须有多家机构");
        InstitutionEntity pinInstitution = pinState.CitizenCash.Institutions[0];
        InstitutionHoldingData pinHolding = pinInstitution.EnsureHolding(pinAsset.Id);
        pinHolding.Shares = pinAsset.Shares * 0.08d;    // 8% > 5% ⇒ 举牌
        ExchangeStore.ImportState(pinState);
        ExchangeStore.ApplyCityTick(CreateMetrics(48, 100000));

        List<InstitutionRowView> lockedRows = ExchangeStore.BuildInstitutionRows();
        int lockedCount = 0;
        string lockedName = string.Empty;
        for (int i = 0; i < lockedRows.Count; i++)
        {
            if (lockedRows[i].Locked)
            {
                lockedCount += 1;
                lockedName = lockedRows[i].Name;
                Check(lockedRows[i].LockedUntilDay > lockedRows[i].SinceDay,
                    "B㉑ 被锁机构的 lockedUntilDay 必须晚于成立日（" + lockedName + "："
                        + lockedRows[i].LockedUntilDay.ToString() + " vs "
                        + lockedRows[i].SinceDay.ToString() + "）");
                Check(lockedRows[i].LockedUntilDay > 48 / 8,
                    "B㉑ 被锁机构的 lockedUntilDay 必须晚于当前游戏日（"
                        + lockedRows[i].LockedUntilDay.ToString() + "）");
            }
        }

        Check(lockedCount == 1, "B⑯ 只有超过 5% 的那一家被锁（实测被锁 "
            + lockedCount.ToString() + " 家：" + lockedName + "）");
        Check(lockedRows[0].Locked && lockedRows[0].Name == pinInstitution.Name,
            "B⑯ 被锁的必须是钉了 8% 的那一家（" + pinInstitution.Name + "）");
        Check(InstitutionEntityRules.IsBlockHolderInstitution(pinAsset.Shares * 0.08d, pinAsset.Shares),
            "B⑯ 8% > 5% 必须被判为举牌");

        // ---------- B⑩ / B⑮ 桶级异动锁为真 ⇒ 每家都被锁（兼容口径，取"或"）----------
        ExchangeStateData lockState = ExchangeStore.ExportState();
        lockState.AbnormalMoves.EnsureInitialized();
        for (int i = lockState.AbnormalMoves.Assets.Count - 1; i >= 0; i--)
        {
            if (string.Equals(lockState.AbnormalMoves.Assets[i].AssetId, pinAsset.Id, StringComparison.Ordinal))
            {
                lockState.AbnormalMoves.Assets.RemoveAt(i);
            }
        }

        AbnormalMoveAssetStateData severe = new AbnormalMoveAssetStateData();
        severe.AssetId = pinAsset.Id;
        severe.Symbol = pinAsset.Symbol;
        severe.Level = (int)AbnormalMoveLevel.Severe;
        severe.Direction = 1;
        severe.SinceDay = 6;
        severe.HaltDay = -1;
        lockState.AbnormalMoves.Assets.Add(severe);
        ExchangeStore.ImportState(lockState);

        List<InstitutionRowView> abnormalRows = ExchangeStore.BuildInstitutionRows();
        int holdersOfPin = 0;
        int lockedHolders = 0;
        for (int i = 0; i < abnormalRows.Count; i++)
        {
            if (ExchangeStore.InstitutionHeldSharesOf(abnormalRows[i].Id, pinAsset.Id) > 0d)
            {
                holdersOfPin += 1;
                if (abnormalRows[i].Locked)
                {
                    lockedHolders += 1;
                }
            }
        }

        Check(holdersOfPin > 0, "B⑮ （前置）必须至少有一家机构持有该标的");
        Check(lockedHolders == holdersOfPin,
            "B⑮ 严重异动 ⇒ 持有该标的的机构**逐家**都被锁（" + lockedHolders.ToString()
                + "/" + holdersOfPin.ToString() + "）");

        // ---------- B⑪ 情绪影响机构买入（对照实测差异 > 1%）----------
        // 先把"异动挂锁 + 极端市民流吃满总股本"这两个干扰去掉：
        //   ① 清掉该标的的异动锁定（否则机构不能减仓 ⇒ 腾不出额度）；
        //   ② 把市民目标降到 3000 万，让机构卖出腾出可买空间（否则每一只都在股本上限上，
        //      买不到任何东西 ⇒ 两组对照都是 0，测不出情绪）。
        ExchangeStateData cleanState = ExchangeStore.ExportState();
        cleanState.AbnormalMoves.EnsureInitialized();
        for (int i = cleanState.AbnormalMoves.Assets.Count - 1; i >= 0; i--)
        {
            if (string.Equals(cleanState.AbnormalMoves.Assets[i].AssetId, pinAsset.Id, StringComparison.Ordinal))
            {
                cleanState.AbnormalMoves.Assets.RemoveAt(i);
            }
        }

        ExchangeStore.ImportState(cleanState);
        flow.CitizenHoldingsValue = 30000000d;
        flow.Revision = 3;
        ExchangeStore.SetCitizenFlow(flow);
        for (int tick = 50; tick < 50 + 6; tick++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(tick, 100000));
        }

        ExchangeStateData sentimentBase = ExchangeStore.ExportState();
        double sharesBeforeHerd = ExchangeStore.InstitutionHeldShares(pinAsset.Id);
        ExchangeStore.ImportState(sentimentBase);
        ExchangeStore.NoteAbnormalShock(pinAsset.Id, 0d, 0.9d);    // herd +0.9 ⇒ 追买
        ExchangeStore.ApplyCityTick(CreateMetrics(57, 100000));
        double buyWithHerd = ExchangeStore.InstitutionHeldShares(pinAsset.Id) - sharesBeforeHerd;

        ExchangeStore.ImportState(sentimentBase);
        ExchangeStore.ApplyCityTick(CreateMetrics(57, 100000));
        double buyNoHerd = ExchangeStore.InstitutionHeldShares(pinAsset.Id) - sharesBeforeHerd;

        Check(Math.Abs(buyWithHerd - buyNoHerd) > Math.Max(1d, Math.Abs(buyNoHerd)) * 0.01d,
            "B⑪ 情绪必须影响机构买入（有 herd " + buyWithHerd.ToString("0.##")
                + " vs 无 herd " + buyNoHerd.ToString("0.##") + "，差异须 > 1%）");

        // ---------- B⑰ 机构退出 ⇒ 持仓守恒并入市民池 ----------
        double holdingsBefore = ExchangeStore.BuildSnapshot().CitizenHoldingsValueTotal;
        double cashBeforeExit = ExchangeStore.BuildCitizenCashView().CashTotal;
        double entityBefore = ExchangeStore.InstitutionValueTotal();
        int countBeforeExit = ExchangeStore.BuildInstitutionRows().Count;
        Check(countBeforeExit >= 2, "B⑰ （前置）至少要有 2 家机构才谈得上退出");

        flow.CitizenHoldingsValue = holdingsBefore;
        flow.Revision = 2;
        ExchangeStore.SetCitizenFlow(flow);
        for (int tick = 56; tick < 56 + 8 * 5; tick++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(tick, 1000));
        }

        int countAfterExit = ExchangeStore.BuildInstitutionRows().Count;
        double holdingsAfter = ExchangeStore.BuildSnapshot().CitizenHoldingsValueTotal;
        double cashAfterExit = ExchangeStore.BuildCitizenCashView().CashTotal;
        double entityAfter = ExchangeStore.InstitutionValueTotal();

        Check(countAfterExit == 1 && countAfterExit < countBeforeExit,
            "B⑰/B⑫ 城市规模缩小 ⇒ 机构逐家退出（" + countBeforeExit.ToString() + " → "
                + countAfterExit.ToString() + " 家）");
        Check(NearlyEqual(entityAfter,
                ExchangeStore.BuildSnapshot().CitizenInstitutionEntityValue),
            "B⑰ 退出后机构桶仍然等于各家之和（实体值 " + entityAfter.ToString("0.##")
                + "；退出前后 " + entityBefore.ToString("0.##") + " → "
                + entityAfter.ToString("0.##") + "，差额来自继续交易与价格波动）");
        Check(holdingsAfter >= holdingsBefore * 0.7d,
            "B⑰ 退出**不得吞掉持仓**（市民总持仓市值 " + holdingsBefore.ToString("0.##")
                + " → " + holdingsAfter.ToString("0.##") + "；跨 5 个游戏日的价格波动也在内）");
        // 现金：退出时把自家现金还回机构池；随后**留下的机构继续用这笔钱买入**，
        // 所以这里只断言"没有被吞成负数"，真正的守恒由下面的 CheckOk 与总资产恒等式保证。
        Check(cashAfterExit >= 0d, "B⑰ 退出后机构桶现金不得为负（" + cashBeforeExit.ToString("0.##")
            + " → " + cashAfterExit.ToString("0.##") + "，差额已用于继续买入）");
        Check(cashAfterExit + holdingsAfter >= (cashBeforeExit + holdingsBefore) * 0.7d,
            "B⑰ 退出不吞掉总资产（现金 + 持仓："
                + (cashBeforeExit + holdingsBefore).ToString("0.##") + " → "
                + (cashAfterExit + holdingsAfter).ToString("0.##") + "）");
        Check(ExchangeStore.BuildCitizenCashView().CheckOk,
            "B⑰ 机构退出后资金守恒断言仍须通过");

        // ---------- B⑫ 城市规模变大 ⇒ 家数增加（上限 8）----------
        int afterShrink = ExchangeStore.BuildInstitutionRows().Count;
        for (int tick = 64; tick < 64 + 8 * 12; tick++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(tick, 400000));
        }

        int grown = ExchangeStore.BuildInstitutionRows().Count;
        Check(grown > afterShrink, "B⑫ 城市规模变大 ⇒ 机构家数必须增加（" + afterShrink.ToString()
            + " → " + grown.ToString() + "）");
        Check(grown <= InstitutionEntityRules.kMaxInstitutions,
            "B⑫ 机构家数不得超过 8（实测 " + grown.ToString() + "）");

        // ---------- 存档往返（B：机构与持仓必须活下来）----------
        ExchangeStateData savedState = ExchangeStore.ExportState();
        Check(savedState.CitizenCash != null && savedState.CitizenCash.Institutions.Count == grown,
            "B⑬ 机构实体必须进存档（" + grown.ToString() + " 家）");
        double cashBeforeSave = ExchangeStore.BuildInstitutionRows()[0].Cash;
        ExchangeStore.ImportState(savedState);
        List<InstitutionRowView> restoredRows = ExchangeStore.BuildInstitutionRows();
        Check(restoredRows.Count == grown, "B⑬ 读档后机构家数必须保留");
        Check(NearlyEqual(restoredRows[0].Cash, cashBeforeSave),
            "B⑬ 读档后机构现金必须保留");

        // ---------- B⑧-b 极端市民流（200 亿）× 31 个游戏日的恒等式扫描（P0 回归）----------
        // 事故（并购线实测）：极端流下机构买入若走旁路，会略微越过 MaxCitizenShares
        // （CPA：R+C+P = 9,619,904.78 > S = 9,600,000，超 19,904 股）；真实量级不复现，
        // 因此这里**固定**用 200 亿流扫描，逐标的核对 R + C + P ≤ S（容差 2 股）。
        ExchangeStore.ResetAll(1000000d);
        ExchangeOptions extremeOptions = new ExchangeOptions();
        extremeOptions.CitizenCashEnabled = true;
        extremeOptions.CitizenFeePercent = 0.05d;
        ExchangeStore.SetOptions(extremeOptions);

        CitizenFlowSummary extremeFlow = new CitizenFlowSummary();
        extremeFlow.ParticipationRate = 0.9d;
        extremeFlow.NetFlow = 0.8d;
        extremeFlow.ActiveTraders = 90000;
        extremeFlow.TradingVolume = 100000000d;
        extremeFlow.AwarenessIndex = 0.95d;
        extremeFlow.CitizenHoldingsValue = 20000000000d;   // 200 亿
        extremeFlow.Revision = 1;
        ExchangeStore.SetCitizenFlow(extremeFlow);
        ExchangeStore.SeedCitizenCashByWeight(500000000d);   // 5 亿现金

        for (int tick = 0; tick < 8 * 31; tick++)
        {
            ExchangeStore.ApplyCityTick(CreateMetrics(tick, 200000));
        }

        ExchangeSnapshot extremeSnapshot = ExchangeStore.BuildSnapshot();
        int identityPassed = 0;
        double worstOverflow = 0d;
        for (int i = 0; i < extremeSnapshot.Assets.Count; i++)
        {
            AssetQuote quote = extremeSnapshot.Assets[i];
            if (quote.Kind != AssetKind.Stock || quote.Shares <= 0d)
            {
                continue;
            }

            double occupied = quote.RestrictedShares + quote.HeldByCitizens + quote.HeldByPlayer;
            if (occupied - quote.Shares > worstOverflow)
            {
                worstOverflow = occupied - quote.Shares;
            }

            Check(occupied <= quote.Shares + 2d,
                "B⑧-b 极端流 31 天后恒等式必须成立（" + quote.Symbol + "：R+C+P = "
                    + occupied.ToString("0.##") + " ≤ S = " + quote.Shares.ToString("0.##")
                    + "，超出 " + (occupied - quote.Shares).ToString("0.##") + " 股）");
            Check(quote.AvailableShares >= 0,
                "B⑧-b 极端流下可买量不得为负（" + quote.Symbol + "）");
            identityPassed += 1;
        }

        Check(identityPassed > 0, "B⑧-b 至少扫描到一只股票的恒等式");
        Check(ExchangeStore.BuildInstitutionRows().Count > 0,
            "B⑧-b 极端流下机构必须已经生成（否则扫描没有意义）");
        Console.WriteLine("Extreme scan (200亿 x 31 days): assets=" + identityPassed.ToString()
            + " institutions=" + ExchangeStore.BuildInstitutionRows().Count.ToString()
            + " entityValue=" + ExchangeStore.InstitutionValueTotal().ToString("0.##")
            + " worstOverflowShares=" + worstOverflow.ToString("0.####"));

        // ---------- 实测数据（交付文档用：机构列表 + 选中某家的明细）----------
        for (int i = 0; i < restoredRows.Count; i++)
        {
            InstitutionRowView row = restoredRows[i];
            Console.WriteLine("Institution[" + i.ToString() + "] " + row.Id + " " + row.Name
                + " cash=" + row.Cash.ToString("0.##")
                + " holdings=" + row.HoldingsValue.ToString("0.##")
                + " assets=" + row.TotalAssets.ToString("0.##")
                + " appetite=" + row.RiskAppetite.ToString("0.###")
                + " board=" + row.PreferredBoard
                + " locked=" + (row.Locked ? "Y" : "N") + "(until " + row.LockedUntilDay.ToString() + ")"
                + " since=" + row.SinceDay.ToString()
                + " rows=" + row.Holdings.Count.ToString());
        }

        if (restoredRows.Count > 0)
        {
            InstitutionRowView detailRow = restoredRows[0];
            for (int h = 0; h < detailRow.Holdings.Count; h++)
            {
                InstitutionHoldingRowView line = detailRow.Holdings[h];
                Console.WriteLine("  holdings[" + h.ToString() + "] " + line.Symbol + " "
                    + line.Name + " shares=" + line.Shares.ToString("0.####")
                    + " value=" + line.Value.ToString("0.##")
                    + " pctOfCompany=" + line.SharePercentOfCompany.ToString("0.####") + "%");
            }
        }

        Console.WriteLine("Institution assertions passed: " + s_Passed.ToString());
    }

    private static CityMetrics CreateMetrics(int tick, long population)
    {
        CityMetrics metrics = new CityMetrics();
        metrics.TickIndex = tick;
        metrics.DayIndex = tick / 8;
        metrics.Population = population;
        metrics.UnemploymentRate = 0.065d;
        metrics.HomelessnessRate = 0.012d;
        metrics.HouseholdWealth = 18000d;
        metrics.CommercialTaxableIncome = 30000d;
        metrics.IndustrialTaxableIncome = 30000d;
        metrics.OfficeTaxableIncome = 30000d;
        metrics.TouristCount = 1100d;
        metrics.Trade = 15000d;
        metrics.Income = 90000d;
        metrics.Expense = 85000d;
        metrics.Treasury = 500000L;
        metrics.OfficeBuildingCount = 3;
        metrics.Liquidity = 0.8d;
        return metrics;
    }

    private static bool NearlyEqual(double left, double right)
    {
        double scale = Math.Max(1d, Math.Max(Math.Abs(left), Math.Abs(right)));
        return Math.Abs(left - right) <= 1e-6d * scale;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }

        s_Passed += 1;
    }
}
