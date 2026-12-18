---
title: Accueil
---

# Udpcast GUI

**Envoyer une ISO, un disque de VM ou tout autre fichier à toute une salle informatique, en une seule fois.**

Udpcast GUI, ce sont deux applications Windows construites autour d'[udpcast](https://www.udpcast.linux.lu/) :

| Application | Où ? | Rôle |
|---|---|---|
| **Udpcast Serveur** | Poste enseignant | Choisit les fichiers, suit les postes, lance la diffusion, écrit le rapport |
| **Udpcast Client** | Chaque poste élève | Reçoit tout seul les fichiers annoncés dans son dossier de réception, et les vérifie |

Les fichiers partent en **multicast** : un fichier de 50 Go met le même temps pour 2 postes que pour 30, car il ne passe
qu'une fois sur le réseau.

![Le serveur pendant une diffusion à une salle de 12 postes](assets/screenshots/server-broadcast.fr.png)

## En bref

- **Glisser-déposer** de fichiers ou de dossiers entiers : une VM exportée de Hyper-V arrive avec son arborescence.
- **Suivi en direct** de chaque poste : prêt, en cours, lent, erreur, en pause, hors ligne.
- **Vérification SHA-256** à la volée : un fichier abîmé est supprimé, jamais laissé en place.
- **Fichiers déjà présents** sautés : seuls les postes qui ne l'ont pas le reçoivent.
- **Compression gzip** sur plusieurs cœurs, **débit maximum** réglable.
- **Mode groupes** pour les grandes salles, **diffusion programmée** la nuit.
- **Rapport HTML et CSV** à la fin de chaque diffusion ([voir un exemple](guide/reports.md)).
- **Code de salle** : deux salles voisines ne se mélangent pas, et les messages sont signés.
- Interface **française et anglaise**, thème Windows 11, utilisable au clavier et avec un lecteur d'écran.

## Pour commencer

<div class="grid cards" markdown>

- **[Installation](getting-started/installation.md)** : deux fichiers .exe à copier, rien à installer.
- **[Première diffusion](getting-started/first-broadcast.md)** : du code de salle au rapport, en cinq étapes.
- **[Le serveur](guide/server.md)** et **[le client](guide/client.md)** : chaque zone de leurs fenêtres.
- **[Dépannage](technical/troubleshooting.md)** : aucun poste ne s'affiche, poste lent, pare-feu…

</div>

!!! note "Captures d'écran"
    Les captures de cette documentation ont été faites sur une salle de démonstration : un vrai poste (PC-01) et des
    postes simulés (PC-02 à PC-12) sur le même PC, d'où leurs adresses 127.0.0.x.
