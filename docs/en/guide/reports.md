# Reports

At the end of each broadcast, the server writes an **HTML** report and a **CSV** file to `Documents\Udpcast\Rapports`
(**Reports folder…** button in the advanced settings). The **Report** button, next to **Broadcast**, opens the last one.

The report is in the server's language and contains:

- the header: date, result, mode, compression, verification, maximum rate;
- the summary: start, end, duration, computers served, volume sent over the network and compression savings;
- a **computers** table: group, name, IP, result ("OK", "Incomplete (3/5)", "Not involved"), last status, slowdowns
  caused;
- a **files** table: size, volume sent, result, times, duration, average rate and SHA-256 fingerprint.

The CSV holds the same data, for a spreadsheet.

## Example

Report of the broadcast used for the screenshots of this documentation (5 files, 12 computers including one paused,
one with a full disk and one switched off):

[Open the example report](../assets/reports/example-report.html){ .md-button target="_blank" }
[Download the CSV](../assets/reports/example-report.csv){ .md-button }

<iframe src="../assets/reports/example-report.html" title="Example broadcast report" style="width:100%;height:900px;border:1px solid var(--md-default-fg-color--lightest);border-radius:6px"></iframe>
