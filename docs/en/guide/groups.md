# Group mode

In a large room, or when computers come in one by one, **group mode** avoids waiting for everyone: choose
**In groups of N computers** in the settings.

1. Computers that report in enter the **waiting room**.
2. As soon as N computers are ready, the whole list is sent to them.
3. The server then waits for the next N, and so on.

**Start an incomplete group after** sends a group that is not full after this delay (0 = never). The banner above the
computers shows how many are waiting, and the number of the current group.

Failed computers go back to the waiting room; after **2 failed groups** (disk full, missing file…), a computer is left
out of the broadcast, as the log and the report say.

**Stop** in the waiting room ends the broadcast normally. Stopped during a transfer, the report says what each computer
of the interrupted group received.
