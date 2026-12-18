# Programmation

## Depuis la fenêtre

Sous **Programmer la diffusion**, choisissez la date et l'heure, puis **Programmer**. Le statut affiche le départ
prévu (« aujourd'hui », « demain » ou la date) et le compte à rebours.

- L'application doit **rester ouverte** ; le PC ne se met pas en veille d'ici là (l'écran peut s'éteindre).
- La fermer demande confirmation.
- Les postes élèves doivent être allumés avec Udpcast Client lancé.
- Si l'application était fermée à l'heure prévue, elle le signale au lancement suivant ; la diffusion n'a pas lieu.

## Avec le Planificateur de tâches

Pour une diffusion sans fenêtre ouverte, par exemple chaque nuit, créez une tâche planifiée qui lance :

```powershell
UdpcastServeur.exe --diffuser
```

Avec `--diffuser`, l'application diffuse la **liste enregistrée** avec les réglages enregistrés, écrit le rapport et un
journal (`journal-….txt`) dans `Documents\Udpcast\Rapports`, puis se ferme avec un code de sortie :

| Code | Signification |
|---|---|
| **0** | Tous les fichiers envoyés, reçus et vérifiés par tous les postes de la diffusion |
| **1** | Diffusion incomplète (un poste en échec, un fichier illisible ou introuvable, aucun poste servi, fenêtre fermée à la main) ou liste vide |
| **2** | Serveur impossible à démarrer (Udpcast Serveur déjà ouvert sur le poste, ou port utilisé par un autre logiciel) |

Sans surveillance, la diffusion s'arrête d'elle-même si aucun poste ne s'est connecté au bout de 10 minutes (postes
éteints, pare-feu) ; en mode groupes, elle se termine quand plus aucun poste n'attend depuis 10 minutes.

!!! example "Créer la tâche en PowerShell"
    ```powershell
    $action = New-ScheduledTaskAction -Execute 'C:\Program Files\Udpcast\UdpcastServeur.exe' -Argument '--diffuser'
    $declencheur = New-ScheduledTaskTrigger -Daily -At 22:00
    Register-ScheduledTask -TaskName 'Diffusion salle B12' -Action $action -Trigger $declencheur
    ```
    La tâche doit s'exécuter dans la session de l'utilisateur qui a préparé la liste (ses réglages sont dans son profil).
