@echo off
REM Builds SimpleChatServer.exe and SimpleChatClient.exe (no .NET needed on the target PC).
REM Requires the .NET 8 SDK on THIS computer, and internet the first time (NuGet restore).

echo === Building server ===
dotnet publish SimpleChatServer -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish\Server
if errorlevel 1 goto :error

echo === Building client ===
dotnet publish SimpleChatClient -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish\Client
if errorlevel 1 goto :error

echo.
echo DONE.
echo   publish\Server\SimpleChatServer.exe
echo   publish\Client\SimpleChatClient.exe
pause
exit /b 0

:error
echo.
echo BUILD FAILED. Check that the .NET 8 SDK is installed (dotnet --version).
pause
exit /b 1
