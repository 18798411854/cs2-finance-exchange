# Master snapshot contract check (contract 19 v2.7).
#
# Purpose: prevent "added a field to the model but forgot to write it to JSON".
# It statically compares every PropertyName("...") literal in the main mod's
# snapshot writer against an expected list, and additionally warns when a
# written key is not declared in ui\src\exchange\types.ts.
#
# Two areas (strategy B, decided 2026-11-04):
#   core = the $expected list below, frozen. Missing/renamed core key => FAIL.
#   ext  = the single top-level "ext" object. Key names listed in
#          snapshot-ext-keys.txt may be written freely and are NOT counted.
#          New gameplay data goes there; no baseline re-run needed.
#
# Keep this file ASCII-only.
$ErrorActionPreference = 'Stop'

$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$writerPath = Join-Path $root 'src\UI\ExchangeSnapshotWriter.cs'
$typesPath = Join-Path $root 'ui\src\exchange\types.ts'

if (-not (Test-Path $writerPath)) {
    Write-Host ("snapshot writer not found: " + $writerPath)
    exit 1
}

# ---- Expected JSON keys (must match the writer exactly) ----
$expected = @(
    # 股价异动监管（AbnormalMoveRules）：顶层 1 键 + 每标的 7 键。
    # abnormalWindowDays = 本组预告距离对应的窗口（3 = 一般 ±20% / 5 = 严重 ±60%）：
    # 两个距离取的是"3 日与 5 日里更近的那个"，没有这个键界面说不清是哪个口径。
    'abnormalLockedUntilDay', 'abnormalMoveLevel', 'abnormalMoveNotices', 'abnormalWindowDays',
    # 股价异动面板（abnormal）：顶层对象 + 每行 17 键。UI 契约见
    # subprojects\ExchangeExtension\docs\ABNORMAL-TAB-CONTRACT.md。
    'abnormal', 'ready', 'failureReason', 'rows',
    'windowDays', 'cumulativeDeviationPercent', 'detectedDay', 'releaseDay', 'released',
    'severity', 'trigger', 'announcementTitle', 'announcementBody',
    'forecastTriggerKind', 'percentToDownTrigger', 'percentToUpTrigger',
    'account', 'action', 'activeCitizenTraders', 'advancers', 'appliedImpact', 'ask',
    'assetCount', 'assetId', 'assets', 'atRiskCount', 'availableMargin',
    'bankAvailableCredit', 'bankCreditScore', 'bankDepositRatePercent', 'bankLoanRatePercent',
    'baseValue', 'bid', 'bondDaysToMaturity', 'bondIssueCap', 'bondPricePercent', 'bondYieldPercent',
    'buildingReady', 'candles', 'canUpgrade', 'cash', 'change', 'changePercent',
    # K 线多周期（v0.5.3）：'candles' 的伴生时刻数组 + 日线序列（日K/周K 的数据源）。
    # 272 + 3 = 275 keys.
    'candleTimes', 'dailyCandles', 'dailyCandleTimes',
    'citizenFeePercent', 'citizenFloatPercent', 'citizenHoldingQuantity', 'citizenHoldingValue',
    'citizenNetFlow', 'citizenParticipation', 'citizenServiceFees', 'citizenSharePercent',
    'cityBank', 'cityBond', 'cityName', 'code', 'constituentCount', 'count', 'dailyLimitDown', 'dailyLimitUp',
    'dayIndex', 'daysToExpiry', 'decliners',
    # 已退市（被并购吸收）。事故：领域层 0.5.4 就标了退市，但快照从没下发 ⇒ 界面无法置灰、
    # 无法禁用下单，玩家看到"两家公司合并后还在分开交易"。每标的 1 个键，316 + 1 = 317 键。
    'delisted',
    # Risk warning and delisting (Shanghai/Shenzhen listing rules, chapter 9).
    # 9 per-asset keys: state code / state label / name prefix / reason / state since day /
    # delisting-period days remaining / delisting-period progress / limited-price flag /
    # "opening blocked" flag. The UI must not re-derive these from `delisted` alone,
    # because the delisting *period* is tradeable (sell-only) while `delisted` is not.
    # 319 + 9 = 328 keys; the printed "writer keys" line is authoritative.
    'riskState', 'riskStateName', 'riskPrefix', 'riskReason', 'riskStateSinceDay',
    'riskDelistingDaysRemaining', 'riskDelistingDayIndex', 'riskDelistingLimited',
    'riskBlocksOpening',
    # New listing (v0.5.5): no price limit during the first 5 game days + restricted shares.
    # 6 per-asset keys: days left without a daily band / restricted share count / restricted
    # percent of total / next release day / free-float shares (turnover denominator) / the
    # latest listing announcement text. 328 + 6 = 334 keys; the printed "writer keys" line
    # is authoritative.
    'listingNoLimitDays', 'restrictedShares', 'restrictedPercent', 'restrictedReleaseDay',
    'freeFloatShares', 'listingNotice',
    # Capital actions (listed-company offering / buyback cancellation, CapitalActionRules):
    # 1 per-asset key (the latest announcement text, kept SEPARATE from listingNotice so a
    # share-release notice can never overwrite "total shares went from A to B") + 1 top-level
    # array (capitalActions) whose rows reuse dayIndex / assetId / symbol / kind / shares /
    # price / message / restrictedShares / freeFloatShares and add only `sharesBefore`
    # (the pre-event share count). The printed "writer keys" line is authoritative.
    'capitalActionNotice', 'capitalActions', 'sharesBefore',
    # Total-shares hard cap (0.5.5 defect fix): 3 per-asset keys. availableShares is the buyable
    # amount = max(0, shares - restrictedShares - heldByCitizens - heldByPlayer), floored to whole
    # shares with the SAME integer semantics the order gate uses. The UI must not re-derive it.
    # 362 + 3 = 365 keys; the printed "writer keys" line is authoritative.
    'availableShares', 'heldByPlayer', 'heldByCitizens',
    # Order-to-lot + board access (real A-share rules mapped to the game): 5 per-asset keys.
    # board = the Board enum code (main / riskWarning / growth) -- the UI must NOT infer the board
    # from priceLimitPercent (the market-wide default band is regulator-writable).
    # lotSizeShares / minBuyLots / minBuyShares come from the same BoardAccessRules arithmetic the
    # order gate uses (futures emit 0 = not applicable); retailCanBuy is the citizen-side gate.
    'board', 'lotSizeShares', 'minBuyLots', 'minBuyShares', 'retailCanBuy',
    'deposit', 'depthNotional', 'direction', 'displayName',
    'durationDays', 'entryPrice', 'equity', 'exchange', 'exchangeLevel', 'expiryDay', 'factor',
    # 拆账：交易所账户余额（钱包软上限之外的钱）。总资产 = cash（钱包）+ exchangeReserve。
    # 278 + 1 = 279 keys.
    'exchangeReserve',
    'factors', 'fee', 'fills', 'gainsProgress', 'gainsRequiredForNext', 'haltReason', 'hasPosition',
    'history', 'id', 'impact', 'impactPercent', 'investmentGains', 'isLocalListing', 'isPaused',
    'kind', 'label', 'lastAccrualDay', 'lastBankOperationAmount', 'lastBankOperationStatus',
    'lastBondOperationAmount', 'lastBondOperationStatus',
    'lastDayIndex', 'lastSymbol', 'level', 'leverage', 'liquidations', 'liquidity',
    'listedCompanyCount', 'loan', 'magnitudePercent', 'maintenanceMargin', 'margin', 'marginCall',
    'marginRate', 'marginUsed', 'marketEventMode', 'marketEventOptions', 'marketEvents',
    'marketHalted', 'marketIndex', 'marketOpen', 'markPrice', 'maxLevel', 'message', 'multiplier',
    # Futures index (v0.6.0): a SECOND, fully independent index next to marketIndex.
    # 1 new top-level key (futuresIndex) + 1 new inner key (dailyClose, the settled daily
    # close point the futures index records at each day roll). The other 16 inner keys
    # reuse marketIndex's names on purpose, so the UI shares one renderer and the stock
    # index JSON stays byte-identical. 399 + 2 = 401 keys; the printed line is authoritative.
    'futuresIndex', 'dailyClose',
    'name', 'netImpactPercent', 'officeBuildingCount', 'openInterest', 'overdueDays',
    'playerAffected', 'positionQuantity', 'positions', 'positionSide', 'previousClose', 'price',
    'priceLimitPercent', 'quantity', 'realizedPnl', 'regulatorCollectedTotal', 'regulatorTax',
    'remainingDays', 'returnOnMargin', 'revision', 'riskPercent', 'riskSymbol', 'scope', 'sector',
    'serviceFeeIncome', 'serviceUnlock', 'sessionHigh', 'sessionLow', 'sessionOpen',
    'settlementDaysUntilNext', 'settlementEnabled', 'settlementEstimateCount',
    'settlementEstimateNotional', 'settlementPendingCount', 'settlementRecords', 'side',
    # v0.5.4 缺陷①：总股本。领域层与 types.ts 一直有它，但写入器从没写过 ⇒ 界面永远 undefined。
    # 277 + 1 = 278 keys.
    'shares',
    'startingCapital', 'statusMessage', 'summary', 'suspended', 'suspendReason', 'symbol', 'target',
    'issueDay', 'issuePricePercent', 'issueTotal', 'maturityDay', 'playerHolding',
    'leaderboard', 'leaderboardEnabled', 'leaderboardKeepDays', 'reason', 'turnoverPercent',
    # Contract 21 v2.9: the two live leaderboard thresholds, so the UI empty-state copy
    # can show the *actual* values instead of hard-coding 7 / 20.   272 + 2 = 274 keys.
    'leaderboardChangePercent', 'leaderboardTurnoverPercent',
    'cumulative3DayPercent', 'turnoverAmount', 'buySeats', 'sellSeats', 'amount', 'isPlayer',
    'bondCitizenFlow', 'citizenHolding', 'citizenCouponPaid',
    'citizenLoanRatePercent', 'citizenLoanTermDays',
    'loanInstallmentIndex', 'loanInstallmentTotal', 'loanNextInstallmentDay',
    'loanOverdueDays', 'loanPeriodDue', 'loanPrepaymentPenalty',
    'loanAuctionAssetCount', 'loanAuctionMarketValue', 'loanAuctionClaim',
    'citizenLoanBook', 'citizenLoanBookCount', 'borrowerName', 'termDays',
    'interestPaid', 'loanApprovalMode', 'loanPendingApplications', 'loanPendingCount', 'loanApprovalHistory',
    'lastLoanApprovalStatus', 'applicationId', 'decision', 'reason',
    'paidInstallments', 'installmentTotal', 'outstandingPrincipal', 'overdueDays', 'ratePercent', 'day', 'amount',
    'loanAuctionExpectedRecovery', 'loanAuctionHaircutPercent', 'loanAuctionCoveragePercent',
    'citizenLoans', 'pendingDisposals', 'auctionRecords', 'auctionAvailable',
    'auctionRequireApproval', 'auctionPendingCount', 'lastAuctionStatus',
    'lastAuctionRecovered', 'lastAuctionWriteOff', 'borrowerCount', 'principalOutstanding',
    'interestReceivable', 'penaltyReceivable', 'overdueCount', 'recovered', 'badDebt',
    'totalLent', 'recoveryRatePercent', 'citizenId', 'owedPrincipal', 'owedInterest',
    'owedPenalty', 'totalOwed', 'auctionableHoldingsValue', 'claimed', 'writeOff',
    'mergerProposals', 'mergerRecords', 'mergerPendingCount', 'mergerApprovalRequired',
    'lastMergerStatus', 'proposalId', 'acquirerId', 'acquirerName', 'targetId', 'targetName',
    'premiumPercent', 'newGroupName', 'proposedDay', 'acquirerMarketCap', 'targetMarketCap',
    'approved',
    'taxBonusPercent', 'totalFees', 'totalInterestEarned', 'totalInterestPaid', 'totalLoss',
    'totalBought', 'totalCouponPaid', 'totalNotional', 'totalSold', 'totalTaxBonus', 'totalUpkeepPaid',
    'tradingFeePercent', 'turnover', 'active', 'couponPercent',
    'unchanged', 'uniqueUnlock', 'unlockCurrent', 'unlockDescription', 'unlocked', 'unlockProgress',
    'unlockRequired', 'unrealizedPnl', 'upgradeCost', 'upkeep', 'value', 'volatility', 'volume',
    # Contract 34 v1.0: citizen / institution total holdings and frozen (T+1 / T+3) market value.
    # Eight AGGREGATE keys only (never per instrument), so the contract is 264 + 8 = 272 keys.
    'citizenHoldingsValueRetail', 'citizenHoldingsValueAffluent', 'citizenHoldingsValueInstitution',
    'citizenHoldingsValueTotal',
    'citizenFrozenValueRetail', 'citizenFrozenValueAffluent', 'citizenFrozenValueInstitution',
    'citizenFrozenValueTotal',
    # Citizen / institution REAL cash pool (rework A): 13 AGGREGATE keys.
    # Three buckets' cash + cash total + three buckets' total assets (= cash + holdings value)
    # + assets total + the last daily income / expense / net inflow + cumulative fees paid
    # + whether the pool is engaged. The holdings value is NOT duplicated: the UI keeps using
    # the existing citizenHoldingsValue* keys for the "holdings" column.
    'citizenCashRetail', 'citizenCashAffluent', 'citizenCashInstitution', 'citizenCashTotal',
    'citizenAssetsRetail', 'citizenAssetsAffluent', 'citizenAssetsInstitution', 'citizenAssetsTotal',
    'citizenDailyIncome', 'citizenDailyExpense', 'citizenDailyNetInflow',
    'citizenFeePaidTotal', 'citizenCashEngaged',
    # Institution entities (rework B): 12 NEW unique keys.
    # institutions = per-entity array (each row: id / name / cash / holdingsValue / totalAssets /
    # riskAppetite / preferredBoard / locked / lockedUntilDay / sinceDay + a NESTED holdings array
    # whose rows are assetId / symbol / name / shares / value / sharePercentOfCompany).
    # The nested rows carry the entity's REAL share counts (not aggregate-value x weight) and are
    # capped at the top 20 by market value, so the key count grows with the number of institutions
    # (<= 8), never with the number of instruments.
    # citizenInstitutionEntityValue = sum of all entities' holdings (aggregate identity);
    # institutionNotice = the latest "entity entered/left the market" announcement.
    'institutions', 'holdingsValue', 'totalAssets', 'riskAppetite', 'preferredBoard',
    'locked', 'lockedUntilDay', 'sinceDay', 'holdings', 'sharePercentOfCompany',
    'citizenInstitutionEntityValue', 'institutionNotice',
    # Auction + overnight orders (AUCTION-OVERNIGHT-DESIGN.md section 5):
    # 8 aggregate keys (current phase / label / remaining minutes / virtual match price /
    # virtual volume / unmatched volume / book imbalance / overnight order count)
    # + the order-list array and the three new per-row fields of that array
    # (owner = player|citizen, filledQuantity, isOvernight).
    # This line adds 13 keys (baseline was 277); the printed "writer keys" line is authoritative.
    'auctionPhase', 'auctionPhaseLabel', 'auctionRemainingMinutes',
    'auctionVirtualPrice', 'auctionVirtualVolume', 'auctionUnmatchedVolume',
    'auctionImbalance', 'overnightOrderCount', 'auctionOrders',
    'owner', 'filledQuantity', 'cancelable', 'isOvernight',
    # Closing auction / overnight close orders:
    # 1 new per-row field on auctionOrders (intent = open|close) and 1 new per-position
    # field (frozenQuantity = shares locked by pending close auction orders).
    # Two new keys only; the printed "writer keys" line is authoritative (expected 318).
    'intent', 'frozenQuantity',
    # Sealed orders at the daily price limit (docs\SEALED-ORDER-DESIGN.md section 4):
    # 4 per-asset keys (buy/sell queued volume + the citizen share of each side; the player
    # share is 100 - citizen, so no extra player keys) + 2 top-level totals in 10k units
    # (sealedBuyValueTotal / sealedSellValueTotal). This block adds 6 keys;
    # the printed "writer keys" line is authoritative (expected 298).
    'sealedBuyVolume', 'sealedSellVolume',
    'sealedBuyCitizenPercent', 'sealedSellCitizenPercent',
    'sealedBuyValueTotal', 'sealedSellValueTotal',
    # Player's own sealed orders (the per-order array the cancel button reads):
    # 1 array key + 3 new row fields (orderId / queuePosition / placedDay; side / quantity /
    # price / cancelable / assetId / symbol already existed). 298 + 4 = 302 keys.
    'playerSealedOrders', 'orderId', 'queuePosition', 'placedDay',
    # 5% block-holder lock (plan B: the three citizen buckets stand in for the holders).
    # 9 AGGREGATE keys only: threshold / lock length in days / locked-instrument count /
    # per-bucket locked count / per-bucket minimum remaining days. Never per instrument,
    # so the key count does not grow with the number of instruments.
    # The printed "writer keys" line is authoritative.
    'blockHolderThresholdPercent', 'blockHolderLockDays', 'blockHolderLockedAssetCount',
    'blockHolderRetailLockedCount', 'blockHolderAffluentLockedCount', 'blockHolderInstitutionLockedCount',
    'blockHolderRetailMinRemainingDays', 'blockHolderAffluentMinRemainingDays',
    'blockHolderInstitutionMinRemainingDays',
    # Clock binding + trading session state (contract 8 v1.3).
    # The UI must NOT infer "clock connected" from auctionPhase == 0 (0 also means
    # "weekend close"), so these 14 domain values have to actually reach the JSON.
    # 302 + 14 = 316 keys; the printed "writer keys" line is authoritative.
    'clockReady', 'clockInferred', 'clockSource', 'clockUnavailableReason', 'clockStatus',
    'nightSession', 'tradingSessionState', 'tradingSessionLabel', 'tradingSessionNextOpen',
    'tradingSessionOpen', 'tradingSessionDayOfWeek', 'tradingSessionMinutes',
    'tradingSessionEnabled', 'closeOnWeekends'
)

