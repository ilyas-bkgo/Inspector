using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Inspector;

internal static class ProcessControl
{
    public static bool CanStop(PortRow? row) =>
        row is { Pid: > 4, Created: not null } && row.Pid != Environment.ProcessId;

    public static void Stop(PortRow row)
    {
        if (!CanStop(row)) throw new InvalidOperationException("This process cannot be stopped from Inspector.");

        // Use one handle for verification and termination so PID reuse cannot change the target.
        using var handle = OpenProcess(0x1001, false, row.Pid);
        if (handle.IsInvalid ||
            !GetProcessTimes(handle, out long created, out _, out _, out _))
            throw new Win32Exception();

        if (DateTime.FromFileTimeUtc(created).Ticks != row.Created)
            throw new InvalidOperationException("The process changed since the last refresh.");
        if (!IsProcessCritical(handle, out bool critical))
            throw new Win32Exception();
        if (critical)
            throw new InvalidOperationException("Windows marks this process as critical.");
        if (!TerminateProcess(handle, 1))
            throw new Win32Exception();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access,
        [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(SafeProcessHandle handle,
        out long created, out long exited, out long kernel, out long user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsProcessCritical(SafeProcessHandle handle,
        [MarshalAs(UnmanagedType.Bool)] out bool critical);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(SafeProcessHandle handle, uint exitCode);
}
