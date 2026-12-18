# Rapports

À la fin de chaque diffusion, le serveur écrit un rapport **HTML** et un fichier **CSV** dans
`Documents\Udpcast\Rapports` (bouton **Dossier des rapports…** dans les réglages avancés). Le bouton **Rapport**, à côté
de **Diffuser**, ouvre le dernier.

Le rapport est dans la langue du serveur et contient :

- l'en-tête : date, résultat, mode, compression, vérification, débit maximum ;
- le résumé : début, fin, durée, postes servis, volume envoyé sur le réseau et gain de la compression ;
- un tableau des **postes** : groupe, nom, IP, résultat (« OK », « Incomplet (3/5) », « Non concerné »), dernier état,
  ralentissements causés ;
- un tableau des **fichiers** : taille, volume envoyé, résultat, heures, durée, débit moyen et empreinte SHA-256.

Le CSV contient les mêmes données, pour un tableur.

## Exemple

Rapport de la diffusion des captures de cette documentation (5 fichiers, 12 postes dont un en pause, un disque plein et
un éteint) :

[Ouvrir l'exemple de rapport](../assets/reports/example-report.fr.html){ .md-button target="_blank" }
[Télécharger le CSV](../assets/reports/example-report.fr.csv){ .md-button }

<iframe src="../assets/reports/example-report.fr.html" title="Exemple de rapport de diffusion" style="width:100%;height:900px;border:1px solid var(--md-default-fg-color--lightest);border-radius:6px"></iframe>
