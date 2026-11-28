@echo off
setlocal

REM Compile and run the domain-layer smoke tests with the legacy csc.exe that
REM ships with .NET Framework - no game assemblies, no Unity, no SDK needed.
REM Keep this file ASCII-only.
REM
REM NOTE: every new file under src\Domain MUST be added to the list below.

set CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe

set SRC=%~dp0..\src\Domain
set FILES="%SRC%\ModDiagnostics.cs" "%SRC%\BuildingCatalog.cs" "%SRC%\BuildingRules.cs" "%SRC%\BuildingStore.cs" "%SRC%\TemplateRetryPolicy.cs" "%~dp0DomainSmokeTests.cs"

"%CSC%" /nologo /target:exe /out:"%~dp0DomainSmokeTests.exe" /reference:System.dll /reference:System.Core.dll %FILES%
if errorlevel 1 exit /b 1

"%~dp0DomainSmokeTests.exe"
exit /b %errorlevel%
