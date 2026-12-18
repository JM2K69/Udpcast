# Le serveur

**Udpcast Serveur** s'ouvre sur le poste enseignant. Sa fenêtre a quatre zones : les fichiers à diffuser, les postes de
la salle, la progression et les réglages.

![Udpcast Serveur avant une diffusion](../assets/screenshots/server-room.fr.png)

## Fichiers à diffuser

| Action | Comment |
|---|---|
| Ajouter des fichiers | **Ajouter**, ++ctrl+o++, ou glisser-déposer |
| Ajouter un dossier entier | **Dossier**, ++ctrl+shift+o++, ou glisser-déposer d'un dossier |
| Retirer un fichier | le bouton ✕ de sa ligne, ou ++delete++ sur la ligne sélectionnée |
| Tout retirer | **Tout retirer** (une confirmation est demandée) |

Tous les types de fichiers sont acceptés, sans limite de taille (ISO, VHDX, VMDK, OVA, ZIP…). Un **dossier** est envoyé
avec son arborescence : `D:\Exports\MaVM\Virtual Hard Disks\disque.vhdx` arrive sur les postes sous
`MaVM\Virtual Hard Disks\disque.vhdx`, ce qui convient à une VM exportée de Hyper-V ou de VirtualBox.

Dès son ajout, le serveur calcule l'**empreinte SHA-256** de chaque fichier, en tâche de fond. Elle permet aux postes de
vérifier ce qu'ils reçoivent, et de signaler les fichiers qu'ils ont déjà.

La liste est mémorisée. Un fichier enregistré mais introuvable au lancement (partage non monté, clé retirée) est signalé
au-dessus de la liste et dans le journal ; **Tout retirer** l'oublie.

## Postes

Chaque poste qui a lancé Udpcast Client avec le même code de salle apparaît ici, avec une pastille de couleur et son
état écrit en clair :

| Pastille | État |
|---|---|
| verte | **prêt** : attend un fichier |
| bleue | **en cours** : connexion, réception ou vérification |
| jaune | **lent** : a fait attendre l'émetteur à plusieurs reprises (voir [Dépannage](../technical/troubleshooting.md#poste-lent)) |
| rouge | **erreur** : disque plein, fichier refusé, réception incomplète… le détail est dans l'infobulle |
| violette | **en pause** : l'utilisateur a décoché « Accepter les fichiers envoyés par le serveur » |
| cercle vide | **hors ligne** : plus de nouvelles depuis quelques secondes |

Si la liste reste vide alors que les postes voient le serveur, cliquez sur **Autoriser dans le pare-feu** : c'est le
pare-feu de ce PC qui bloque leurs messages.

## Diffuser

![Pendant la diffusion](../assets/screenshots/server-broadcast.fr.png)

- **Diffuser** (++f5++) envoie toute la liste, fichier après fichier.
- **Démarrer maintenant** fait partir le fichier en attente sans attendre les postes qui manquent ; cela vaut aussi pour
  les fichiers suivants de la diffusion.
- **Arrêter** interrompt la diffusion ; le rapport indique ce que chaque poste a reçu.
- Le bouton **Rapport** (à droite) ouvre le rapport de la dernière diffusion.

Chaque ligne de fichier indique son état (en file, envoi, envoyé, déjà présent, échec…), son débit et, à la fin, sa
durée. Un fichier déjà présent sur tous les postes (même empreinte) est sauté.

## Réglages

| Réglage | Effet |
|---|---|
| **Code de salle** | Doit être identique sur les postes. Sans code, aucune protection contre une autre salle. |
| **Carte réseau** | « Automatique » annonce sur toutes les cartes. Choisissez celle de la salle si le PC a plusieurs réseaux (VPN, Hyper-V, VirtualBox). |
| **Destinataires** | Tous les postes en une seule fois, ou [par groupes](groups.md). |
| **Démarrer l'envoi** | Quand tous les postes en ligne sont prêts, ou dès N postes prêts. |
| **Chaque fichier part au plus tard après** | Délai maximum d'attente des postes, en secondes. |
| **Programmer la diffusion** | Date et heure de départ : voir [Programmation](scheduling.md). |

Sous **Avancé** :

| Réglage | Effet |
|---|---|
| **Débit maximum** | En Mbit/s. Sur un réseau 1 Gbit/s, 500 à 800 est conseillé : trop haut, les pertes ralentissent tout. |
| **Compression pendant l'envoi** | Aucune, Rapide, Équilibré ou Maximal (gzip 1, 6, 9), sur plusieurs cœurs. Gain important sur des VHDX ou ISO peu remplis, inutile sur des fichiers déjà compressés. « Rapide » suffit sur un réseau 1 Gbit/s. |
| **Cœurs pour la compression** | 0 = automatique (tous les cœurs sauf un). |
| **Ne pas renvoyer les fichiers déjà présents** | Compare les empreintes : un poste qui a déjà le fichier ne le reçoit pas. |
| **Recherche fiable du serveur** | udpcast cherche l'émetteur en multicast (239.255.42.43) plutôt qu'en broadcast, souvent bloqué. |
| **Réseau avec commutateurs** | Mode full-duplex ; à décocher seulement sur un vieux réseau à concentrateur. |
| **Premier port réseau utilisé** | 9000 par défaut (udpcast utilise ce port et le suivant). |
| **Mode de secours** | udp-sender lit lui-même le fichier, sans compression ni vérification. À n'utiliser qu'en cas de problème. |
| **Dossier des rapports…** | Ouvre `Documents\Udpcast\Rapports`. |

Les réglages et la liste des fichiers sont mémorisés dans `%APPDATA%\UdpcastGui\serveur.json`.

## Raccourcis clavier

| Touche | Action |
|---|---|
| ++ctrl+o++ | Ajouter des fichiers |
| ++ctrl+shift+o++ | Ajouter un dossier |
| ++delete++ | Retirer le fichier sélectionné |
| ++f5++ | Diffuser |
