larpSync Server for DCS

Ensure pilots untick "Sync DCS units from this PC" and tick Auto-Connect.

Setting it up:
1. Unzip this anywhere on the DCS server machine.
2. Run "larpSync Server.exe". It asks for the Arma server's address, larpSync port and key, and finds
   your DCS folders.
3. It puts DCS-gRPC and larpSync's hooks into DCS and switches DCS-gRPC on. If it says it couldn't
   change MissionScripting.lua, run it once as an administrator.
4. Restart the DCS server. Leave larpSync Server open while it runs. Use CTRL+C to stop it

pilots get sent to the a3 server automatically with full sync

It checks the DCS side every time it starts, so after a DCS update just restart larpSync Server
(with DCS closed if it says a file was in use)

Settings: larpsync-server.json next to the exe
Log: larpsync-server.log
