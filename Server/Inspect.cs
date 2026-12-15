using Microsoft.Data.Sqlite;

namespace Lab06.Server;

internal static class Inspect
{
    public static void Run(string path, long after)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString());
        db.Open();
        using var tx = db.BeginTransaction(deferred: true);
        Query("Mốc hiện tại", "SELECT COALESCE(MAX(Seq),0) AS Moc FROM Operations");
        Query("Tồn trên máy chủ", "SELECT Sku, Name, Qty, NameVersion FROM Products");
        Query($"Phiếu xuất A sau mốc {after}", """
            SELECT COUNT(*) AS SoPhieu, COUNT(DISTINCT OpId) AS SoId, COALESCE(SUM(-Delta),0) AS TongXuat
            FROM Operations WHERE Seq > $moc AND Branch='A' AND Kind='OUT'
              AND Sku='SKU-100' AND Status='Applied'
            """);
        Query("Xung đột", "SELECT Seq, Branch, NewName, ResultName, Reason FROM Operations WHERE Status='Conflict'");
        tx.Commit();

        void Query(string title, string sql)
        {
            using var command = db.CreateCommand();
            command.Transaction = tx;
            command.CommandText = sql;
            if (sql.Contains("$moc")) command.Parameters.AddWithValue("$moc", after);
            using var reader = command.ExecuteReader();
            Console.WriteLine(title);
            Console.WriteLine(string.Join(" | ", Enumerable.Range(0, reader.FieldCount).Select(reader.GetName)));
            while (reader.Read())
                Console.WriteLine(string.Join(" | ", Enumerable.Range(0, reader.FieldCount).Select(reader.GetValue)));
            Console.WriteLine();
        }
    }
}
