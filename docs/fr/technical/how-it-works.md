# Fonctionnement

## Deux canaux

udpcast ne transmet que le **contenu** d'un fichier : ni son nom, ni sa taille. Udpcast GUI ajoute donc un **canal de
contrôle** à côté des données :

```mermaid
sequenceDiagram
    participant S as Udpcast Serveur
    participant P as Postes (Udpcast Client)
    loop environ chaque seconde
        S-)P: annonce (multicast 239.255.42.42:9010) : fichier, taille, empreinte
        P-)S: état (UDP 9011) : prêt, réception 42 %, fichiers déjà présents…
    end
    S->>S: lance udp-sender (fichier lu par l'application)
    P->>P: lance udp-receiver avec le bon nom
    S-)P: données udpcast (ports 9000-9001)
    P-)S: état : vérification, puis terminé
```

- Le serveur **annonce** la diffusion en cours en multicast, environ une fois par seconde.
- Chaque poste **répond** par son état. Le serveur sait ainsi qui est en ligne, prêt, en cours ou en erreur, et quels
  postes ont déjà un fichier.
- Pour chaque fichier, le serveur lance `udp-sender` et les postes lancent `udp-receiver` avec le bon nom.

## Chemin des données

L'application lit elle-même le fichier et le fournit à `udp-sender` par un tube nommé. C'est là qu'ont lieu le calcul
du SHA-256, la compression et la limitation de débit. Côté poste, `udp-receiver` écrit sur sa sortie standard et
l'application écrit le fichier : décompression, SHA-256, réservation de la place sur le disque. Il n'y a donc **aucune
relecture** des fichiers pour les vérifier.

Le **mode de secours** (réglages avancés) revient au fonctionnement classique d'udpcast (`udp-sender --file`), sans
compression ni vérification.

## Sécurité

- **Code de salle** : les annonces et les états sont signés (HMAC-SHA256 avec une clé dérivée du code). Un message d'un
  autre code, ou modifié, est ignoré.
- **Anti-rejeu** : les annonces sont numérotées ; une annonce rejouée ou arrivée en retard est écartée.
- **Chemins** : les noms reçus du réseau sont nettoyés et ne peuvent pas sortir du dossier de réception.
- **Intégrité** : un fichier dont l'empreinte diffère de celle du serveur est supprimé. Sans empreinte reçue, il n'écrase
  pas une version existante.

!!! warning "Ce que le code de salle ne fait pas"
    Le code de salle authentifie le canal de contrôle ; les données udpcast elles-mêmes ne sont pas chiffrées. Ne diffusez
    pas de données confidentielles sur un réseau partagé.

## Fichiers déjà présents

Chaque poste mémorise l'empreinte de ses fichiers (`%APPDATA%\UdpcastGui\empreintes-client.json`) et signale au serveur
ceux qu'il a déjà. Ils ne lui sont pas renvoyés, et un fichier présent sur tous les postes est sauté. Le serveur garde
de même les empreintes de ses fichiers (`empreintes-serveur.json`), recalculées si un fichier change.

## Fichiers et dossiers utilisés

| Emplacement | Contenu |
|---|---|
| `%APPDATA%\UdpcastGui\serveur.json` | réglages et liste des fichiers du serveur |
| `%APPDATA%\UdpcastGui\client.json` | réglages du client |
| `%APPDATA%\UdpcastGui\empreintes-*.json` | empreintes déjà calculées |
| `Documents\Udpcast\Rapports` | rapports HTML et CSV, journaux de `--diffuser` |
| `<dossier de réception>\*.udpcast-part` | fichier en cours de réception |

## Nom du poste

Le serveur et les postes s'affichent sous le nom Windows du PC. La variable d'environnement `UDPCAST_NOM_POSTE`, si elle
est définie, le remplace : utile pour une démonstration, ou pour lancer plusieurs clients sur un même PC de test.
