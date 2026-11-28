@echo off
setlocal

REM Compile and run the domain-layer smoke tests with the legacy csc.exe that
REM ships with .NET Framework - no game assemblies, no Unity, no SDK needed.
REM Keep this file ASCII-only.
REM
REM NOTE: every new file under src\Domain MUST be added to the list below,
REM otherwise the tests silently compile against a stale subset.

set CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe

set SRC=%~dp0..\src\Domain
set FILES="%SRC%\ExtensionState.cs" "%SRC%\ExtensionRules.cs" "%SRC%\ExtensionStore.cs" "%SRC%\ModDiagnostics.cs" "%SRC%\RegulationRules.cs" "%SRC%\RegulationState.cs" "%SRC%\RegulationEngine.cs" "%SRC%\PolicyCatalog.cs" "%SRC%\ListingSystem.cs" "%SRC%\RegulationSnapshot.cs" "%SRC%\RiskMirrorRules.cs" "%SRC%\FinancialLaw.cs" "%SRC%\FinancialLawRules.cs" "%SRC%\NameFormatRules.cs" "%SRC%\DebtDeathRules.cs" "%SRC%\MoneyFormat.cs" "%~dp0DomainSmokeTests.cs"

"%CSC%" /nologo /target:exe /out:"%~dp0DomainSmokeTests.exe" /reference:System.dll /reference:System.Core.dll %FILES%
if errorlevel 1 exit /b 1

"%~dp0DomainSmokeTests.exe"
exit /b %errorlevel%
