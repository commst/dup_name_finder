@echo off
chcp 65001 >nul
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 (
  echo [오류] .NET 8 SDK가 설치되어 있지 않습니다.
  echo        winget install Microsoft.DotNet.SDK.8   또는   https://dotnet.microsoft.com/download/dotnet/8.0
  pause
  exit /b 1
)

if /i "%1"=="full" (
  echo 단독 실행 exe 빌드 중 ^(.NET 런타임 포함, 용량 큼^)...
  dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
) else (
  echo 실행 파일 빌드 중 ^(.NET 8 Desktop Runtime 필요^)...
  dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
)

if errorlevel 1 (
  echo 빌드 실패
  pause
  exit /b 1
)
echo.
echo 완료: %~dp0publish\DupNameFinder.exe
pause
