using Lab06.ClientCore;

namespace Lab06.Client;

public sealed class MainForm : Form
{
    private readonly TextBox host = new() { Text = "127.0.0.1", Width = 130 };
    private readonly NumericUpDown port = new() { Minimum = 1, Maximum = 65535, Value = 5050, Width = 75 };
    private readonly TextBox branch = new() { Text = "A", Width = 65, MaxLength = 32 };
    private readonly TextBox password = new() { Width = 105, UseSystemPasswordChar = true, MaxLength = 120 };
    private readonly Button login = new() { Text = "Mở kho", AutoSize = true };
    private readonly Label connection = new() { AutoSize = true, Font = new Font("Segoe UI", 11, FontStyle.Bold) };
    private readonly Label notice = new() { AutoSize = true, MaximumSize = new Size(920, 0) };
    private readonly DataGridView products = MakeGrid();
    private readonly FlowLayoutPanel actions = MakeBar();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 125 };
    private CancellationTokenSource? stop;
    private readonly Button disconnect = new() { Text = "Đổi kết nối", AutoSize = true, Enabled = false };
    private LocalStore? store;
    private SyncWorker? worker;
    private Task? session;
    private readonly string profile;
    private Endpoint? activeEndpoint;
    private bool savedLastEndpoint;
    private string activeBranch = "";
    private bool allowed;
    private long drawnRevision = -1;

    public MainForm(string profile)
    {
        this.profile = profile;
        Text = $"Kho hàng chi nhánh · {profile}";
        Font = new Font("Segoe UI", 10);
        MinimumSize = new Size(840, 410);
        Size = new Size(1010, 540);
        StartPosition = FormStartPosition.CenterScreen;
        if (LocalStore.LoadLastEndpoint(profile) is { } saved)
        {
            if (!string.IsNullOrWhiteSpace(saved.Host)) host.Text = saved.Host;
            if (saved.Port is >= 1 and <= 65535) port.Value = saved.Port;
            if (!string.IsNullOrWhiteSpace(saved.Branch)) branch.Text = saved.Branch[..Math.Min(saved.Branch.Length, branch.MaxLength)];
        }

        if (LocalStore.LoadLastEndpoint(profile) is { } last)
        {
            host.Text = last.Host;
            port.Value = last.Port;
            branch.Text = last.Branch;
            Shown += (_, _) => password.Focus();
        }

        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 5, Dock = DockStyle.Fill, Padding = new Padding(14) };
        for (int i = 0; i < 5; i++) layout.RowStyles.Add(new(i == 3 ? SizeType.Percent : SizeType.AutoSize, i == 3 ? 100 : 0));
        var settings = MakeBar();
        settings.Controls.AddRange([Caption("Máy chủ"), host, Caption("Cổng"), port,
            Caption("Chi nhánh"), branch, Caption("Mật khẩu"), password, login, disconnect]);
        disconnect.Click += async (_, _) => await CloseWarehouse();
        login.Click += async (_, _) => await OpenWarehouse(profile);
        AcceptButton = login;
        layout.Controls.Add(settings, 0, 0);
        connection.Text = "Nhập địa chỉ máy chủ và tài khoản chi nhánh";
        layout.Controls.Add(connection, 0, 1);
        layout.Controls.Add(notice, 0, 2);

        AddColumn(products, "Mã hàng", 22);
        AddColumn(products, "Tên hàng", 60);
        AddColumn(products, "Tồn", 18);
        layout.Controls.Add(products, 0, 3);

        AddAction("Nhập hàng", () => Edit("IN", "Nhập hàng"));
        AddAction("Xuất hàng", () => Edit("OUT", "Xuất hàng"));
        AddAction("Sửa tồn", () => Edit("ADJUST", "Sửa tồn"));
        AddAction("Đổi tên", () => Edit("RENAME", "Đổi tên"));
        AddAction("Lịch sử phiếu", () => ShowHistory(false));
        AddAction("Nhật ký xung đột", () => ShowHistory(true));
        actions.Enabled = false;
        layout.Controls.Add(actions, 0, 4);
        Controls.Add(layout);
        timer.Tick += (_, _) => RefreshWarehouse();
        timer.Start();
    }

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(6, 7, 3, 0) };
    private static FlowLayoutPanel MakeBar() => new() { AutoSize = true, Dock = DockStyle.Fill };
    private static DataGridView MakeGrid() => new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, MultiSelect = false, RowHeadersVisible = false,
        AllowUserToAddRows = false, AllowUserToDeleteRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = SystemColors.Window
    };

    private static void AddColumn(DataGridView grid, string caption, float weight) =>
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = caption, FillWeight = weight,
            SortMode = DataGridViewColumnSortMode.NotSortable });

    private void AddAction(string title, Action action)
    {
        var button = new Button { Text = title, AutoSize = true, Padding = new Padding(4) };
        button.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException
                or Microsoft.Data.Sqlite.SqliteException)
            {
                MessageBox.Show(this, ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        actions.Controls.Add(button);
    }

    private async Task OpenWarehouse(string profile)
    {
        var endpoint = new Endpoint(host.Text.Trim(), (int)port.Value, branch.Text.Trim().ToUpperInvariant(), password.Text);
        if (endpoint.Host.Length == 0 || endpoint.Branch.Length == 0 || endpoint.Password.Length == 0)
        {
            MessageBox.Show(this, "Nhập máy chủ, chi nhánh và mật khẩu.");
            return;
        }
        if (session is { IsCompleted: false }) return;
        login.Enabled = false;
        try
        {
            worker?.Dispose();
            worker = null;
            activeBranch = endpoint.Branch;
            var opened = await Task.Run(() => new LocalStore(LocalStore.PathFor(endpoint, profile)));
            var (hasLocal, cached) = await Task.Run(() =>
                (opened.InventoryId() is not null, opened.CanOpenOffline(endpoint.Password)));
            if (IsDisposed) return;
            if (hasLocal && !cached)
            {
                connection.Text = $"{activeBranch} · Sai mật khẩu cục bộ";
                connection.ForeColor = Color.DarkRed;
                SetLoginEnabled(true);
                MessageBox.Show(this, "Sai mật khẩu cho kho đã lưu trên máy. Vui lòng nhập lại.",
                    "Mở kho", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            store = opened;
            allowed = cached;
            activeEndpoint = endpoint;
            savedLastEndpoint = cached;
            if (cached) LocalStore.SaveLastEndpoint(profile, endpoint);
            drawnRevision = -1;
            var sync = new SyncWorker(endpoint, opened);
            worker = sync;
            stop = new CancellationTokenSource();
            var token = stop.Token;
            session = Task.Run(() => sync.Run(token));
            disconnect.Enabled = true;
            SetLoginEnabled(false);
            RefreshWarehouse();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            connection.Text = "Không mở được kho: " + ex.Message;
            SetLoginEnabled(true);
        }
    }

    private void SetLoginEnabled(bool enabled)
    {
        foreach (var control in new Control[] { host, port, branch, password, login }) control.Enabled = enabled;
    }

    private void RefreshWarehouse()
    {
        if (worker is null || store is null) return;
        var state = worker.State;
        connection.Text = $"{activeBranch} · {state.Text}";
        connection.ForeColor = state.Online ? Color.DarkGreen : Color.DarkRed;
        if (!savedLastEndpoint && state.Online && activeEndpoint is not null)
        {
            savedLastEndpoint = true;
            LocalStore.SaveLastEndpoint(profile, activeEndpoint);
        }
        allowed |= state.Online;
        if (!allowed) return;
        try
        {
            long revision = store.Revision;
            if (revision == drawnRevision) return;
            var view = store.View(activeBranch);
            actions.Enabled = view.Initialized;
            drawnRevision = revision;
            var sku = products.CurrentRow?.Tag as Product;
            products.Rows.Clear();
            foreach (var product in view.Products)
            {
                var row = products.Rows[products.Rows.Add(product.Sku, product.Name, product.Qty)];
                row.Tag = product;
                if (product.Qty < 0) row.DefaultCellStyle.ForeColor = Color.DarkRed;
                if (product.Sku == sku?.Sku) products.CurrentCell = row.Cells[0];
            }
            var latestConflict = view.Conflicts == 0 ? null : store.History(activeBranch)
                .First(x => x.Status == "Conflict" && x.Branch == activeBranch).Change;
            notice.Text = $"Phiếu chờ: {view.Pending}   ·   Xung đột đổi tên: {view.Conflicts}" +
                (latestConflict is null ? "" :
                    $"\nĐề xuất “{latestConflict.Op.NewName}”, giữ “{latestConflict.Result.Name}”. {latestConflict.Reason}") +
                (view.Products.Any(p => p.Qty < 0) ? "\nCó mặt hàng tồn âm cần đối soát." : "");
            notice.ForeColor = latestConflict is null ? SystemColors.ControlText : Color.DarkRed;
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) { notice.Text = "Lỗi đọc kho cục bộ: " + ex.Message; }
    }

    private void Edit(string kind, string title)
    {
        if (store is null || products.CurrentRow?.Tag is not Product product) return;
        if (kind == "RENAME" && store.HasPendingRename(product.Sku))
            throw new InvalidOperationException("Mặt hàng có một lần đổi tên đang chờ.");
        using var dialog = new Form
        {
            Text = title + " · " + product.Sku, StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, ClientSize = new Size(445, 112),
            MaximizeBox = false, MinimizeBox = false, Font = Font, ShowInTaskbar = false
        };
        var label = new Label { Text = kind switch { "RENAME" => "Tên mới", "ADJUST" => $"Tồn mới (hiện {product.Qty})", _ => "Số lượng" },
            AutoSize = true, Location = new Point(14, 11) };
        var value = new TextBox
        {
            Text = kind == "RENAME" ? product.Name : kind == "ADJUST" ? Math.Max(0, product.Qty).ToString() : "1",
            MaxLength = kind == "RENAME" ? 120 : 10, Location = new Point(14, 36), Width = 415
        };
        var ok = new Button { Text = "Lưu", DialogResult = DialogResult.OK, Location = new Point(260, 74) };
        var cancel = new Button { Text = "Hủy", DialogResult = DialogResult.Cancel, Location = new Point(350, 74) };
        dialog.Controls.AddRange([label, value, ok, cancel]);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        dialog.ActiveControl = value;
        value.SelectAll();
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        long quantity = 0;
        if (kind != "RENAME" && (!long.TryParse(value.Text, out quantity) || quantity < 0 || (quantity == 0 && kind != "ADJUST")))
            throw new ArgumentException("Nhập số nguyên hợp lệ.");
        if (store.Save(activeBranch, product.Sku, kind, quantity, kind == "RENAME" ? value.Text.Trim() : null,
            product.NameVersion) is null) return;
        worker?.Notify();
        RefreshWarehouse();
    }

    private void ShowHistory(bool conflictsOnly)
    {
        if (store is null) return;
        using var dialog = new Form { Text = conflictsOnly ? "Nhật ký xung đột" : "Lịch sử phiếu",
            StartPosition = FormStartPosition.CenterParent, Size = new Size(1120, 490), Font = Font };
        var grid = MakeGrid();
        foreach (var (caption, weight) in new (string, float)[]
            { ("Seq", 6), ("Chi nhánh", 9), ("Mã hàng", 10), ("Loại", 11),
              ("Trạng thái", 13), ("Chi tiết", 48), ("Mã phiếu (OpId)", 27) })
            AddColumn(grid, caption, weight);
        foreach (var entry in store.History(activeBranch))
        {
            if (conflictsOnly && entry.Status != "Conflict") continue;
            var op = entry.Op;
            string detail = op.Kind == "RENAME" ? op.NewName! : op.Delta.ToString("+0;-0;0");
            if (entry.Status == "Conflict") detail += $" → giữ “{entry.Change!.Result.Name}”";
            var status = entry.Status switch { "Pending" => "Đang chờ", "Conflict" => "Xung đột", _ => "Đã lưu server" };
            var index = grid.Rows.Add(entry.Seq?.ToString() ?? "", entry.Branch, op.Sku, op.Kind, status, detail, op.OpId);
            grid.Rows[index].Cells[5].ToolTipText = entry.Change?.Reason ?? detail;
        }
        dialog.Controls.Add(grid);
        dialog.ShowDialog(this);
    }

    private async Task CloseWarehouse()
    {
        disconnect.Enabled = false;
        SetLoginEnabled(false);
        await StopWorker();
        store = null;
        activeEndpoint = null;
        savedLastEndpoint = false;
        allowed = false;
        if (IsDisposed) return;
        actions.Enabled = false;
        products.Rows.Clear();
        notice.Text = "";
        connection.Text = "Nhập địa chỉ máy chủ và tài khoản chi nhánh";
        SetLoginEnabled(true);
    }

    private async Task StopWorker()
    {
        var ending = session;
        var cancellation = stop;
        var sync = worker;
        session = null;
        stop = null;
        worker = null;
        cancellation?.Cancel();
        try { if (ending is not null) await ending; }
        finally { sync?.Dispose(); cancellation?.Dispose(); }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Dispose();
        _ = StopWorker();
        base.OnFormClosed(e);
    }
}
