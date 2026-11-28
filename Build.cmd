@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>&1 || (echo Bitte zuerst das .NET 8 SDK installieren. & pause & exit /b 1)
dotnet publish HdrEdgeDimmer.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "%~dp0publish"
if errorlevel 1 (echo Build fehlgeschlagen. & pause & exit /b 1)
echo Fertig: publish\HdrEdgeDimmer.exe
pause
