# Compiler et publier

## Compiler

Sur un PC Windows :

1. Installer le SDK .NET 10 : `winget install Microsoft.DotNet.SDK.10`.
2. Lancer `publier.cmd` (ou `dotnet publish src\Udpcast.Serveur -c Release -o publish`, idem pour le client).
3. Les deux .exe autonomes sont dans `publish\`.

Avec Visual Studio 2026 : ouvrir `UdpcastGui.sln`, projet de démarrage Udpcast.Serveur ou Udpcast.Client.

## Organisation du code

```
src/
  Udpcast.Core/        logique commune, sans WPF (testable sous Linux)
    Protocole.cs         messages JSON du canal de contrôle (annonces, états)
    ServeurDiffusion.cs  serveur : balise, suivi des postes, diffusion, mode groupes
    ClientReception.cs   client : écoute des annonces, lancement d'udp-receiver
    Langue.cs            tous les textes, en français et en anglais côte à côte
    outils/              udp-sender.exe et udp-receiver.exe (intégrés à l'application)
  Udpcast.Serveur/     interface WPF du serveur
  Udpcast.Client/      interface WPF du client
  Commun.Wpf/          styles, convertisseurs et icônes partagés
tests/Udpcast.Banc/    banc de test sans interface (serveur et postes sur la boucle locale)
udpcast-src/           sources udpcast 20120424 et correctifs pour MinGW-w64
docs/                  cette documentation (Zensical)
```

## Banc de test

Le banc lance un serveur et des postes dans le même processus, sur la boucle locale, et vérifie les fichiers reçus :

```powershell
dotnet run --project tests/Udpcast.Banc -c Release -- 1 gzip
dotnet run --project tests/Udpcast.Banc -c Release -- 2 pools intrus gzip
dotnet run --project tests/Udpcast.Banc -c Release -- 1 direct
dotnet run --project tests/Udpcast.Banc -c Release -- 1 arbo gzip
dotnet run --project tests/Udpcast.Banc -c Release -- chemins
dotnet run --project tests/Udpcast.Banc -c Release -- rejeu
```

Le scénario `demo` simule une salle (PC-02 à PC-12) pour un serveur ouvert sur le PC : c'est lui qui a servi aux
captures de cette documentation.

## Publier une version

Pousser un tag de version : GitHub Actions lance le banc, compile les deux .exe avec ce numéro et crée la Release.

```powershell
git tag v1.13.0
git push origin v1.13.0
```

## Documentation

Le site est construit par [Zensical](https://zensical.org/) : `zensical.toml` (anglais, `docs/en`) et `zensical.fr.toml`
(français, `docs/fr`), les captures et les exemples de rapports étant partagés dans `docs/assets`. Le workflow
`.github/workflows/docs.yml` le publie sur GitHub Pages à chaque modification de `docs/` sur `main`.

```powershell
pip install zensical
Copy-Item docs/assets docs/en/assets -Recurse; Copy-Item docs/assets docs/fr/assets -Recurse
zensical serve                          # anglais
zensical serve -f zensical.fr.toml      # français
```

## Recompiler udpcast

Depuis Linux avec MinGW-w64 : `udpcast-src/compiler-windows.sh`. Deux changements par rapport aux sources d'origine :
`threads.h` (MinGW-w64 fournit désormais `struct timespec`) et `senddata.c` (les messages « Timeout notAnswered », qui
désignent les récepteurs en retard, étaient désactivés sous Windows).

udpcast est distribué sous GPL-2.0-or-later / BSD-2-Clause.
