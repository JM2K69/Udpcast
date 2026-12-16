#!/bin/sh
# Compile udp-sender.exe et udp-receiver.exe (Windows 64 bits) depuis Linux avec MinGW-w64,
# puis les copie dans src/Udpcast.Core/outils/.
# Prérequis (Debian/Ubuntu) : sudo apt install gcc-mingw-w64-x86-64 make
set -e
ici=$(cd "$(dirname "$0")" && pwd)
build=$(mktemp -d)
cp -r "$ici/udpcast-20120424/." "$build/"
cd "$build"
./configure --host x86_64-w64-mingw32 >/dev/null
make >/dev/null
x86_64-w64-mingw32-strip udp-sender.exe udp-receiver.exe
cp udp-sender.exe udp-receiver.exe "$ici/../src/Udpcast.Core/outils/"
echo "OK : udp-sender.exe et udp-receiver.exe copiés dans src/Udpcast.Core/outils/"