$writerText = [System.IO.File]::ReadAllText($writerPath, [System.Text.Encoding]::UTF8)
$matches = [regex]::Matches($writerText, 'PropertyName\("([^"]+)"\)')
$actual = @()
foreach ($m in $matches) {
    $name = $m.Groups[1].Value
    if ($actual -cnotcontains $name) {
        $actual += $name
    }
}

$failures = 0
$missing = @()
foreach ($name in $expected) {
    if ($actual -cnotcontains $name) {
        $missing += $name
    }
}

# ---- Optional extension area (strategy B, decided 2026-11-04) ----
# Core = $expected, frozen. Anything named in snapshot-ext-keys.txt is optional:
# it may be written without touching $expected, and it is not counted.
# Rules and rationale live in that file's header.
$extPath = Join-Path $PSScriptRoot 'snapshot-ext-keys.txt'
$ext = @()
if (Test-Path -LiteralPath $extPath) {
    foreach ($line in [System.IO.File]::ReadAllLines($extPath, [System.Text.Encoding]::UTF8)) {
        # Strip inline comments so "key   # why" works too.
        $key = $line
        $hash = $key.IndexOf('#')
        if ($hash -ge 0) { $key = $key.Substring(0, $hash) }
        $key = $key.Trim()
        if ($key.Length -eq 0) { continue }
        if ($ext -cnotcontains $key) { $ext += $key }
    }
}

