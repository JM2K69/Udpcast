# Dépannage

## Le poste ne trouve pas le serveur

La pastille du client reste grise et le message « Aucun serveur trouvé » s'affiche.

1. Udpcast Serveur est-il ouvert sur le poste enseignant ?
2. Le **code de salle** est-il identique des deux côtés (majuscules comprises) ? Le serveur signale dans son journal les
   postes qui ont un autre code.
3. La **carte réseau** choisie sur le poste est-elle celle de la salle ? Avec VPN, Hyper-V ou VirtualBox, choisissez-la
   au lieu d'« Automatique ».
4. Cliquez sur **Autoriser dans le pare-feu** sur le poste.
5. Le réseau laisse-t-il passer le **multicast** entre les deux ? Un réseau Wi-Fi invité, un VLAN différent ou un
   commutateur avec IGMP snooping sans querier peuvent le bloquer.

## Les postes voient le serveur mais n'apparaissent pas dans sa liste

Les annonces passent mais pas les états : c'est le pare-feu **du serveur** qui bloque le port 9011. Cliquez sur
**Autoriser dans le pare-feu** dans Udpcast Serveur.

## Poste lent

Un poste en **jaune** a fait attendre l'émetteur à plusieurs reprises : toute la salle ralentit à son rythme. Les
attentes des 10 premières secondes de chaque fichier, normales, ne comptent pas. Causes fréquentes :

- câble ou port de commutateur en 100 Mbit/s ou défectueux ;
- disque lent ou presque plein, antivirus qui analyse le fichier pendant l'écriture ;
- pare-feu tiers qui filtre une partie des paquets.

Le rapport indique les ralentissements causés par chaque poste. Baisser le **débit maximum** réduit les pertes.

## Débit faible pour tout le monde

- Le débit maximum est-il adapté ? Sur un réseau 1 Gbit/s, 500 à 800 Mbit/s est conseillé.
- La compression « Équilibré » ou « Maximal » peut devenir le goulot d'étranglement : préférez « Rapide », ou aucune
  pour des fichiers déjà compressés.
- Un vieux réseau à concentrateur (hub) demande de décocher **Réseau avec commutateurs**.

## Un poste est en erreur

L'infobulle de la ligne, et le journal, donnent la raison : espace disque insuffisant, empreinte différente, fichier
ouvert, réception interrompue… Après la diffusion, le poste reste en rouge (« incomplet ») jusqu'à la diffusion
suivante.

## « Udpcast Serveur est déjà ouvert »

Une seule instance de chaque application par poste. Un second lancement ramène la fenêtre déjà ouverte ; si elle est
ouverte dans une autre session Windows ou par une tâche planifiée (`--diffuser`), un message le signale.

## Journal

Chaque application a un **Journal** (en bas de la fenêtre) : connexions des postes, lignes d'udp-sender et
d'udp-receiver, erreurs. En mode `--diffuser`, il est écrit dans `Documents\Udpcast\Rapports\journal-….txt`.
