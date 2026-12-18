# Le client

**Udpcast Client** tourne sur chaque poste élève. Il n'y a rien à faire pendant une diffusion : il reçoit les fichiers
annoncés par le serveur de sa salle, les vérifie et les range dans son dossier de réception.

![Udpcast Client en attente](../assets/screenshots/client-waiting.fr.png)

## En haut

- **Ce poste** : le nom du poste tel que le serveur l'affiche.
- La pastille indique le **serveur trouvé** (nom et adresse IP), ou qu'aucun serveur n'est entendu. Au bout de quelques
  secondes sans serveur, le client affiche les vérifications à faire.

## L'état en cours

La grande carte montre ce que fait le poste : en attente, réception (nom et taille du fichier, progression, débit et temps restant),
vérification de l'empreinte, ou le dernier résultat. Pendant une réception, **Annuler** arrête ce fichier seulement.

![Une réception en cours](../assets/screenshots/client-receiving.fr.png)

## Réglages

| Réglage | Effet |
|---|---|
| **Dossier de réception** | Où les fichiers sont écrits. Un dossier réseau (`\\serveur\partage`) est accepté. |
| **Carte réseau** | « Automatique » écoute sur toutes les cartes ; choisissez celle de la salle si le poste en a plusieurs. |
| **Code de salle** | Le même que sur le serveur, sinon le poste ne le voit pas. Il ne peut pas être changé pendant une réception. |
| **Accepter les fichiers envoyés par le serveur** | Décoché, le poste est « en pause » : il reste visible mais ne reçoit rien. |
| **Ouvrir le dossier** | Ouvre le dossier de réception dans l'Explorateur. |
| **Autoriser dans le pare-feu** | Crée la règle de pare-feu (droits administrateur). |

## Fichiers reçus

L'historique liste les fichiers reçus, avec leur résultat. Un double-clic ou ++enter++ affiche le fichier dans
l'Explorateur ; l'infobulle donne le détail (empreinte vérifiée, raison d'un échec).

![Le client après la diffusion](../assets/screenshots/client-done.fr.png)

## Ce que le client vérifie

- **Espace disque** avant de recevoir : un fichier qui ne tient pas est refusé tout de suite.
- **Empreinte SHA-256**, calculée pendant la réception : un fichier différent de l'original est supprimé.
- **Fichier déjà présent** (même empreinte) : il n'est pas reçu à nouveau.
- **Ancienne version ouverte** (VM lancée, document affiché) : le fichier reçu est gardé à côté, sous `nom (2).ext`.
- **Chemins** : un fichier ne peut jamais être écrit en dehors du dossier de réception.
- Le poste **ne se met pas en veille** pendant une réception.
- Les fichiers partiels (`.udpcast-part`) d'une réception interrompue depuis plus d'un jour sont supprimés.
