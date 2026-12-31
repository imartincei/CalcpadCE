@echo off
if not defined CALCPAD_DOTNET set "CALCPAD_DOTNET=dotnet"
"%CALCPAD_DOTNET%" "%~dp0..\bin\Cli.dll" %*
