# Udpcast GUI — diffusion de fichiers en multicast pour une salle informatique

Deux applications Windows (C# WPF, thème Fluent Windows 11) construites autour de
[Udpcast](https://www.udpcast.linux.lu/) :

| Application | Rôle |
|---|---|
| **UdpcastServeur.exe** | Poste enseignant : choisit les fichiers (ISO, VHDX, VMDK, OVA…), suit les postes, lance la diffusion |
| **UdpcastClient.exe** | Chaque poste élève : reçoit automatiquement les fichiers annoncés dans son dossier de réception |

Un fichier de 50 Go met le même temps pour 2 postes que pour 30 : il n'est envoyé qu'une fois sur le réseau.

📖 **Documentation** (captures, guide, exemple de rapport) : [français](https://jm2k69.github.io/Udpcast/fr/) ·
[English](https://jm2k69.github.io/Udpcast/en/)

## Fonctionnalités

- Glisser-déposer de fichiers ou de **dossiers entiers** (bouton « Dossier ») : l'arborescence est recréée à l'identique sur les postes, par exemple pour une VM exportée de Hyper-V. Les chemins reçus sont nettoyés et ne peuvent pas sortir du dossier de réception. Tous types de fichiers, tailles > 4 Go.
- Les postes se signalent tout seuls au serveur : liste des postes en ligne, état et progression de chacun.
- Démarrage de l'envoi : quand tous les postes en ligne sont prêts, dès N postes prêts, après un délai, ou à la main (« Démarrer maintenant », qui vaut aussi pour les fichiers suivants de la diffusion).
- **Mode groupes** (« pools ») : salle d'attente. Dès que X postes sont prêts, l'envoi démarre pour ce groupe ; le serveur attend ensuite les X suivants, etc. Un groupe incomplet peut partir après un délai. Les postes en échec retournent en salle d'attente ; après 2 groupes ratés (disque plein, fichier manquant…), un poste est écarté de la diffusion. « Arrêter » en salle d'attente termine normalement la diffusion ; arrêté pendant un envoi, le rapport indique ce que chaque poste du groupe interrompu a reçu.
- **Code de salle** : annonces et états signés (HMAC-SHA256). Un serveur ou un client qui n'a pas le même code est ignoré. Les annonces sont numérotées : une annonce rejouée ou arrivée en retard est écartée.
- **Vérification SHA-256** : l'empreinte est calculée pendant l'envoi et pendant la réception (pas de relecture des 15 Go) ; un fichier différent de l'original est supprimé. Si l'ancienne version est ouverte sur le poste (VM lancée, document affiché), le fichier reçu et vérifié est gardé à côté, sous « nom (2).ext ».
- **Compression gzip sur plusieurs cœurs** (façon pigz : morceaux de 4 Mo compressés en parallèle), profils Aucune / Rapide (gzip 1) / Équilibré (gzip 6) / Maximal (gzip 9), nombre de cœurs réglable. Le client décompresse sans réglage.
- **Débit maximum** appliqué par l'application elle-même (en plus de la limite d'udpcast).
- **Fichiers déjà présents** : chaque poste mémorise l'empreinte de ses fichiers (`%APPDATA%\UdpcastGui\empreintes-client.json`) et signale au serveur ceux qu'il a déjà ; ils ne sont pas renvoyés, et un fichier présent sur tous les postes est sauté. Le serveur calcule l'empreinte des fichiers dès leur ajout, en tâche de fond.
- **Diffusion programmée** à une date et une heure (l'application reste ouverte, le PC ne se met pas en veille ; la fermer demande confirmation), ou lancement par `UdpcastServeur.exe --diffuser` depuis le Planificateur de tâches de Windows.
  Avec `--diffuser`, l'application diffuse la liste enregistrée, écrit le rapport et un journal (`journal-….txt`) dans
  `Documents\Udpcast\Rapports`, puis se ferme avec un code de sortie : **0** tous les fichiers envoyés, reçus et vérifiés
  par tous les postes de la diffusion, **1** diffusion incomplète (un poste en échec, un fichier illisible ou introuvable,
  aucun poste servi, fenêtre fermée à la main) ou liste vide, **2** serveur impossible à démarrer (Udpcast Serveur déjà
  ouvert sur le poste, ou port utilisé par un autre logiciel).
  Sans surveillance, la diffusion s'arrête d'elle-même si aucun poste ne s'est connecté au bout de 10 minutes (postes
  éteints, pare-feu) ; en mode groupes, elle se termine quand plus aucun poste n'attend depuis 10 minutes.
- **Fichier illisible** (droits, fichier chiffré ou verrouillé) : seul ce fichier échoue, la diffusion passe au suivant.
- **Rapport de fin** HTML + CSV dans `Documents\Udpcast\Rapports` : résultat par poste et par fichier, durées, débits, empreintes.
- **Poste lent signalé** : les postes qui font attendre l'émetteur à plusieurs reprises (pertes, pare-feu, disque, câble) apparaissent en orange dans la liste des postes et dans le rapport ; les attentes des 10 premières secondes de chaque fichier, normales, ne comptent pas. Pourcentage de paquets renvoyés affiché pendant l'envoi.
- **Postes élèves** : ils ne se mettent pas en veille pendant une réception ; sans serveur trouvé au bout de quelques secondes, le client affiche les vérifications à faire.
- **Une seule instance** de chaque application par poste : un second lancement ramène la fenêtre déjà ouverte.
- **Clavier** : sur le serveur, Ctrl+O ajoute des fichiers, Ctrl+Maj+O un dossier, Suppr retire le fichier sélectionné, F5 lance la diffusion ; sur le client, Entrée affiche le fichier reçu sélectionné dans l'Explorateur.
- **Français / English** : sélecteur de langue en haut à droite des deux applications (interface, messages, rapport). Tous les textes sont dans `src/Udpcast.Core/Langue.cs`, en français et en anglais côte à côte.
- Fichiers transmis marqués d'une coche verte, ligne grisée ; liste des postes compacte avec pastille de couleur et état écrit en clair.
- Choix de la carte réseau (utile avec VirtualBox/VPN/Hyper-V), règle de pare-feu en un clic, vérification de l'espace disque.
- Réglages mémorisés (`%APPDATA%\UdpcastGui`).
- Nom du poste : celui de Windows, ou la variable d'environnement `UDPCAST_NOM_POSTE` si elle est définie (démonstrations, plusieurs clients sur un PC de test).

## Compiler (sur un PC Windows)

1. Installer le SDK .NET 10 : `winget install Microsoft.DotNet.SDK.10`
2. Double-cliquer sur **`publier.cmd`** (ou `dotnet publish src\Udpcast.Serveur -c Release -o publish`, idem pour le client).
3. Les deux .exe autonomes sont dans `publish\`. Il suffit de les copier sur les postes : rien à installer.

Avec Visual Studio 2026 (requis pour .NET 10) : ouvrir `UdpcastGui.sln`, projet de démarrage Udpcast.Serveur ou Udpcast.Client.

### Publier une version

Pousser un tag de version : GitHub Actions (`.github/workflows/release.yml`) lance le banc de test, compile les
deux .exe avec ce numéro de version et crée la Release (les deux .exe + un zip).

```
git tag v1.6.0
git push origin v1.6.0
```

## Utilisation en salle

1. Choisir un **code de salle** (par exemple le nom de la salle) et le saisir à l'identique sur le serveur et sur chaque poste : les postes n'entendent que le serveur qui a le même code.
2. Sur chaque poste élève : lancer `UdpcastClient.exe` (la première fois, cliquer sur **Autoriser dans le pare-feu** ou accepter la fenêtre du pare-feu Windows).
3. Sur le poste enseignant : lancer `UdpcastServeur.exe`, ajouter les fichiers, vérifier que les postes apparaissent dans la carte « Postes », cliquer sur **Diffuser**.

Ports utilisés (UDP) : 9000-9001 (udpcast), 9010 (annonces multicast 239.255.42.42), 9011 (états des postes).

## Organisation du code

```
src/
  Udpcast.Core/        logique commune, sans WPF (testable sous Linux)
    Protocole.cs         messages JSON du canal de contrôle (annonces, états clients)
    ServeurDiffusion.cs  serveur : balise, suivi des clients, diffusion, mode pools
    ClientReception.cs   client : écoute des annonces, lancement de udp-receiver
    ProcessusUdpcast.cs  pilotage de udp-sender/udp-receiver et lecture de la progression
    outils/              udp-sender.exe et udp-receiver.exe (intégrés à l'application)
  Udpcast.Serveur/     interface WPF du serveur
  Udpcast.Client/      interface WPF du client
  Commun.Wpf/          styles, convertisseurs et icônes partagés
tests/Udpcast.Banc/    banc de test sans interface (serveur + clients sur la boucle locale)
udpcast-src/           sources udpcast 20120424 + correctif pour MinGW-w64 récent
```

### Comment passent les données ?

Par défaut, l'application lit elle-même le fichier et le fournit à `udp-sender` par un tube nommé
(`--file \\.\pipe\...`) : c'est là qu'ont lieu le calcul du SHA-256, la compression et la limitation
de débit. Côté client, `udp-receiver` écrit sur sa sortie standard et l'application écrit le fichier
(décompression, SHA-256, réservation de la place sur le disque). Le **mode direct** (réglages avancés)
revient au fonctionnement classique d'udpcast (`--file chemin`), sans compression ni vérification.

### Pourquoi un canal de contrôle en plus d'udpcast ?

udpcast ne transmet que le contenu d'un fichier : ni son nom, ni sa taille. Le serveur
annonce donc chaque fichier en multicast (petit message JSON sur le port 9010) ; les
clients lancent `udp-receiver` avec le bon nom, puis renvoient leur état au serveur (port 9011).

### Banc de test (Linux ou Windows)

```
UDPCAST_BIN=<dossier contenant udp-sender et udp-receiver> dotnet run --project tests/Udpcast.Banc -- 1
UDPCAST_BIN=... dotnet run --project tests/Udpcast.Banc -- 2 pools intrus gzip
UDPCAST_BIN=... dotnet run --project tests/Udpcast.Banc -- 1 direct
UDPCAST_BIN=... dotnet run --project tests/Udpcast.Banc -- 1 profil=Maximal coeurs=4
dotnet run --project tests/Udpcast.Banc -- mesure <fichier>   (débit de chaque profil de compression sur ce PC)
UDPCAST_BIN=... dotnet run --project tests/Udpcast.Banc -- 1 arbo gzip   (dossier avec arborescence)
dotnet run --project tests/Udpcast.Banc -- chemins                       (chemins hostiles)
dotnet run --project tests/Udpcast.Banc -- rejeu                         (annonces copiées, anciennes ou rejouées)
dotnet run --project tests/Udpcast.Banc -- demo salle-b12 600            (salle simulée PC-02…PC-12 pour un serveur ouvert sur ce PC)
UDPCAST_BIN=... dotnet run --project tests/Udpcast.Banc -- 1 deux     (2e diffusion programmée : tout est déjà présent)
```

## Recompiler udpcast pour Windows

Depuis Linux avec MinGW-w64 : `udpcast-src/compiler-windows.sh`. Deux changements par rapport aux
sources d'origine :
- `threads.h` (`udpcast-src/correctif_mingw64.patch`) : MinGW-w64 fournit désormais `struct timespec` ;
- `senddata.c` (`udpcast-src/correctif_retards_windows.patch`) : les messages « Timeout notAnswered », qui
  désignent les récepteurs en retard, étaient désactivés sous Windows.

## Licence

udpcast est distribué sous GPL-2.0-or-later / BSD-2-Clause ; ses exécutables sont intégrés sans modification
autre que le correctif ci-dessus.
