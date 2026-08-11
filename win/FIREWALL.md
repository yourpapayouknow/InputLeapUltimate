# Windows Firewall

InputLeap opens no firewall rule during installation or when running as a client.

When starting the server role, allow only these inbound LAN rules if Windows asks:

- TCP 24800 — InputLeap control channel
- UDP 24801 — mutually authenticated QUIC file transfer

Use the published `InputLeap.WinUI.exe` as the program target and keep the rules scoped to Private networks. Do not expose either port on Public networks.
