using System.ComponentModel;

namespace Inspector;

internal sealed class InspectorWindow : Form
{
    private readonly TextBox search = new() { Width = 240, PlaceholderText = "Port, process, PID or address", AccessibleName = "Search ports" };
    private readonly ComboBox filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, AccessibleName = "Endpoint filter" };
    private readonly Button refresh = new() { Text = "Refresh (F5)", AutoSize = true };
    private readonly Button copy = new() { Text = "Copy endpoint", AutoSize = true, Enabled = false };
    private readonly Button stop = new() { Text = "Stop process…", AutoSize = true, Enabled = false };
    private readonly ToolStripStatusLabel status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, MultiSelect = false, RowHeadersVisible = false,
        AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        BackgroundColor = SystemColors.Window, BorderStyle = BorderStyle.FixedSingle
    };
    private PortRow[] rows = [];
    private bool loading;
    private string? message;
    private PortRow? Selected => grid.SelectedRows.Count == 1 ? grid.SelectedRows[0].Tag as PortRow : null;

    public InspectorWindow()
    {
        Text = "Inspector — Windows ports";
        ClientSize = new(1060, 620);
        MinimumSize = new(820, 360);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont;
        KeyPreview = true;

        filter.Items.AddRange(["Listening & bound", "All endpoints", "TCP listeners", "UDP"]);
        filter.SelectedIndex = 0;
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new(8), WrapContents = false };
        toolbar.Controls.AddRange([search, filter, refresh, copy, stop]);
        var footer = new StatusStrip { Dock = DockStyle.Fill, SizingGrip = false };
        footer.Items.Add(status);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(toolbar, 0, 0);
        layout.Controls.Add(grid, 0, 1);
        layout.Controls.Add(footer, 0, 2);
        Controls.Add(layout);

        foreach (var column in new (string Label, int Weight)[]
        {
            ("Process", 130), ("PID", 45), ("Protocol", 55), ("Port", 45),
            ("Local address", 145), ("Remote endpoint", 145), ("State", 75)
        })
        {
            int index = grid.Columns.Add(column.Label, column.Label);
            grid.Columns[index].FillWeight = column.Weight;
            grid.Columns[index].ValueType = column.Label is "PID" or "Port" ? typeof(int) : typeof(string);
        }

        search.TextChanged += (_, _) => Render();
        filter.SelectedIndexChanged += (_, _) => Render();
        grid.SelectionChanged += (_, _) => UpdateButtons();
        refresh.Click += async (_, _) => await RefreshPorts();
        stop.Click += async (_, _) => await StopSelected();
        copy.Click += (_, _) => CopySelected();
        Shown += async (_, _) => await RefreshPorts();
        KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.F5)
            {
                e.SuppressKeyPress = true;
                await RefreshPorts();
            }
            if (e.Control && e.KeyCode == Keys.F)
            {
                e.SuppressKeyPress = true;
                search.Focus();
                search.SelectAll();
            }
        };
    }

    private async Task RefreshPorts(string? success = null)
    {
        if (loading) return;
        loading = true;
        message = "Reading Windows port tables…";
        status.Text = message;
        UpdateButtons();
        try
        {
            rows = await Task.Run(PortTable.Read);
            message = success;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            rows = [];
            message = $"Refresh failed. {ex.Message}";
        }
        finally
        {
            loading = false;
            if (!IsDisposed) Render();
        }
    }

    private void Render()
    {
        PortRow? previous = Selected;
        string query = search.Text.Trim();
        var comparison = StringComparison.OrdinalIgnoreCase;
        var sortedColumn = grid.SortedColumn;
        var sortOrder = grid.SortOrder;
        grid.Rows.Clear();
        DataGridViewRow? match = null;
        foreach (PortRow row in rows)
        {
            bool included = filter.SelectedIndex switch
            {
                0 => row.State is "Listen" or "Bound",
                2 => row.State == "Listen",
                3 => row.Protocol == "UDP",
                _ => true
            };
            if (!included) continue;
            if (query.Length > 0 && !row.Name.Contains(query, comparison) &&
                !row.Address.Contains(query, comparison) && !row.Remote.Contains(query, comparison) &&
                query != row.Port.ToString() && query != row.Pid.ToString()) continue;

            int index = grid.Rows.Add(row.Name, row.Pid, row.Protocol, row.Port, row.Address, row.Remote, row.State);
            var entry = grid.Rows[index];
            entry.Tag = row;
            if (row == previous) match = entry;
        }

        if (sortedColumn is not null && sortOrder != SortOrder.None)
            grid.Sort(sortedColumn, sortOrder == SortOrder.Ascending ? ListSortDirection.Ascending : ListSortDirection.Descending);
        grid.ClearSelection();
        if (match is not null) match.Selected = true;
        status.Text = message ?? $"{grid.Rows.Count:N0} matching endpoints  ·  {rows.Length:N0} total";
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        refresh.Enabled = !loading;
        copy.Enabled = Selected is not null;
        stop.Enabled = !loading && ProcessControl.CanStop(Selected);
    }

    private void CopySelected()
    {
        if (Selected is not { } row) return;
        string address = row.Address.Contains(':') ? $"[{row.Address}]" : row.Address;
        try
        {
            Clipboard.SetText($"{address}:{row.Port}");
            status.Text = "Local endpoint copied.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            status.Text = "Clipboard is busy. Try again.";
        }
    }

    private async Task StopSelected()
    {
        if (loading || Selected is not { } row || !ProcessControl.CanStop(row)) return;
        var answer = MessageBox.Show(this,
            $"Force stop {row.Name} (PID {row.Pid})?\n\nThis ends the entire process and closes all its connections. Unsaved work may be lost.",
            "Stop process", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;

        try
        {
            ProcessControl.Stop(row);
            await RefreshPorts($"Stop requested for {row.Name} (PID {row.Pid}).");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(this, ex.Message, "Unable to stop process", MessageBoxButtons.OK, MessageBoxIcon.Error);
            await RefreshPorts();
        }
    }
}