$actualCore = @()
$extWritten = 0
foreach ($name in $actual) {
    if ($name -eq 'ext') { continue }
    if ($ext -ccontains $name) { $extWritten += 1; continue }
    $actualCore += $name
}

$undeclared = @()
foreach ($name in $actualCore) {
    if ($expected -cnotcontains $name) {
        $undeclared += $name
    }
}

Write-Host ("writer keys   : " + $actual.Count + " (core " + $actualCore.Count + " + ext " + $extWritten + ")")
# The $expected list above has a few historical duplicates (404 entries / 401 unique).
# Report the unique count so the number matches the authoritative "writer keys" line.
$expectedUnique = ($expected | Sort-Object -Unique).Count
Write-Host ("expected keys : " + $expectedUnique + " (core only; ext entries are optional)")

if ($missing.Count -gt 0) {
    $failures += 1
    Write-Host ("  MISSING in writer: " + ($missing -join ', '))
}

if ($undeclared.Count -gt 0) {
    $failures += 1
    Write-Host ("  NOT REGISTERED (writer writes it, list does not): " + ($undeclared -join ', '))
}

# ---- types.ts coverage (warning only: the UI declares what it uses) ----
if (Test-Path $typesPath) {
    $typesText = [System.IO.File]::ReadAllText($typesPath, [System.Text.Encoding]::UTF8)
    $warnings = 0
    foreach ($name in $actual) {
        if ($typesText.IndexOf($name + ':') -lt 0 -and $typesText.IndexOf($name + '?:') -lt 0) {
            $warnings += 1
            if ($warnings -le 5) {
                Write-Host ("  WARN not declared in types.ts: " + $name)
            }
        }
    }

    Write-Host ("types.ts undeclared keys (warning): " + $warnings)
}
else {
    Write-Host "types.ts not found (skipped)"
}

