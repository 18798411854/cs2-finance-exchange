@echo off
setlocal

REM Probe for the "close at 15:00 cannot place a close auction order" bug.
REM Standalone executable: it is NOT part of run-domain-tests.cmd.
REM Keep this file ASCII-only.

set CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe

"%CSC%" /nologo /target:exe /out:"%~dp0AuctionCloseProbe.exe" /reference:System.dll /reference:System.Core.dll "%~dp0..\src\Domain\Models.cs" "%~dp0..\src\Domain\ModDiagnostics.cs" "%~dp0..\src\Domain\StockExchangeProgression.cs" "%~dp0..\src\Domain\MarketEngine.cs" "%~dp0..\src\Domain\TradingEngine.cs" "%~dp0..\src\Domain\ExchangeStore.cs" "%~dp0..\src\Domain\TradingSessionRules.cs" "%~dp0..\src\Domain\MarketEventRules.cs" "%~dp0..\src\Domain\SettlementRules.cs" "%~dp0..\src\Domain\CityBankRules.cs" "%~dp0..\src\Domain\CityBondRules.cs" "%~dp0..\src\Domain\LeaderboardRules.cs" "%~dp0..\src\Domain\CitizenLoanRules.cs" "%~dp0..\src\Domain\CitizenTiers.cs" "%~dp0..\src\Domain\CitizenLoanBook.cs" "%~dp0..\src\Domain\CitizenLoanApproval.cs" "%~dp0..\src\Domain\MoneyChunking.cs" "%~dp0..\src\Domain\WalletLedger.cs" "%~dp0..\src\Domain\MergerRules.cs" "%~dp0..\src\Domain\AuctionRules.cs" "%~dp0..\src\Domain\AuctionBook.cs" "%~dp0..\src\Domain\SealedOrderBook.cs" "%~dp0..\src\Domain\RiskWarningRules.cs" "%~dp0..\src\Domain\ListingRules.cs" "%~dp0..\src\Domain\BlockHolderLockRules.cs" "%~dp0..\src\Domain\ListedCompanyLink.cs" "%~dp0AuctionCloseProbe.cs"
if errorlevel 1 exit /b 1

"%~dp0AuctionCloseProbe.exe" %*
exit /b %errorlevel%
