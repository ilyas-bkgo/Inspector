# Inspector

Inspector is a Windows desktop utility for finding which process owns a local TCP or UDP port and stopping that process when you need to free the port. It reads the Windows IP Helper tables for IPv4 and IPv6.

## Try it on Windows

1. Open the repository’s **Actions** tab and select a successful **Windows build** run.
2. Download and extract **Inspector-win-x64** from the run’s artifacts.
3. Open **Inspector.exe** on x64 Windows. The executable includes its .NET runtime.
4. Search by local port, PID, process name, or address. The default view shows TCP listeners and bound UDP endpoints. Choose **All endpoints** to include other TCP states.
5. Select a row to copy its local endpoint or stop the owning process. **Refresh** or **F5** reloads the tables.

Stopping a process closes all of its connections and can discard unsaved work. Inspector verifies the process identity before terminating it and blocks Windows critical processes. Windows can deny access to processes owned by other users or services.

## Build locally

With the .NET 8 SDK on Windows, run this from the project root.

```powershell
dotnet run --project src/Inspector.csproj
```

For a quick smoke test, run the following from a separate Windows PowerShell window and leave it open. Search for `8765` in Inspector, verify the PID matches that window’s `$PID`, then stop the test process from Inspector and refresh.

```powershell
$PID
$listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 8765)
$listener.Start()
```
