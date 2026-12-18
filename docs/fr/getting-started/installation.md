# Installation

## Télécharger

Chaque version est publiée sur la page des
[Releases du dépôt](https://github.com/JM2K69/Udpcast/releases/latest) :

| Fichier | Où le copier |
|---|---|
| `UdpcastServeur.exe` | Le poste enseignant (ou le PC qui diffuse) |
| `UdpcastClient.exe` | Chaque poste élève |
| `UdpcastGui-x.y.z.zip` | Les deux, avec le README |

Les deux .exe sont **autonomes** : ni .NET ni udpcast à installer, `udp-sender` et `udp-receiver` sont intégrés.
Il suffit de les copier, par exemple dans `C:\Program Files\Udpcast`, sur une clé ou via un partage réseau.

**Prérequis** : Windows 10 ou 11, 64 bits.

## Pare-feu

Au premier lancement, Windows peut demander d'autoriser l'application : acceptez pour les **réseaux privés**
(et de domaine). Vous pouvez aussi cliquer sur **Autoriser dans le pare-feu** dans l'application, qui crée la règle
en une fois (une confirmation administrateur est demandée).

Ports utilisés, tous en UDP :

| Port | Sens | Usage |
|---|---|---|
| 9010 | serveur → postes (multicast 239.255.42.42) | annonces : fichier en cours, taille, empreinte |
| 9011 | postes → serveur | états des postes |
| 9000-9001 | dans les deux sens | données udpcast |

!!! tip "Déploiement sur un parc"
    Pour une salle entière, créez la règle de pare-feu par GPO et copiez `UdpcastClient.exe` par votre outil habituel
    (GPO, script de démarrage, MDT, Intune…). Un raccourci dans le dossier *Démarrage* lance le client à l'ouverture de
    session.

## Mettre à jour

Remplacez les .exe par ceux de la nouvelle version. Les réglages (`%APPDATA%\UdpcastGui`) sont conservés.
Mettez à jour **le serveur et les postes ensemble** : les versions récentes ajoutent des protections au protocole.
