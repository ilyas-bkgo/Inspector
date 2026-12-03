# Inspector

Inspector is a Windows desktop utility for finding which process owns a local TCP or UDP port and stopping that process when you need to free the port. It reads the Windows IP Helper tables for IPv4 and IPv6.

## Try it on Windows

Follow the [Windows guide](WINDOWS.md) to download the portable app, run from a clone, or test with a temporary TCP listener.

Search by local port, PID, process name, or address. The default view shows TCP listeners and bound UDP endpoints. Choose **All endpoints** to include other TCP states. Select a row to copy its local endpoint or stop the owning process. **Refresh** or **F5** reloads the tables.

Stopping a process closes all of its connections and can discard unsaved work. Inspector verifies the process identity before terminating it and blocks Windows critical processes. Windows can deny access to processes owned by other users or services.
