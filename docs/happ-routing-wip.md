# Happ routing: work in progress

This branch does not yet implement reliable split routing through Happ. Do not
use it to make privacy or kill-switch guarantees.

With Happ 2.17.1 and a system-wide TUN, Windows can select `happ-tun` as its
default route. The existing packet router rewrites the source address and sets
`WINDIVERT_ADDRESS.Network.IfIdx`, but WinDivert ignores that field when
injecting an outbound packet. Consequently an adapter selection cannot be
considered verified merely because the field was set or a unit test passed.
See https://reqrypt.org/windivert-doc.html (WinDivertSend).

This branch currently adds a warning when the current user's manual Windows
system proxy is enabled, and blocks an obvious Happ core-to-`happ-tun` loop
for the standard FlyFrog installation path. When the Happ TUN is available,
its identified core processes are also exempt from the default rule unless an
explicit process rule applies. This experimental exemption has not yet been
verified on a live tunnel and does not select the VPN's physical transport.
None of these measures is a comprehensive
security boundary. A manually configured app proxy, PAC, an alternative Happ
installation or process, or unsupported protocols can bypass these checks.

Remaining work before a usable build:

1. Implement and validate a mechanism that selects the physical or TUN route
   for each flow; do not rely on the outbound WinDivert interface field.
2. Associate the VPN transport with a selected physical interface, detect
   engine/process changes and prevent recursive routing.
3. Address DNS ownership, IPv6, process attribution, route changes and failure
   handling. Define exactly which traffic and failure modes are covered.
4. On an administrator-enabled Windows test machine, test two independent
   physical networks and Happ: direct default traffic, individual VPN traffic,
   VPN transport binding, TCP/UDP, DNS, IPv6, reconnects and adapter loss.
   Capture traffic on both adapters and verify remote addresses and source
   paths, not just public IP addresses.

The current system proxy should be turned off in Windows/Happ before testing
adapter-based rules. The application does not modify proxy settings.