# ---- 借款人数 / 未偿本金：快照键 <-> UI 读取字段 必须同名（v3.22）----
# 事故：bank panel showed 借款人数 0 while the detail list had 21 rows. One half of that
# bug class is a name mismatch between the writer and the UI (the UI then reads undefined
# and renders its default 0). Pin the three places to the same identifiers.
$appPath = Join-Path $root 'ui\src\exchange\ExchangeApp.tsx'
if (Test-Path -LiteralPath $appPath) {
    $appText = [System.IO.File]::ReadAllText($appPath, [System.Text.Encoding]::UTF8)
    $uiReadFailures = 0
    foreach ($token in @('borrowerCount', 'principalOutstanding', 'interestReceivable')) {
        if ($appText.IndexOf('loans.' + $token) -lt 0) {
            $uiReadFailures += 1
            Write-Host ("  UI DOES NOT READ: loans." + $token)
        }
    }

    if ($uiReadFailures -eq 0) {
        Write-Host "loan summary field names (writer <-> types.ts <-> UI): PASS"
    }
    else {
        $failures += 1
        Write-Host ("loan summary field names (writer <-> UI): FAIL (" + $uiReadFailures + " field(s))")
    }
}
else {
    Write-Host "ExchangeApp.tsx not found (skipped)"
}

if ($failures -eq 0) {
    Write-Host ("snapshot contract: PASS (" + $expectedUnique + " core keys + " + $extWritten + " ext)")
    exit 0
}

Write-Host ("snapshot contract: FAIL (" + $failures + " problem group(s))")
exit 1
