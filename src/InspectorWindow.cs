using System.ComponentModel;

namespace Inspector;

internal sealed class InspectorWindow : Form
{
    // Keep references to controls that refresh, filtering, and selection update.
    private readonly TextBox search = new() { Width = 272, PlaceholderText = "Port, process, PID or address", AccessibleName = "Search ports" };
    private readonly ComboBox filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 168, AccessibleName = "Endpoint filter" };
    private readonly Button refresh = new() { Text = "Refresh (F5)", AutoSize = true };
    private readonly Label selection = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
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
    // Store the full snapshot so searching does not need another Windows API call.
    private PortRow[] rows = [];
    private bool loading;
    private string? message;
    private PortRow? Selected => grid.SelectedRows.Count == 1 ? grid.SelectedRows[0].Tag as PortRow : null;

    public InspectorWindow()
    {
        Text = "Inspector";
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(1080, 660);
        MinimumSize = new(820, 420);
        Font = new Font("Segoe UI", 10F);
        KeyPreview = true;

        // Put search and filtering above the grid and actions beside the selected endpoint.
        filter.Items.AddRange(["Listening & bound", "All endpoints", "TCP listeners", "UDP"]);
        filter.SelectedIndex = 0;
        var header = CreateHeader();
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true, Margin = new Padding(0, 14, 0, 12)
        };
        search.Margin = new Padding(0, 5, 12, 5);
        filter.Margin = new Padding(0, 5, 12, 5);
        refresh.Margin = new Padding(0, 0, 0, 0);
        toolbar.Controls.AddRange([search, filter, refresh]);

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false, Margin = Padding.Empty
        };
        copy.Margin = new Padding(0, 0, 8, 0);
        stop.Margin = Padding.Empty;
        actions.Controls.AddRange([copy, stop]);

        var selectionBar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1,
            Padding = new Padding(12, 10, 12, 10), Margin = Padding.Empty
        };
        selectionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        selectionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        selectionBar.Controls.Add(selection, 0, 0);
        selectionBar.Controls.Add(actions, 1, 0);

        var footer = new StatusStrip { Dock = DockStyle.Fill, SizingGrip = false, Padding = Padding.Empty };
        footer.Items.Add(status);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(22, 18, 22, 10)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Margin = Padding.Empty;
        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(toolbar, 0, 1);
        layout.Controls.Add(grid, 0, 2);
        layout.Controls.Add(selectionBar, 0, 3);
        layout.Controls.Add(footer, 0, 4);
        Controls.Add(layout);

        ConfigureGrid();
        ApplyPalette(selectionBar, footer);
        UpdateButtons();

        // Connect controls and keyboard shortcuts to the shared handlers.
        search.TextChanged += (_, _) => Render();
        filter.SelectedIndexChanged += (_, _) => Render();
        grid.SelectionChanged += (_, _) => UpdateButtons();
        refresh.Click += async (_, _) => await RefreshPorts();
        stop.Click += async (_, _) => await StopSelected();
        copy.Click += (_, _) => CopySelected();
        Shown += async (_, _) =>
        {
            search.Focus();
            await RefreshPorts();
        };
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

    // Build the title and introductory text separately from the interactive controls.
    private static Control CreateHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty
        };
        var title = new Label
        {
            Text = "Port inspector", AutoSize = true, Font = new Font("Segoe UI", 24F, FontStyle.Bold),
            Margin = Padding.Empty
        };
        var subtitle = new Label
        {
            Text = "Find the process using a local TCP or UDP port.", AutoSize = true,
            Margin = new Padding(2, 3, 0, 0)
        };
        header.Controls.Add(title, 0, 0);
        header.Controls.Add(subtitle, 0, 1);
        return header;
    }

    // Set column order, spacing, and types. Numeric types keep ports and PIDs sorted numerically.
    private void ConfigureGrid()
    {
        grid.AccessibleName = "Local network endpoints";
        grid.AllowUserToResizeRows = false;
        grid.RowTemplate.Height = 34;
        grid.ColumnHeadersHeight = 36;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.DefaultCellStyle.Padding = new Padding(8, 0, 8, 0);
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(8, 0, 8, 0);
        grid.ColumnHeadersDefaultCellStyle.Font = new Font(Font, FontStyle.Bold);

        foreach (var column in new (string Label, int Weight, int Minimum, bool Numeric)[]
        {
            ("Port", 56, 76, true), ("Protocol", 56, 88, false), ("Process", 142, 110, false),
            ("PID", 52, 70, true), ("Local address", 135, 108, false),
            ("Remote endpoint", 153, 135, false), ("State", 82, 102, false)
        })
        {
            var item = grid.Columns[grid.Columns.Add(column.Label, column.Label)];
            item.FillWeight = column.Weight;
            item.MinimumWidth = column.Minimum;
            item.ValueType = column.Numeric ? typeof(int) : typeof(string);
        }

        grid.Columns["Port"].DefaultCellStyle.Font = new Font(Font, FontStyle.Bold);
        grid.Columns["Local address"].DefaultCellStyle.Font = new Font("Consolas", 10F);
        grid.Columns["Remote endpoint"].DefaultCellStyle.Font = grid.Columns["Local address"].DefaultCellStyle.Font;
        grid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || grid.Columns[e.ColumnIndex].Name != "State") return;
            if (!SystemInformation.HighContrast && e.CellStyle is { } style)
            {
                style.ForeColor = e.Value switch
                {
                    "Listen" => Color.FromArgb(0, 98, 73),
                    "Bound" => Color.FromArgb(24, 80, 143),
                    _ => ForeColor
                };
            }
            if (e.Value is "Listen")
            {
                e.Value = "Listening";
                e.FormattingApplied = true;
            }
        };
    }

    // Keep the native control colors when Windows High Contrast is active.
    private void ApplyPalette(Control selectionBar, StatusStrip footer)
    {
        foreach (Button button in new[] { refresh, copy, stop })
            button.Padding = new Padding(10, 4, 10, 4);

        if (SystemInformation.HighContrast) return;

        BackColor = Color.FromArgb(241, 246, 245);
        ForeColor = Color.FromArgb(23, 42, 50);
        selectionBar.BackColor = Color.FromArgb(228, 239, 236);
        footer.BackColor = BackColor;
        status.ForeColor = Color.FromArgb(52, 77, 84);
        grid.EnableHeadersVisualStyles = false;
        grid.GridColor = Color.FromArgb(218, 230, 227);
        grid.DefaultCellStyle.ForeColor = ForeColor;
        grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(202, 231, 222);
        grid.DefaultCellStyle.SelectionForeColor = ForeColor;
        grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(247, 250, 249);
        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(28, 53, 62);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = grid.ColumnHeadersDefaultCellStyle.BackColor;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Color.White;
        StyleButton(refresh, Color.FromArgb(0, 91, 72), Color.White);
        StyleButton(copy, Color.White, ForeColor);
        StyleButton(stop, Color.FromArgb(255, 240, 237), Color.FromArgb(130, 36, 30));
    }

    private static void StyleButton(Button button, Color background, Color foreground)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor = Color.FromArgb(112, 137, 138);
        button.BackColor = background;
        button.ForeColor = foreground;
    }

    // Read the tables off the UI thread and prevent overlapping refreshes.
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

    // Filter the cached snapshot and restore the previous sort and selection when possible.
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

            // Keep the original row with the displayed cells, including its process creation time.
            int index = grid.Rows.Add(row.Port, row.Protocol, row.Name, row.Pid, row.Address, row.Remote, row.State);
            var entry = grid.Rows[index];
            entry.Tag = row;
            if (row == previous) match = entry;
        }

        if (sortedColumn is not null && sortOrder != SortOrder.None)
            grid.Sort(sortedColumn, sortOrder == SortOrder.Ascending ? ListSortDirection.Ascending : ListSortDirection.Descending);
        grid.ClearSelection();
        if (match is not null) match.Selected = true;
        status.Text = message ?? (grid.Rows.Count == 0
            ? "No endpoints match the current filters."
            : $"Showing {grid.Rows.Count:N0} of {rows.Length:N0} endpoints");
        UpdateButtons();
    }

    // Derive available actions from the current selection and refresh state.
    private void UpdateButtons()
    {
        refresh.Enabled = !loading;
        var row = Selected;
        copy.Enabled = row is not null;
        stop.Enabled = !loading && ProcessControl.CanStop(row);
        selection.Text = row is null
            ? "Select an endpoint to copy its address or stop its process."
            : $"{row.Name}  ·  PID {row.Pid}  ·  {row.Protocol} port {row.Port}";
    }

    // Bracket IPv6 addresses so the copied endpoint separates the address from the port.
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

    // Ask for confirmation before ending the whole process, then refresh the endpoint list.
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
