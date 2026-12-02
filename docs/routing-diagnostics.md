# Routing diagnostic session

This is an opt-in, local, temporary diagnostic facility. In Settings, enable
**Routing diagnostics**, reproduce the problem, then disable it to finish the
report. The report is `%APPDATA%\TrafikRuler\routing-diagnostics.txt`. Starting
another session replaces that file. No report is sent automatically.

The report includes timestamps, process names and IDs, IP addresses, ports,
adapter names and indices, selected rules, flow decisions, inbound NAT
matches and sampled unmatched replies, filter changes, and send/receive errors.
It does not include DNS names, URLs or packet contents. Addresses, process
names and adapter names can still reveal sensitive information; review the file
before sharing it.

Collection is limited to 30,000 lines and a bounded queue. The final `END`
line reports lines received, saved and dropped. Unmatched inbound events are
deduplicated and the deduplication table is limited to 20,000 entries. The
report is therefore not a packet capture and a missing event does not prove a
packet did not arrive. It does not record loopback or protocols outside the
existing WinDivert filter, nor does it prove which adapter Windows used after
outbound injection. A report lacking the `END` line may be incomplete.
