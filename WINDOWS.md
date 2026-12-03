# Run Inspector on Windows

## Open the portable app

1. Sign in to GitHub and open the repository’s [Actions tab](https://github.com/ilyas-bkgo/Inspector/actions).
2. Open the latest successful **Windows build** run on `main`.
3. Under **Artifacts**, download **Inspector-win-x64** and extract the ZIP.
4. Double-click `Inspector.exe` on x64 Windows. The executable includes its .NET runtime, so you can skip the SDK setup below.

## Run from your clone

Install the .NET 8 SDK on Windows. Open PowerShell in the cloned repository, in the folder containing this file, and run:

```powershell
dotnet run --project .\src\Inspector.csproj
```

## Test port lookup and process stopping

1. Open a separate PowerShell window for the test. Save any work in that window first, since Inspector will stop the entire test shell.
2. Run the commands below and leave the window open. The last line prints the PID of the shell that owns the test listener.

   ```powershell
   $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 8765)
   $listener.Start()
   $PID
   ```

3. In Inspector, press **F5** and search for `8765`. Verify that the TCP row shows `127.0.0.1`, the **Listening** state, and the PID printed by PowerShell.
4. Select the matching row, click **Stop process…**, and confirm. The test PowerShell window should close.
5. Press **F5** again if needed. The listener for that PID should disappear from the list.

If port `8765` is already in use, choose another port for the test and search for that number. Only stop the row whose PID matches your test PowerShell window.
