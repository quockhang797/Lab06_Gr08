using Microsoft.Data.Sqlite;

namespace Lab06.Server;

public sealed class Inventory
{
    private readonly string connectionString;
    private readonly object writeLock = new();
    public string Id { get; }

    public Inventory(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        connectionString = new SqliteConnectionStringBuilder { DataSource = path, DefaultTimeout = 2 }.ToString();
        using var db = Open();
        using var setup = Command(db, null, """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS Products(Sku TEXT PRIMARY KEY, Name TEXT NOT NULL, Qty INTEGER NOT NULL,
                NameVersion INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS Operations(Seq INTEGER PRIMARY KEY AUTOINCREMENT, OpId TEXT NOT NULL UNIQUE,
                Branch TEXT NOT NULL, Kind TEXT NOT NULL, Sku TEXT NOT NULL, Delta INTEGER NOT NULL, NewName TEXT,
                BaseNameVersion INTEGER, Status TEXT NOT NULL, ResultQty INTEGER NOT NULL, ResultName TEXT NOT NULL,
                ResultNameVersion INTEGER NOT NULL, CreatedUtc TEXT NOT NULL, Reason TEXT);
            CREATE TABLE IF NOT EXISTS Conflicts(OpId TEXT PRIMARY KEY, Sku TEXT NOT NULL, Branch TEXT NOT NULL,
                ProposedName TEXT NOT NULL, ServerName TEXT NOT NULL, BaseVersion INTEGER NOT NULL,
                ServerVersion INTEGER NOT NULL, Reason TEXT NOT NULL, CreatedUtc TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS Identity(Id INTEGER PRIMARY KEY CHECK(Id=1), Value TEXT NOT NULL);
            INSERT OR IGNORE INTO Identity VALUES(1,lower(hex(randomblob(16))));
            INSERT OR IGNORE INTO Products VALUES ('SKU-100', 'Bút bi', 50, 0);
            """);
        setup.ExecuteNonQuery();
        using var identity = Command(db, null, "SELECT Value FROM Identity WHERE Id=1");
        Id = (string)identity.ExecuteScalar()!;
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(connectionString);
        db.Open();
        return db;
    }

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string sql,
        params (string Name, object? Value)[] parameters)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    public Reply Snapshot(Request request)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var command = Command(db, tx, "SELECT Sku, Name, Qty, NameVersion FROM Products ORDER BY Sku");
        var products = new List<Product>();
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                products.Add(new(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3)));
        var history = ReadChanges(db, tx, 0);
        tx.Commit();
        return new(request.RequestId, LastSeq: history.LastOrDefault()?.Seq ?? 0,
            Products: products.ToArray(), Changes: history);
    }

    public Reply Sync(string branch, Request request)
    {
        if (request.Op is not null)
        {
            lock (writeLock)
            {
                using var writeDb = Open();
                using var writeTx = writeDb.BeginTransaction();
                CheckCursor(writeDb, writeTx, request.LastSeq);
                Apply(writeDb, writeTx, branch, request.Op);
                writeTx.Commit();
            }
        }

        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        CheckCursor(db, tx, request.LastSeq);
        var changes = ReadChanges(db, tx, request.LastSeq);
        tx.Commit();
        return new(request.RequestId, LastSeq: changes.LastOrDefault()?.Seq ?? request.LastSeq,
            Changes: changes, AckOpId: request.Op?.OpId);
    }

    private static void CheckCursor(SqliteConnection db, SqliteTransaction tx, long cursor)
    {
        using var cmd = Command(db, tx, "SELECT COALESCE(MAX(Seq),0) FROM Operations");
        if (cursor < 0 || cursor > (long)cmd.ExecuteScalar()!)
            throw new ArgumentException("Mốc đồng bộ không khớp với CSDL máy chủ.");
    }

    private static Change[] ReadChanges(SqliteConnection db, SqliteTransaction tx, long cursor)
    {
        using var cmd = Command(db, tx, "SELECT * FROM Operations WHERE Seq > $seq ORDER BY Seq", ("$seq", cursor));
        using var reader = cmd.ExecuteReader();
        var changes = new List<Change>();
        while (reader.Read())
        {
            var op = ReadOperation(reader);
            changes.Add(new(reader.GetInt64(0), reader.GetString(2), op, reader.GetString(8),
                new(op.Sku, reader.GetString(10), reader.GetInt64(9), reader.GetInt64(11)),
                reader.GetString(12), reader.IsDBNull(13) ? null : reader.GetString(13)));
        }
        return changes.ToArray();
    }

    private static Operation ReadOperation(SqliteDataReader row) =>
        new(Guid.Parse(row.GetString(1)), row.GetString(3), row.GetString(4), row.GetInt64(5),
            row.IsDBNull(6) ? null : row.GetString(6), row.IsDBNull(7) ? null : row.GetInt64(7));

    private static void Apply(SqliteConnection db, SqliteTransaction tx, string branch, Operation op)
    {
        using (var lookup = Command(db, tx, "SELECT * FROM Operations WHERE OpId=$id", ("$id", op.OpId.ToString())))
        using (var row = lookup.ExecuteReader())
            if (row.Read())
            {
                if (row.GetString(2) != branch || ReadOperation(row) != op)
                    throw new ArgumentException("Mã phiếu đã được dùng với nội dung khác.");
                return;
            }

        bool valid = op.Kind switch
        {
            "IN" => op.Delta > 0,
            "OUT" => op.Delta < 0,
            "ADJUST" => op.Delta != 0,
            "RENAME" => op.Delta == 0 && op.BaseNameVersion is >= 0 &&
                        !string.IsNullOrWhiteSpace(op.NewName) && op.NewName.Length <= 120,
            _ => false
        };
        if (!valid || op.OpId == Guid.Empty || string.IsNullOrEmpty(op.Sku) ||
            (op.Kind != "RENAME" && (op.NewName is not null || op.BaseNameVersion is not null)))
            throw new ArgumentException("Nội dung phiếu không hợp lệ.");

        Product product;
        using (var select = Command(db, tx, "SELECT Name, Qty, NameVersion FROM Products WHERE Sku=$sku", ("$sku", op.Sku)))
        using (var row = select.ExecuteReader())
        {
            if (!row.Read()) throw new ArgumentException("Mã hàng không tồn tại.");
            product = new(op.Sku, row.GetString(0), row.GetInt64(1), row.GetInt64(2));
        }

        string? reason = null;
        if (op.Kind != "RENAME")
            product = product with { Qty = checked(product.Qty + op.Delta) };
        else if (op.NewName != product.Name)
        {
            if (op.BaseNameVersion == product.NameVersion)
                product = product with { Name = op.NewName!, NameVersion = product.NameVersion + 1 };
            else
                reason = "Tên đã được thay đổi ở chi nhánh khác. Giữ tên đã lưu trên máy chủ.";
        }

        var id = op.OpId.ToString();
        var utc = DateTime.UtcNow.ToString("O");
        using var save = Command(db, tx, """
            UPDATE Products SET Name=$name, Qty=$qty, NameVersion=$version WHERE Sku=$sku;
            INSERT INTO Operations(OpId, Branch, Kind, Sku, Delta, NewName, BaseNameVersion,
                Status, ResultQty, ResultName, ResultNameVersion, CreatedUtc, Reason)
            VALUES ($id,$branch,$kind,$sku,$delta,$new,$base,$status,$qty,$name,$version,$utc,$reason);
            """, ("$name", product.Name), ("$qty", product.Qty), ("$version", product.NameVersion),
            ("$sku", op.Sku), ("$id", id), ("$branch", branch), ("$kind", op.Kind), ("$delta", op.Delta),
            ("$new", op.NewName), ("$base", op.BaseNameVersion), ("$utc", utc), ("$reason", reason),
            ("$status", reason is null ? "Applied" : "Conflict"));
        save.ExecuteNonQuery();

        if (reason is null) return;
        using var conflict = Command(db, tx, """
            INSERT INTO Conflicts VALUES ($id,$sku,$branch,$new,$name,$base,$version,$reason,$utc)
            """, ("$id", id), ("$sku", op.Sku), ("$branch", branch), ("$new", op.NewName), ("$name", product.Name),
            ("$base", op.BaseNameVersion), ("$version", product.NameVersion), ("$reason", reason), ("$utc", utc));
        conflict.ExecuteNonQuery();
    }
}

