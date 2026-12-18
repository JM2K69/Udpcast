# Installation

## Download

Each version is published on the [repository's Releases](https://github.com/JM2K69/Udpcast/releases/latest) page:

| File | Where to copy it |
|---|---|
| `UdpcastServeur.exe` | The teacher's computer (or the PC that broadcasts) |
| `UdpcastClient.exe` | Each student computer |
| `UdpcastGui-x.y.z.zip` | Both, with the README |

Both .exe files are **self-contained**: neither .NET nor udpcast needs installing, `udp-sender` and `udp-receiver` are
built in. Just copy them, for example to `C:\Program Files\Udpcast`, onto a USB key or through a network share.

**Requirements**: Windows 10 or 11, 64-bit.

## Firewall

On first launch, Windows may ask to allow the application: accept for **private** (and domain) networks. You can also
click **Allow through firewall** in the application, which creates the rule at once (an administrator prompt appears).

Ports used, all UDP:

| Port | Direction | Use |
|---|---|---|
| 9010 | server → computers (multicast 239.255.42.42) | announcements: current file, size, fingerprint |
| 9011 | computers → server | status of the computers |
| 9000-9001 | both | udpcast data |

!!! tip "Deploying to many computers"
    For a whole room, create the firewall rule by Group Policy and copy `UdpcastClient.exe` with your usual tool (GPO,
    startup script, MDT, Intune…). A shortcut in the *Startup* folder starts the client at sign-in.

## Updating

Replace the .exe files with those of the new version. Settings (`%APPDATA%\UdpcastGui`) are kept. Update **the server
and the computers together**: recent versions add protections to the protocol.
