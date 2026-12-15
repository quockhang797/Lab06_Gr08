using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Lab06.ClientCore;

public record LocalView(Product[] Products, int Pending, int Conflicts, bool Initialized);
public record LocalEntry(Operation Op, string Status, string Branch, long? Seq, Change? Change);
public record SavedEndpoint(string Host, int Port, string Branch);

public sealed class LocalStore
{
    private readonly string connectionString;
    private readonly object gate = new();
    public long Revision => Interlocked.Read(ref revision);
    private long revision;

    public LocalStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        connectionString = new SqliteConnectionStringBuilder { DataSource = path, DefaultTimeout = 2 }.ToString();
        using var db = Open();
        using var setup = Command(db, null, """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS BaseProducts(Sku TEXT PRIMARY KEY, Name TEXT, Qty INTEGER, NameVersion INTEGER);
            CREATE TABLE IF NOT EXISTS LocalOps(Position INTEGER PRIMARY KEY AUTOINCREMENT, OpId TEXT UNIQUE,
                Payload TEXT NOT NULL, Status TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS History(Seq INTEGER PRIMARY KEY, OpId TEXT UNIQUE, Payload TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS Meta(Id INTEGER PRIMARY KEY CHECK(Id=1), LastSeq INTEGER NOT NULL,
                Salt TEXT NOT NULL, Verifier TEXT NOT NULL, InventoryId TEXT NOT NULL);
            """);
        setup.ExecuteNonQuery();
    }

    public static string ProfileDirectory(string profile) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Lab06_DeA", "clients", profile);

    public static SavedEndpoint? LoadLastEndpoint(string profile)
    {
        var path = Path.Combine(ProfileDirectory(profile), "last-endpoint.json");
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<SavedEndpoint>(File.ReadAllText(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static void SaveLastEndpoint(string profile, Endpoint endpoint)
    {
        var dir = ProfileDirectory(profile);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "last-endpoint.json"),
            JsonSerializer.Serialize(new SavedEndpoint(endpoint.Host, endpoint.Port, endpoint.Branch)));
    }

    public static string PathFor(Endpoint endpoint, string profile)
    {
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{endpoint.Host.ToLowerInvariant()}:{endpoint.Port}/{endpoint.Branch}")))[..16];
        return Path.Combine(ProfileDirectory(profile), key, "client.db");
    }

    private static string LastEndpointPath(string profile) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Lab06_DeA", "clients", profile, "last_endpoint.json");

    public static SavedEndpoint? LoadLastEndpoint(string profile)
    {
        try
        {
            var path = LastEndpointPath(profile);
            if (!File.Exists(path)) return null;
            var saved = JsonSerializer.Deserialize<SavedEndpoint>(File.ReadAllText(path));
            if (saved is null || string.IsNullOrWhiteSpace(saved.Host) || string.IsNullOrWhiteSpace(saved.Branch)
                || saved.Port < 1 || saved.Port > 65535)
                return null;
            return saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static void SaveLastEndpoint(string profile, Endpoint endpoint)
    {
        try
        {
            var path = LastEndpointPath(profile);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var payload = JsonSerializer.Serialize(new SavedEndpoint(endpoint.Host, endpoint.Port, endpoint.Branch));
            File.WriteAllText(path, payload);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(connectionString);
        db.Open();
        return db;
    }

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string sql,
        params (string Name, object Value)[] parameters)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }

    private static long? Cursor(SqliteConnection db, SqliteTransaction? tx)
    {
        using var cmd = Command(db, tx, "SELECT LastSeq FROM Meta WHERE Id=1");
        return (long?)cmd.ExecuteScalar();
    }

    public bool CanOpenOffline(string password)
    {
        lock (gate)
        {
            using var db = Open();
            using var cmd = Command(db, null, "SELECT Salt, Verifier FROM Meta WHERE Id=1");
            using var row = cmd.ExecuteReader();
            return row.Read() && CryptographicOperations.FixedTimeEquals(
                Key(password, Convert.FromHexString(row.GetString(0))), Convert.FromHexString(row.GetString(1)));
        }
    }

    private static byte[] Key(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, 100_000, HashAlgorithmName.SHA256, 32);

    public void Initialize(Reply snapshot, string password, string inventoryId)
    {
        lock (gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction();
            if (Cursor(db, tx).HasValue) throw new InvalidOperationException("Kho cục bộ đã được khởi tạo.");
            foreach (var product in snapshot.Products!) SaveProduct(db, tx, product);
            foreach (var item in snapshot.Changes!) SaveHistory(db, tx, item);
            var salt = RandomNumberGenerator.GetBytes(16);
            using var meta = Command(db, tx, "INSERT INTO Meta VALUES(1,$seq,$salt,$hash,$inventory)",
                ("$seq", snapshot.LastSeq), ("$salt", Convert.ToHexString(salt)),
                ("$hash", Convert.ToHexString(Key(password, salt))), ("$inventory", inventoryId));
            meta.ExecuteNonQuery();
            tx.Commit();
            Interlocked.Increment(ref revision);
        }
    }

    public string? InventoryId()
    {
        lock (gate)
        {
            using var db = Open();
            using var cmd = Command(db, null, "SELECT InventoryId FROM Meta WHERE Id=1");
            return cmd.ExecuteScalar() as string;
        }
    }

    public (long? Cursor, Operation? Pending) Prepare()
    {
        lock (gate)
        {
            using var db = Open();
            using var cmd = Command(db, null, "SELECT Payload FROM LocalOps WHERE Status='Pending' ORDER BY Position LIMIT 1");
            var payload = cmd.ExecuteScalar() as string;
            return (Cursor(db, null), payload is null ? null : JsonSerializer.Deserialize<Operation>(payload));
        }
    }

    public void Apply(Reply reply)
    {
        if (reply.Changes is not { Length: > 0 }) return;
        lock (gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction();
            var cursor = Cursor(db, tx) ?? throw new InvalidOperationException("Kho cục bộ chưa khởi tạo.");
            foreach (var change in reply.Changes)
            {
                if (change.Seq <= cursor) continue;
                SaveProduct(db, tx, change.Result);
                SaveHistory(db, tx, change);
                using var finish = Command(db, tx, "UPDATE LocalOps SET Status=$status WHERE OpId=$id",
                    ("$id", change.Op.OpId.ToString()), ("$status", change.Status));
                finish.ExecuteNonQuery();
                cursor = change.Seq;
            }
            using var advance = Command(db, tx, "UPDATE Meta SET LastSeq=$seq WHERE Id=1", ("$seq", cursor));
            advance.ExecuteNonQuery();
            tx.Commit();
            Interlocked.Increment(ref revision);
        }
    }

    private static void SaveProduct(SqliteConnection db, SqliteTransaction tx, Product product)
    {
        using var cmd = Command(db, tx, """
            INSERT INTO BaseProducts VALUES ($sku,$name,$qty,$version)
            ON CONFLICT(Sku) DO UPDATE SET Name=excluded.Name, Qty=excluded.Qty, NameVersion=excluded.NameVersion
            """, ("$sku", product.Sku), ("$name", product.Name), ("$qty", product.Qty), ("$version", product.NameVersion));
        cmd.ExecuteNonQuery();
    }

    private static void SaveHistory(SqliteConnection db, SqliteTransaction tx, Change change)
    {
        using var cmd = Command(db, tx, "INSERT INTO History VALUES ($seq,$id,$payload)",
            ("$seq", change.Seq), ("$id", change.Op.OpId.ToString()), ("$payload", JsonSerializer.Serialize(change)));
        cmd.ExecuteNonQuery();
    }

    public LocalView View(string branch)
    {
        lock (gate)
        {
            using var db = Open();
            return ReadView(db, null, branch);
        }
    }

    private static LocalView ReadView(SqliteConnection db, SqliteTransaction? tx, string branch)
    {
        var products = new Dictionary<string, Product>();
        using (var cmd = Command(db, tx, "SELECT * FROM BaseProducts ORDER BY Sku"))
        using (var row = cmd.ExecuteReader())
            while (row.Read())
                products.Add(row.GetString(0), new(row.GetString(0), row.GetString(1), row.GetInt64(2), row.GetInt64(3)));

        int pending = 0;
        using (var cmd = Command(db, tx, "SELECT Payload FROM LocalOps WHERE Status='Pending' ORDER BY Position"))
        using (var row = cmd.ExecuteReader())
            while (row.Read())
            {
                pending++;
                var op = JsonSerializer.Deserialize<Operation>(row.GetString(0))!;
                var product = products[op.Sku];
                products[op.Sku] = op.Kind == "RENAME"
                    ? product with { Name = op.NewName + " [chờ]" }
                    : product with { Qty = checked(product.Qty + op.Delta) };
            }
        using var count = Command(db, tx, """
            SELECT COUNT(*) FROM History
            WHERE json_extract(Payload,'$.Branch')=$branch AND json_extract(Payload,'$.Status')='Conflict'
            """, ("$branch", branch));
        return new(products.Values.ToArray(), pending, Convert.ToInt32(count.ExecuteScalar()), Cursor(db, tx).HasValue);
    }

    public bool HasPendingRename(string sku)
    {
        lock (gate)
        {
            using var db = Open();
            return HasPendingRename(db, null, sku);
        }
    }

    private static bool HasPendingRename(SqliteConnection db, SqliteTransaction? tx, string sku)
    {
        using var pending = Command(db, tx, """
            SELECT COUNT(*) FROM LocalOps WHERE Status='Pending'
            AND json_extract(Payload,'$.Kind')='RENAME' AND json_extract(Payload,'$.Sku')=$sku
            """, ("$sku", sku));
        return (long)pending.ExecuteScalar()! > 0;
    }

    public Operation? Save(string branch, string sku, string kind, long quantity = 0, string? newName = null,
        long? expectedNameVersion = null)
    {
        lock (gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction();
            var product = ReadView(db, tx, branch).Products.Single(p => p.Sku == sku);
            string? trimmedName = kind == "RENAME" ? newName?.Trim() : newName;
            long delta = kind switch
            {
                "IN" when quantity > 0 => quantity,
                "OUT" when quantity > 0 => -quantity,
                "ADJUST" when quantity >= 0 => checked(quantity - product.Qty),
                "RENAME" when !string.IsNullOrWhiteSpace(trimmedName) && trimmedName.Length <= 120 => 0,
                _ => throw new ArgumentException("Kiểm tra tên và số lượng.")
            };
            if (kind != "RENAME" && delta == 0) return null;
            if (kind == "RENAME")
            {
                if (HasPendingRename(db, tx, sku))
                    throw new InvalidOperationException("Mặt hàng có một lần đổi tên đang chờ.");
                if (string.Equals(trimmedName, product.Name, StringComparison.Ordinal))
                    return null;
            }
            var op = new Operation(Guid.NewGuid(), kind, sku, delta, trimmedName,
                kind == "RENAME" ? expectedNameVersion ?? product.NameVersion : null);
            using var insert = Command(db, tx, "INSERT INTO LocalOps(OpId,Payload,Status) VALUES($id,$payload,'Pending')",
                ("$id", op.OpId.ToString()), ("$payload", JsonSerializer.Serialize(op)));
            insert.ExecuteNonQuery();
            tx.Commit();
            Interlocked.Increment(ref revision);
            return op;
        }
    }

    public LocalEntry[] History(string branch)
    {
        lock (gate)
        {
            using var db = Open();
            var list = new List<LocalEntry>();
            using (var cmd = Command(db, null, "SELECT Payload FROM LocalOps WHERE Status='Pending' ORDER BY Position DESC"))
            using (var row = cmd.ExecuteReader())
                while (row.Read())
                    list.Add(new(JsonSerializer.Deserialize<Operation>(row.GetString(0))!, "Pending", branch, null, null));
            using (var cmd = Command(db, null, "SELECT Payload FROM History ORDER BY Seq DESC"))
            using (var row = cmd.ExecuteReader())
                while (row.Read())
                {
                    var change = JsonSerializer.Deserialize<Change>(row.GetString(0))!;
                    list.Add(new(change.Op, change.Status, change.Branch, change.Seq, change));
                }
            return list.ToArray();
        }
    }
}
