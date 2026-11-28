# Market Model

The market model is intentionally deterministic for a given city timeline. It
does not use wall-clock time or network prices.

## Inputs

Each tick receives:

- population
- unemployment and homelessness rates
- household wealth
- commercial, industrial, and office taxable income
- tourist count
- trade value
- city income and expense
- treasury
- operating financial office count
- game date and tick index

## Factor Scores

Level-based factors are normalized into a bounded score. Change-based factors
compare the current tick with the previous tick:

```text
score = clamp((current - previous) / max(1, abs(previous)) * scale, -2.5, 2.5)
```

Unemployment is inverted, so a falling unemployment rate produces a positive
score. Fiscal balance is computed as:

```text
score = (income - expense) / max(1000, abs(expense))
```

Seasonality uses the game day:

```text
score = sin((day % 365) / 365 * 2 * pi)
```

## Price Return

Each instrument has a set of factor weights. Its return is composed from:

```text
return =
  cityMood
  + meanReversion
  + deterministicNoise
  + seasonalImpact
  + fundamentalImpact
```

The result is capped at 4% per stock tick and 5% per futures tick.

`meanReversion` pulls the quote toward an internal fair value. The fair value
moves gradually with city fundamentals, so the market can trend without losing
all relation to the economy.

The deterministic noise term hashes the asset id and tick index. Loading the
same city state and replaying the same ticks therefore produces the same price
path.

## Liquidity

The runtime reads the number of active office buildings:

```text
liquidity = 0.55 + min(1, officeBuildings / 8) * 0.45
```

At least one office building is required to submit orders. More office buildings
increase simulated volume and the UI liquidity indicator.

## Citizen Participation

The Citizen Finance add-on calculates a city-wide participation rate from
education, household wealth, unemployment, homelessness, and the number of
financial offices. It also derives a net retail flow in the range `-1` to `1`.

The retail contribution to market mood is:

```text
citizenMood = netFlow * participationRate * 0.0035
```

Active citizen traders also add to simulated market volume. This gives the
individual citizen portfolios a visible connection to the shared market without
allowing one simulated citizen to directly move the player's trading account.

Individual citizen positions are generated deterministically from the selected
citizen entity version, game week, household financial state, and the current
shared market quote. This keeps portfolios stable across save reloads without
storing a full brokerage account for every citizen in the save file.

## Positions

Stocks use a multiplier of 1. Futures use a contract multiplier stored on the
instrument.

```text
notional = executionPrice * quantity * multiplier
margin = notional * marginRate / leverage
playerFee = 0
citizenFee = notional * 0.0005
```

Long profit and loss:

```text
pnl = (markPrice - entryPrice) * quantity * multiplier
```

Short profit and loss:

```text
pnl = (entryPrice - markPrice) * quantity * multiplier
```

When a position is closed, its reserved margin is released and the realized
profit or loss is added to free cash.

## Player Currency Sync

The player's free cash is mirrored from `Game.City.PlayerMoney`:

- Opening a position subtracts reserved margin from player money.
- Each market tick calculates unsettled profit or loss and applies that delta
  directly to player money.
- Closing a position returns only the margin and the remaining unsettled profit
  or loss, preventing previously settled profit from being paid twice.
- Player trading fees are always zero.

## Citizen Service Fees

The Citizen Finance add-on charges simulated citizens 0.05% of their trading
volume:

```text
serviceFee = citizenTradingVolume * 0.0005
```

The fee is added directly to player money and recorded in the exchange account as
service fee income. It is kept separate from player trading profit and loss.

## Margin Call

Maintenance margin is currently set to 35% of entry notional. If account equity
falls below the aggregate maintenance requirement, every position is liquidated
at the current bid or ask.

## Futures Roll

Each futures contract has a game-day expiry. When the game reaches that day, the
instrument rolls to a new contract 30 to 60 days ahead and reprices near its
internal fair value.

## Persistence

The runtime writes one JSON file per city name under:

```text
Application.persistentDataPath/FinanceExchange/
```

The snapshot contains account cash, reserved margin, realized profit and loss,
positions, recent fills, quote state, expiry dates, and revision counters.
