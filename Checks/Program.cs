using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Lab06;
using Lab06.ClientCore;
using Lab06.Server;
using Microsoft.Data.Sqlite;

const string Sku = "SKU-100";

// Tiến trình ghi phiếu cục bộ rồi đứng chờ để tiến trình kiểm thử buộc kết thúc.
if (args is ["--write-local", var localPath])
{
    var local = new LocalStore(localPath);
    for (int i = 0; i < 5; i++) local.Save("A", Sku, "OUT", 1);
    Console.WriteLine("COMMITTED");
    await Task.Delay(Timeout.Infinite);
    return;
}

var root = Path.GetFullPath(Path.Combine("artifacts", "checks", Guid.NewGuid().ToString("N")));
var serverPath = Path.Combine(root, "server.db");
using var serverStop = new CancellationTokenSource();
using var server = new TcpHost(new Inventory(serverPath), new Dictionary<string, string>
{
    ["A"] = "lab-a", ["B"] = "lab-b", ["C"] = "lab-c"
}, IPAddress.Loopback, 0);
server.Start();
var listener = server.Run(serverStop.Token);
await using var a = new TestClient("A") { Port = server.Port, Path = Path.Combine(root, "A.db") };
await using var b = new TestClient("B") { Port = server.Port, Path = Path.Combine(root, "B.db") };
await using var c = new TestClient("C") { Port = server.Port, Path = Path.Combine(root, "C.db") };

try
{
    a.Start();
    b.Start();
    await Until(() => a.Online && b.Online && a.Qty == 50 && b.Qty == 50, "initial sync");

    var watch = Stopwatch.StartNew();
    a.Save("ADJUST", 45);
    await Until(() => b.Qty == 45, "D1 automatic refresh");
    Must(watch.ElapsedMilliseconds <= 2000, "D1 deadline");
    Console.WriteLine($"D1 | B=45 after {watch.ElapsedMilliseconds} ms over loopback TCP.");

    await a.Pause();
    a.Save("OUT", 5);
    b.Save("OUT", 3);
    await Until(() => b.Qty == 42 && b.Pending == 0, "B commits sale");
    Must(a.Qty == 40 && a.Pending == 1, "A keeps local sale");
    a.Start();
    await Until(() => a.Qty == 37 && b.Qty == 37 && a.Pending == 0, "D3 merge");
    Must(Scalar("SELECT Qty FROM Products") == 37, "D3 server balance");
    Console.WriteLine("D3 | A=40 offline, B=42, merged A/B/server=37.");

    await a.Pause();
    a.Save("RENAME", name: "But bi xanh");
    b.Save("RENAME", name: "But bi xanh Thien Long");
    await Until(() => b.Pending == 0, "B rename committed");
    a.Start();
    await Until(() => a.Pending == 0 && a.Name == b.Name, "D4 conflict");
    Must(a.Name == "But bi xanh Thien Long" && Scalar("SELECT COUNT(*) FROM Conflicts") == 1
        && a.Store.View("A").Conflicts == 1, "D4 records losing rename");
    Console.WriteLine("D4 | B name retained, A and server log the conflict.");

    await a.Pause();
    var before = Scalar("SELECT MAX(Seq) FROM Operations");
    var ids = Enumerable.Range(0, 20).Select(_ => a.Save("OUT", 1).OpId).ToHashSet();
    // Gửi phiếu đầu qua TCP bằng một phiên riêng. A vẫn chưa ghi nhận phản hồi trong DB cục bộ.
    using (var tcp = new TcpClient())
    {
        using var budget = new CancellationTokenSource(3000);
        await tcp.ConnectAsync(IPAddress.Loopback, server.Port, budget.Token);
        using var wire = new Wire(tcp);
        var login = await wire.Exchange(new("LOGIN", "A", "lab-a"), budget.Token);
        Must(login.Error is null, "login for replay check");
        var (seq, pending) = a.Store.Prepare();
        await wire.Write(new Request("SYNC", LastSeq: seq!.Value, Op: pending), budget.Token);
        // Không đọc ACK của phiên này, xác minh commit trực tiếp bằng CSDL thật.
        await Until(() => Scalar("SELECT MAX(Seq) FROM Operations") > before, "commit before retry");
    }

    a.Start();
    await Until(() => a.Pending == 0 && a.Qty == 17 && b.Qty == 17, "D5 queue drains");
    Must(IdsAfter(before).SetEquals(ids), "D5 exact set of twenty IDs");
    Console.WriteLine("D5 | 20/20 IDs, one replay after commit without reading ACK, A/B/server=17.");

    c.Start();
    await Until(() => c.Online && c.Qty == 17 && c.Name == a.Name, "D6 fresh snapshot");
    Must(a.Online && b.Online && c.Store.History("C").Length == a.Store.History("A").Length, "D6 history");
    Console.WriteLine("D6 | Fresh C has balance, name and history while A/B stay connected.");

    await a.Pause();
    before = Scalar("SELECT MAX(Seq) FROM Operations");
    var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, UseShellExecute = false };
    start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
    start.ArgumentList.Add("--write-local");
    start.ArgumentList.Add(a.Path);
    using (var child = Process.Start(start)!)
    {
        try { Must(await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)) == "COMMITTED", "child committed"); }
        finally
        {
            if (!child.HasExited) child.Kill();
            await child.WaitForExitAsync();
        }
    }

    a.Reopen();
    Must(a.Store.CanOpenOffline("lab-a") && a.Pending == 5 && a.Qty == 12, "D7 reopens saved queue");
    ids = a.Store.History("A").Where(i => i.Status == "Pending").Select(i => i.Op.OpId).ToHashSet();
    a.Start();
    await Until(() => a.Pending == 0 && a.Qty == 12 && b.Qty == 12 && c.Qty == 12, "D7 queue drains");
    Must(IdsAfter(before).SetEquals(ids) && ids.Count == 5, "D7 exact IDs");
    Must(new Inventory(serverPath).Snapshot(new("SNAPSHOT")).Products!.Single().Qty == 12, "existing server survives reopen");
    Console.WriteLine("D7 | Killed writer process, reopened 5/5 pending IDs, A/B/C/server=12.");
    Console.WriteLine("Physical LAN, D2 adapter removal, and D5 repeated cable cuts require the classroom run.");
    Console.WriteLine($"Test DB: {serverPath}");
}
finally
{
    serverStop.Cancel();
    try { await listener; }
    catch (OperationCanceledException) { }
}

