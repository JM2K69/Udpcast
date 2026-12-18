# Première diffusion

## 1. Choisir un code de salle

Le **code de salle** est un mot que vous saisissez à l'identique sur le serveur et sur chaque poste, par exemple
`salle-b12`. Les postes n'écoutent que le serveur qui a le même code, et le serveur ignore les postes d'un autre code :
deux salles sur le même réseau ne se mélangent pas. Les messages sont signés avec ce code.

## 2. Lancer le client sur les postes

Sur chaque poste élève, lancez **Udpcast Client**, saisissez le code de salle et vérifiez le **dossier de réception**
(par défaut `C:\Users\<utilisateur>\Udpcast`).

Dès que le serveur est ouvert, son nom s'affiche en haut à droite, avec une pastille verte :

![Le client en attente, le serveur PC-PROF trouvé](../assets/screenshots/client-waiting.fr.png)

## 3. Ouvrir le serveur et ajouter les fichiers

Sur le poste enseignant, lancez **Udpcast Serveur** et saisissez le même code de salle. Ajoutez les fichiers avec
**Ajouter** (++ctrl+o++), un dossier entier avec **Dossier** (++ctrl+shift+o++), ou par glisser-déposer.

Les postes apparaissent dans la carte **Postes** au fur et à mesure qu'ils se signalent :

![Le serveur avant la diffusion : 5 fichiers, 11 postes en ligne](../assets/screenshots/server-room.fr.png)

## 4. Diffuser

Cliquez sur **Diffuser** (++f5++). Par défaut, chaque fichier part quand tous les postes en ligne sont prêts, ou au plus
tard après le délai réglé. **Démarrer maintenant** fait partir le fichier sans attendre les retardataires.

Pendant l'envoi, chaque poste affiche sa progression, et le serveur l'état de chacun :

![Un poste pendant la réception](../assets/screenshots/client-receiving.fr.png)

## 5. Lire le rapport

À la fin, le statut indique combien de postes ont tout reçu, et le bouton **Rapport** ouvre le rapport HTML : résultat
par poste et par fichier, durées, débits et empreintes. Voir [Rapports](../guide/reports.md).

![Le serveur à la fin de la diffusion](../assets/screenshots/server-done.fr.png)
