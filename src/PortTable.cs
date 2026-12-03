using System.Buffers.Binary;
using System.Diagnostics;
using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;

namespace Inspector;

// A row combines a local socket with the process identity used by the interface.
internal sealed record PortRow(string Protocol, string Address, int Port, string Remote,
    string State, int Pid, string Name, long? Created);

internal static class PortTable
{
    // Windows reports TCP states as integers. The array index is the native state code.
    private static readonly string[] States =
    [
        "Unknown", "Closed", "Listen", "SYN sent", "SYN received", "Established",
        "FIN wait 1", "FIN wait 2", "Close wait", "Closing", "Last ACK", "Time wait", "Delete TCB"
    ];

    // Request socket tables that include the owning process ID.
    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable([Out] byte[]? buffer, ref int size,
        [MarshalAs(UnmanagedType.Bool)] bool sort, int family, int tableClass, uint reserved);

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedUdpTable([Out] byte[]? buffer, ref int size,
        [MarshalAs(UnmanagedType.Bool)] bool sort, int family, int tableClass, uint reserved);

    public static PortRow[] Read()
    {
        // Capture process identity first so newly created processes are not assumed stoppable.
        var owners = new Dictionary<int, (string Name, long? Created)>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try { owners[process.Id] = (process.ProcessName, null); }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { continue; }

                try { owners[process.Id] = (owners[process.Id].Name, process.StartTime.ToUniversalTime().Ticks); }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
            }
        }

        var rows = new List<PortRow>();
        // Windows returns separate tables for each protocol and address family.
        foreach (bool tcp in new[] { true, false })
        foreach (bool ipv6 in new[] { false, true })
        {
            byte[] table = ReadNative(tcp, ipv6);
            // Each table starts with a row count, followed by fixed-size native rows.
            int stride = (tcp, ipv6) switch { (true, true) => 56, (true, false) => 24, (false, true) => 28, _ => 12 };
            int count = Integer(table, 0);
            if (count < 0 || count > (table.Length - 4) / stride)
                throw new InvalidDataException("Windows returned an invalid port table.");

            for (int i = 0; i < count; i++)
            {
                var row = table.AsSpan(4 + i * stride, stride);
                // Field offsets differ between the four native row layouts.
                int pid = Integer(row, stride - 4);
                int offset = tcp && !ipv6 ? 4 : 0;
                int state = tcp ? Integer(row, ipv6 ? 48 : 0) : 0;
                int port = Port(row, offset + (ipv6 ? 20 : 4));
                string remote = tcp && state != 2 ? Endpoint(row, ipv6 ? 24 : 12, ipv6) : "";
                var owner = owners.GetValueOrDefault(pid);
                rows.Add(new(tcp ? "TCP" : "UDP", Address(row, offset, ipv6), port, remote,
                    tcp ? States[Math.Clamp(state, 0, States.Length - 1)] : "Bound",
                    pid, owner.Name ?? (pid == 0 ? "—" : "Unknown"), owner.Created));
            }
        }
        return rows.OrderBy(row => row.Port).ThenBy(row => row.Protocol)
            .ThenBy(row => row.Address).ThenBy(row => row.Pid).ToArray();
    }

    // Ask Windows for the required buffer size and retry if the table grows while reading it.
    private static byte[] ReadNative(bool tcp, bool ipv6)
    {
        const uint insufficientBuffer = 122;
        int family = ipv6 ? 23 : 2;
        int size = 0;
        byte[]? buffer = null;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            uint result = tcp ? GetExtendedTcpTable(buffer, ref size, false, family, 5, 0)
                : GetExtendedUdpTable(buffer, ref size, false, family, 1, 0);
            if (result == 0 && buffer is { Length: >= 4 }) return buffer;
            if (result != insufficientBuffer || size < 4) throw new Win32Exception((int)result);
            buffer = new byte[size];
        }
        throw new IOException("The Windows port table kept changing. Refresh to try again.");
    }

    private static int Integer(ReadOnlySpan<byte> row, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(row[offset..]);

    // Windows stores ports in network byte order, even though other fields use little-endian.
    private static int Port(ReadOnlySpan<byte> row, int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(row[offset..]);

    // IPv6 includes a scope ID for addresses tied to a particular network interface.
    private static string Address(ReadOnlySpan<byte> row, int offset, bool ipv6) =>
        ipv6 ? new IPAddress(row.Slice(offset, 16), (uint)Integer(row, offset + 16)).ToString()
             : new IPAddress(row.Slice(offset, 4)).ToString();

    private static string Endpoint(ReadOnlySpan<byte> row, int offset, bool ipv6)
    {
        string address = Address(row, offset, ipv6);
        int port = Port(row, offset + (ipv6 ? 20 : 4));
        return ipv6 ? $"[{address}]:{port}" : $"{address}:{port}";
    }
}
