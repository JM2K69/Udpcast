# Scheduling

## From the window

Under **Schedule the broadcast**, pick the date and time, then **Schedule**. The status shows the planned start
("today", "tomorrow" or the date) and the countdown.

- The application must **stay open**; the PC does not go to sleep until then (the screen may turn off).
- Closing it asks for confirmation.
- Student computers must be on with Udpcast Client running.
- If the application was closed at the planned time, it says so at the next launch; the broadcast does not take place.

## With Task Scheduler

For a broadcast with no open window, every night for example, create a scheduled task that runs:

```powershell
UdpcastServeur.exe --diffuser
```

With `--diffuser`, the application broadcasts the **saved list** with the saved settings, writes the report and a log
(`journal-….txt`) to `Documents\Udpcast\Rapports`, then exits with an exit code:

| Code | Meaning |
|---|---|
| **0** | Every file sent, received and verified by every computer of the broadcast |
| **1** | Incomplete broadcast (a computer failed, a file unreadable or missing, no computer served, window closed by hand) or empty list |
| **2** | Server could not start (Udpcast Server already open on the computer, or port used by another program) |

Unattended, the broadcast stops by itself if no computer connected within 10 minutes (computers off, firewall); in
group mode, it ends when no computer has been waiting for 10 minutes.

!!! example "Create the task in PowerShell"
    ```powershell
    $action = New-ScheduledTaskAction -Execute 'C:\Program Files\Udpcast\UdpcastServeur.exe' -Argument '--diffuser'
    $trigger = New-ScheduledTaskTrigger -Daily -At 22:00
    Register-ScheduledTask -TaskName 'Room B12 broadcast' -Action $action -Trigger $trigger
    ```
    The task must run in the session of the user who prepared the list (the settings are in their profile).
