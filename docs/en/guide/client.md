# The client

**Udpcast Client** runs on each student computer. There is nothing to do during a broadcast: it receives the files
announced by its room's server, checks them and stores them in its download folder.

![Udpcast Client waiting](../assets/screenshots/client-waiting.png)

## At the top

- **This computer**: the computer's name as the server shows it.
- The pill shows the **server found** (name and IP address), or that no server is heard. After a few seconds without a
  server, the client lists the checks to make.

## Current status

The large card shows what the computer is doing: waiting, receiving (file name and size, progress, rate and time left),
verifying the fingerprint, or the last result. While receiving, **Cancel** stops this file only.

![A reception in progress](../assets/screenshots/client-receiving.png)

## Settings

| Setting | Effect |
|---|---|
| **Download folder** | Where files are written. A network folder (`\\server\share`) is accepted. |
| **Network adapter** | "Automatic" listens on every adapter; choose the room's one if the computer has several. |
| **Room code** | The same as on the server, otherwise the computer does not see it. It cannot be changed while receiving. |
| **Accept files sent by the server** | Unchecked, the computer is "paused": it stays visible but receives nothing. |
| **Open folder** | Opens the download folder in Explorer. |
| **Allow through firewall** | Creates the firewall rule (administrator rights). |

## Received files

The history lists the received files with their result. A double-click or ++enter++ shows the file in Explorer; the
tooltip gives the details (fingerprint verified, reason of a failure).

![The client after the broadcast](../assets/screenshots/client-done.png)

## What the client checks

- **Disk space** before receiving: a file that does not fit is refused at once.
- **SHA-256 fingerprint**, computed while receiving: a file that differs from the original is deleted.
- **File already present** (same fingerprint): it is not received again.
- **Old version open** (VM running, document displayed): the received file is kept next to it, as `name (2).ext`.
- **Paths**: a file can never be written outside the download folder.
- The computer **does not go to sleep** while receiving.
- Partial files (`.udpcast-part`) of a reception interrupted more than a day ago are deleted.