static void Must(bool condition, string test)
{
    if (!condition) throw new InvalidOperationException(test);
}

static async Task Until(Func<bool> condition, string test)
{
    var watch = Stopwatch.StartNew();
    while (!condition())
    {
        Must(watch.Elapsed < TimeSpan.FromSeconds(12), "Timed out: " + test);
        await Task.Delay(20);
    }
}

SqliteConnection OpenServer()
{
    var db = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = serverPath, Mode = SqliteOpenMode.ReadOnly }.ToString());
    db.Open();
    return db;
}

long Scalar(string sql)
{
    using var db = OpenServer();
    using var command = db.CreateCommand();
    command.CommandText = sql;
    return (long)command.ExecuteScalar()!;
}

HashSet<Guid> IdsAfter(long seq)
{
    using var db = OpenServer();
    using var command = db.CreateCommand();
    command.CommandText = "SELECT OpId FROM Operations WHERE Seq > $seq AND Branch='A' AND Kind='OUT'";
    command.Parameters.AddWithValue("$seq", seq);
    using var reader = command.ExecuteReader();
    var ids = new HashSet<Guid>();
    while (reader.Read()) Must(ids.Add(Guid.Parse(reader.GetString(0))), "duplicate ID in server DB");
    return ids;
}

sealed class TestClient(string branch) : IAsyncDisposable
{
    private CancellationTokenSource? stop;
    private Task? task;
    private SyncWorker? worker;
    private LocalStore? store;
    public string Path { get; set; } = "";
    public int Port { get; set; }
    public LocalStore Store => store ??= new LocalStore(Path);
    public long Qty => Store.View(branch).Products.SingleOrDefault()?.Qty ?? -1;
    public string? Name => Store.View(branch).Products.SingleOrDefault()?.Name;
    public int Pending => Store.View(branch).Pending;
    public bool Online => worker?.State.Online == true;
    public Operation Save(string kind, long qty = 0, string? name = null)
    {
        var op = Store.Save(branch, "SKU-100", kind, qty, name)!;
        worker?.Notify();
        return op;
    }
    public void Start()
    {
        stop = new CancellationTokenSource();
        worker = new SyncWorker(new("127.0.0.1", Port, branch, "lab-" + branch.ToLowerInvariant()), Store);
        task = worker.Run(stop.Token);
    }
    public void Reopen() => store = new LocalStore(Path);
    public async Task Pause()
    {
        if (stop is null) return;
        stop.Cancel();
        await task!;
        worker?.Dispose();
        worker = null;
        stop.Dispose();
        stop = null;
    }
    public async ValueTask DisposeAsync() => await Pause();
}

