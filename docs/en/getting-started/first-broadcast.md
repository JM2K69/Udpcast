# First broadcast

## 1. Choose a room code

The **room code** is a word you type identically on the server and on every computer, for example `room-b12`. Computers
only listen to the server with the same code, and the server ignores computers with another code: two rooms on the same
network never mix. Messages are signed with this code.

## 2. Start the client on the computers

On each student computer, start **Udpcast Client**, type the room code and check the **download folder** (by default
`C:\Users\<user>\Udpcast`).

As soon as the server is open, its name shows at the top right, with a green dot:

![The client waiting, server PC-PROF found](../assets/screenshots/client-waiting.png)

## 3. Open the server and add the files

On the teacher's computer, start **Udpcast Server** and type the same room code. Add files with **Add** (++ctrl+o++),
a whole folder with **Folder** (++ctrl+shift+o++), or by drag and drop.

Computers appear in the **Computers** card as they report in:

![The server before the broadcast: 5 files, 11 computers online](../assets/screenshots/server-room.png)

## 4. Broadcast

Click **Broadcast** (++f5++). By default, each file starts when all online computers are ready, or at the latest after
the set delay. **Start now** sends the file without waiting for latecomers.

While sending, each computer shows its progress, and the server the status of each one:

![A computer while receiving](../assets/screenshots/client-receiving.png)

## 5. Read the report

At the end, the status says how many computers received everything, and the **Report** button opens the HTML report:
result per computer and per file, durations, rates and fingerprints. See [Reports](../guide/reports.md).

![The server at the end of the broadcast](../assets/screenshots/server-done.png)
