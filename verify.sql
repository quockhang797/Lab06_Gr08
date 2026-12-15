-- Lấy mốc trước khi chạy D5 hoặc D7.
SELECT COALESCE(MAX(Seq),0) AS moc FROM Operations;

SELECT Sku, Name, Qty, NameVersion FROM Products WHERE Sku='SKU-100';

-- Trong SQLite CLI, dùng .parameter set :moc 6 với số đo thực tế.
SELECT COUNT(*) AS so_phieu, COUNT(DISTINCT OpId) AS so_id, COALESCE(SUM(-Delta),0) AS tong_xuat
FROM Operations
WHERE Seq > :moc AND Branch='A' AND Kind='OUT' AND Sku='SKU-100' AND Status='Applied';

SELECT Seq, OpId, Delta, ResultQty
FROM Operations
WHERE Seq > :moc AND Branch='A' AND Kind='OUT' AND Sku='SKU-100' AND Status='Applied'
ORDER BY Seq;

SELECT OpId, ProposedName, ServerName, BaseVersion, ServerVersion, Reason FROM Conflicts
ORDER BY CreatedUtc DESC;
