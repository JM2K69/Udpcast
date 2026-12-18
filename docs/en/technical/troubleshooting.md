# Troubleshooting

## The computer does not find the server

The client's pill stays grey and "No server found" is shown.

1. Is Udpcast Server open on the teacher's computer?
2. Is the **room code** identical on both sides (case included)? The server reports computers with another code in its
   log.
3. Is the **network adapter** chosen on the computer the room's one? With VPN, Hyper-V or VirtualBox, choose it instead
   of "Automatic".
4. Click **Allow through firewall** on the computer.
5. Does the network let **multicast** through between them? A guest Wi-Fi, a different VLAN or a switch with IGMP
   snooping and no querier can block it.

## Computers see the server but do not appear in its list

Announcements get through but statuses do not: the **server's** firewall is blocking port 9011. Click
**Allow through firewall** in Udpcast Server.

## Slow computer

A **yellow** computer made the sender wait several times: the whole room slows down to its pace. Waits during the first
10 seconds of each file, which are normal, do not count. Common causes:

- cable or switch port at 100 Mbit/s or faulty;
- slow or nearly full disk, antivirus scanning the file while it is written;
- third-party firewall dropping some packets.

The report shows the slowdowns caused by each computer. Lowering the **maximum rate** reduces losses.

## Low rate for everyone

- Is the maximum rate suitable? On a 1 Gbit/s network, 500 to 800 Mbit/s is recommended.
- "Balanced" or "Maximum" compression can become the bottleneck: prefer "Fast", or none for already compressed files.
- An old hub-based network needs **Network with switches** unchecked.

## A computer is in error

The row's tooltip, and the log, give the reason: not enough disk space, different fingerprint, file open, reception
interrupted… After the broadcast, the computer stays red ("incomplete") until the next broadcast.

## "Udpcast Server is already open"

One instance of each application per computer. A second launch brings back the open window; if it is open in another
Windows session or by a scheduled task (`--diffuser`), a message says so.

## Log

Each application has a **Log** (at the bottom of the window): computers connecting, udp-sender and udp-receiver output,
errors. In `--diffuser` mode, it is written to `Documents\Udpcast\Rapports\journal-….txt`.
