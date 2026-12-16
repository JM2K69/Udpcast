@echo off
rem Compile les deux applications en .exe autonomes (aucune installation de .NET sur les postes).
rem Prérequis sur le poste de compilation : SDK .NET 10  ->  winget install Microsoft.DotNet.SDK.10
setlocal
cd /d "%~dp0"

where dotnet >nul 2>nul || (
    echo Le SDK .NET est introuvable. Installez-le avec :  winget install Microsoft.DotNet.SDK.10
    exit /b 1
)

if exist publish rmdir /s /q publish

echo === Serveur ===
dotnet publish src\Udpcast.Serveur -c Release -o publish || exit /b 1
echo === Client ===
dotnet publish src\Udpcast.Client -c Release -o publish || exit /b 1

echo.
echo Termine : publish\UdpcastServeur.exe et publish\UdpcastClient.exe
dir /b publish\*.exe
