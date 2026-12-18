# Building and releasing

## Building

On a Windows PC:

1. Install the .NET 10 SDK: `winget install Microsoft.DotNet.SDK.10`.
2. Run `publier.cmd` (or `dotnet publish src\Udpcast.Serveur -c Release -o publish`, same for the client).
3. Both self-contained .exe files are in `publish\`.

With Visual Studio 2026: open `UdpcastGui.sln`, startup project Udpcast.Serveur or Udpcast.Client.

## Code layout

```
src/
  Udpcast.Core/        shared logic, no WPF (testable on Linux)
    Protocole.cs         JSON messages of the control channel (announcements, statuses)
    ServeurDiffusion.cs  server: beacon, computer tracking, broadcast, group mode
    ClientReception.cs   client: listening to announcements, starting udp-receiver
    Langue.cs            every text, in French and English side by side
    outils/              udp-sender.exe and udp-receiver.exe (built into the application)
  Udpcast.Serveur/     WPF interface of the server
  Udpcast.Client/      WPF interface of the client
  Commun.Wpf/          shared styles, converters and icons
tests/Udpcast.Banc/    headless test bench (server and computers on the loopback)
udpcast-src/           udpcast 20120424 sources and patches for MinGW-w64
docs/                  this documentation (Zensical)
```

## Test bench

The bench runs a server and computers in one process, on the loopback, and checks the received files:

```powershell
dotnet run --project tests/Udpcast.Banc -c Release -- 1 gzip
dotnet run --project tests/Udpcast.Banc -c Release -- 2 pools intrus gzip
dotnet run --project tests/Udpcast.Banc -c Release -- 1 direct
dotnet run --project tests/Udpcast.Banc -c Release -- 1 arbo gzip
dotnet run --project tests/Udpcast.Banc -c Release -- chemins
dotnet run --project tests/Udpcast.Banc -c Release -- rejeu
```

The `demo` scenario simulates a room (PC-02 to PC-12) for a server open on the PC: it was used for the screenshots of
this documentation.

## Releasing a version

Push a version tag: GitHub Actions runs the bench, builds both .exe files with that number and creates the Release.

```powershell
git tag v1.13.0
git push origin v1.13.0
```

## Documentation

The site is built by [Zensical](https://zensical.org/): `zensical.toml` (English, `docs/en`) and `zensical.fr.toml`
(French, `docs/fr`), with screenshots and example reports shared in `docs/assets`. The
`.github/workflows/docs.yml` workflow publishes it to GitHub Pages on every change of `docs/` on `main`.

```powershell
pip install zensical
Copy-Item docs/assets docs/en/assets -Recurse; Copy-Item docs/assets docs/fr/assets -Recurse
zensical serve                          # English
zensical serve -f zensical.fr.toml      # French
```

## Rebuilding udpcast

From Linux with MinGW-w64: `udpcast-src/compiler-windows.sh`. Two changes from the original sources: `threads.h`
(MinGW-w64 now provides `struct timespec`) and `senddata.c` (the "Timeout notAnswered" messages, which name the late
receivers, were disabled on Windows).

udpcast is distributed under GPL-2.0-or-later / BSD-2-Clause.
