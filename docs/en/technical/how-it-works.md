# How it works

## Two channels

udpcast only carries the **content** of a file: neither its name nor its size. Udpcast GUI therefore adds a **control
channel** next to the data:

```mermaid
sequenceDiagram
    participant S as Udpcast Server
    participant P as Computers (Udpcast Client)
    loop about every second
        S-)P: announcement (multicast 239.255.42.42:9010): file, size, fingerprint
        P-)S: status (UDP 9011): ready, receiving 42 %, files already present…
    end
    S->>S: starts udp-sender (file read by the application)
    P->>P: starts udp-receiver with the right name
    S-)P: udpcast data (ports 9000-9001)
    P-)S: status: verifying, then done
```

- The server **announces** the current broadcast over multicast, about once a second.
- Each computer **answers** with its status. The server thus knows who is online, ready, in progress or failed, and which
  computers already have a file.
- For each file, the server starts `udp-sender` and the computers start `udp-receiver` with the right name.

## Data path

The application reads the file itself and feeds it to `udp-sender` through a named pipe. That is where the SHA-256 is
computed, the data compressed and the rate limited. On the computers, `udp-receiver` writes to its standard output and
the application writes the file: decompression, SHA-256, disk space reservation. Files are therefore **never read
again** to be verified.

**Fallback mode** (advanced settings) goes back to classic udpcast (`udp-sender --file`), with no compression or
verification.

## Security

- **Room code**: announcements and statuses are signed (HMAC-SHA256 with a key derived from the code). A message with
  another code, or altered, is ignored.
- **Replay protection**: announcements are numbered; a replayed or late announcement is dropped.
- **Paths**: names received from the network are cleaned and cannot leave the download folder.
- **Integrity**: a file whose fingerprint differs from the server's is deleted. Without a fingerprint, it does not
  overwrite an existing version.

!!! warning "What the room code does not do"
    The room code authenticates the control channel; the udpcast data itself is not encrypted. Do not broadcast
    confidential data over a shared network.

## Files already present

Each computer remembers the fingerprint of its files (`%APPDATA%\UdpcastGui\empreintes-client.json`) and reports those
it already has to the server. They are not sent again, and a file present on every computer is skipped. The server
likewise keeps the fingerprints of its files (`empreintes-serveur.json`), computed again if a file changes.

## Files and folders used

| Location | Content |
|---|---|
| `%APPDATA%\UdpcastGui\serveur.json` | server settings and file list |
| `%APPDATA%\UdpcastGui\client.json` | client settings |
| `%APPDATA%\UdpcastGui\empreintes-*.json` | fingerprints already computed |
| `Documents\Udpcast\Rapports` | HTML and CSV reports, `--diffuser` logs |
| `<download folder>\*.udpcast-part` | file being received |

## Computer name

The server and the computers show the PC's Windows name. The `UDPCAST_NOM_POSTE` environment variable, when set,
replaces it: useful for a demonstration, or to run several clients on one test PC.
