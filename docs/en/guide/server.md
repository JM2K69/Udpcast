# The server

**Udpcast Server** runs on the teacher's computer. Its window has four parts: the files to broadcast, the computers of
the room, the progress and the settings.

![Udpcast Server before a broadcast](../assets/screenshots/server-room.png)

## Files to broadcast

| Action | How |
|---|---|
| Add files | **Add**, ++ctrl+o++, or drag and drop |
| Add a whole folder | **Folder**, ++ctrl+shift+o++, or drag and drop a folder |
| Remove a file | the ✕ button of its row, or ++delete++ on the selected row |
| Remove all | **Remove all** (asks for confirmation) |

Any file type is accepted, with no size limit (ISO, VHDX, VMDK, OVA, ZIP…). A **folder** is sent with its tree:
`D:\Exports\MyVM\Virtual Hard Disks\disk.vhdx` arrives on the computers as `MyVM\Virtual Hard Disks\disk.vhdx`, which
suits a VM exported from Hyper-V or VirtualBox.

As soon as a file is added, the server computes its **SHA-256 fingerprint** in the background. It lets the computers
check what they receive, and report the files they already have.

The list is saved. A saved file that is missing at launch (share not mounted, USB key removed) is reported above the
list and in the log; **Remove all** forgets it.

## Computers

Each computer running Udpcast Client with the same room code appears here, with a coloured dot and its status in words:

| Dot | Status |
|---|---|
| green | **ready**: waiting for a file |
| blue | **in progress**: connecting, receiving or verifying |
| yellow | **slow**: made the sender wait several times (see [Troubleshooting](../technical/troubleshooting.md#slow-computer)) |
| red | **error**: disk full, file refused, incomplete reception… details in the tooltip |
| purple | **paused**: the user unchecked "Accept files sent by the server" |
| empty circle | **offline**: no news for a few seconds |

If the list stays empty while the computers see the server, click **Allow through firewall**: this PC's firewall is
blocking their messages.

## Broadcasting

![During the broadcast](../assets/screenshots/server-broadcast.png)

- **Broadcast** (++f5++) sends the whole list, one file after the other.
- **Start now** sends the waiting file without waiting for missing computers; it also applies to the next files of the
  broadcast.
- **Stop** interrupts the broadcast; the report says what each computer received.
- The **Report** button (on the right) opens the report of the last broadcast.

Each file row shows its status (queued, sending, sent, already present, failed…), its rate and, at the end, its
duration. A file already present on every computer (same fingerprint) is skipped.

## Settings

| Setting | Effect |
|---|---|
| **Room code** | Must be the same on the computers. Without a code, no protection against another room. |
| **Network adapter** | "Automatic" announces on every adapter. Choose the room's one if the PC has several networks (VPN, Hyper-V, VirtualBox). |
| **Recipients** | All computers at once, or [in groups](groups.md). |
| **Start sending** | When all online computers are ready, or as soon as N computers are ready. |
| **Each file starts at the latest after** | Maximum wait for the computers, in seconds. |
| **Schedule the broadcast** | Start date and time: see [Scheduling](scheduling.md). |

Under **Advanced**:

| Setting | Effect |
|---|---|
| **Maximum rate** | In Mbit/s. On a 1 Gbit/s network, 500 to 800 is recommended: too high, losses slow everything down. |
| **Compression while sending** | None, Fast, Balanced or Maximum (gzip 1, 6, 9), on several cores. Big gain on sparsely filled VHDX or ISO, useless on already compressed files. "Fast" is enough on a 1 Gbit/s network. |
| **Cores for compression** | 0 = automatic (all cores but one). |
| **Do not resend files already on a computer** | Compares fingerprints: a computer that already has the file does not receive it. |
| **Reliable server discovery** | udpcast looks for the sender via multicast (239.255.42.43) instead of broadcast, which is often blocked. |
| **Network with switches** | Full-duplex mode; uncheck only on an old hub-based network. |
| **First network port used** | 9000 by default (udpcast uses this port and the next one). |
| **Fallback mode** | udp-sender reads the file itself, with no compression or verification. Use only if something goes wrong. |
| **Reports folder…** | Opens `Documents\Udpcast\Rapports`. |

Settings and the file list are saved in `%APPDATA%\UdpcastGui\serveur.json`.

## Keyboard shortcuts

| Key | Action |
|---|---|
| ++ctrl+o++ | Add files |
| ++ctrl+shift+o++ | Add a folder |
| ++delete++ | Remove the selected file |
| ++f5++ | Broadcast |
