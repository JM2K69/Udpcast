---
title: Home
---

# Udpcast GUI

**Send an ISO, a VM disk or any other file to a whole computer room, in one go.**

Udpcast GUI is two Windows applications built around [udpcast](https://www.udpcast.linux.lu/):

| Application | Where? | Role |
|---|---|---|
| **Udpcast Server** | Teacher's computer | Picks the files, follows the computers, starts the broadcast, writes the report |
| **Udpcast Client** | Each student computer | Receives the announced files by itself into its download folder, and checks them |

Files go out over **multicast**: a 50 GB file takes the same time for 2 computers as for 30, because it crosses the
network only once.

![The server during a broadcast to a room of 12 computers](assets/screenshots/server-broadcast.png)

## At a glance

- **Drag and drop** files or whole folders: a VM exported from Hyper-V arrives with its folder tree.
- **Live status** of every computer: ready, in progress, slow, error, paused, offline.
- **SHA-256 verification** on the fly: a damaged file is deleted, never left in place.
- **Files already present** are skipped: only the computers that lack a file receive it.
- Multi-core **gzip compression**, adjustable **maximum rate**.
- **Group mode** for large rooms, **scheduled broadcast** at night.
- **HTML and CSV report** at the end of each broadcast ([see an example](guide/reports.md)).
- **Room code**: two neighbouring rooms never mix, and messages are signed.
- **English and French** interface, Windows 11 look, usable with the keyboard and a screen reader.

## Getting started

<div class="grid cards" markdown>

- **[Installation](getting-started/installation.md)**: two .exe files to copy, nothing to install.
- **[First broadcast](getting-started/first-broadcast.md)**: from the room code to the report, in five steps.
- **[The server](guide/server.md)** and **[the client](guide/client.md)**: every part of their windows.
- **[Troubleshooting](technical/troubleshooting.md)**: no computer shows up, slow computer, firewall…

</div>

!!! note "Screenshots"
    The screenshots of this documentation were taken in a demonstration room: one real computer (PC-01) and simulated
    computers (PC-02 to PC-12) on the same PC, hence their 127.0.0.x addresses.
