using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Lab06.ClientCore;

public record ConnectionState(bool Online, string Text, bool Authenticated = false);

public sealed class SyncWorker(Endpoint endpoint, LocalStore store) : IDisposable
{
    private readonly SemaphoreSlim wake = new(0, 1);
    private ConnectionState state = new(false, "Đang kết nối…");
    private volatile bool authenticated;
    public ConnectionState State => Volatile.Read(ref state);
    public void Notify()
    {
        if (wake.CurrentCount == 0) wake.Release();
    }

    public async Task Run(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try { await RunSession(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (ServerRejected ex)
            {
                Volatile.Write(ref state, new(false, "Cần kiểm tra: " + ex.Message));
                return;
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException
                or JsonException or SqliteException or InvalidDataException)
            {
                Volatile.Write(ref state, new(false, "Ngoại tuyến · đang thử kết nối lại", authenticated));
                if (ex is SqliteException) Volatile.Write(ref state, new(false, "Lỗi CSDL: " + ex.Message, authenticated));
                try { await Task.Delay(1000, stop); }
                catch (OperationCanceledException) { return; }
            }
            catch (Exception ex)
            {
                // Lỗi ngoài dự kiến: báo lên giao diện và thử lại, không để luồng đồng bộ dừng
                // trong khi màn hình vẫn hiện "Trực tuyến".
                Volatile.Write(ref state, new(false, "Lỗi đồng bộ, đang thử lại: " + ex.Message));
                try { await Task.Delay(1000, stop); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task RunSession(CancellationToken stop)
    {
        using var tcp = new TcpClient { NoDelay = true };
        using (var budget = Budget(stop, 1500))
            await tcp.ConnectAsync(endpoint.Host, endpoint.Port, budget.Token);
        using var wire = new Wire(tcp);
        var login = await Exchange(wire, new("LOGIN", endpoint.Branch, endpoint.Password), stop);
        var inventoryId = login.InventoryId ?? throw new InvalidDataException("Máy chủ thiếu mã CSDL.");
        var savedInventory = store.InventoryId();
        if (savedInventory is not null && savedInventory != inventoryId)
            throw new ServerRejected("Máy chủ đang dùng CSDL khác. Hãy nối lại CSDL cũ hoặc mở hồ sơ mới.");
        if (savedInventory is null)
        {
            Volatile.Write(ref state, new(false, "Đang tải kho từ máy chủ…"));
            var snapshot = await Exchange(wire, new("SNAPSHOT"), stop, 10000);
            store.Initialize(snapshot, endpoint.Password, inventoryId);
        }
        authenticated = true;
        Volatile.Write(ref state, new(false, "Đang đồng bộ…", true));
        while (!stop.IsCancellationRequested)
        {
            var (cursor, pending) = store.Prepare();
            var reply = await Exchange(wire, new("SYNC", LastSeq: cursor!.Value, Op: pending), stop);
            if (pending is not null && (reply.AckOpId != pending.OpId ||
                reply.Changes?.Any(item => item.Op.OpId == pending.OpId) != true))
                throw new InvalidDataException("Phản hồi thiếu phiếu đã xác nhận.");
            store.Apply(reply);
            Volatile.Write(ref state, new(true, "Trực tuyến", true));
            if (pending is not null && store.Prepare().Pending is not null)
                await Task.Delay(200, stop);
            else
                await wake.WaitAsync(400, stop);
        }
    }

    private static async Task<Reply> Exchange(Wire wire, Request request, CancellationToken stop, int ms = 1500)
    {
        using var budget = Budget(stop, ms);
        var reply = await wire.Exchange(request, budget.Token);
        if (reply.Error is not null)
        {
            if (reply.Permanent) throw new ServerRejected(reply.Error);
            throw new IOException(reply.Error);
        }
        return reply;
    }

    private static CancellationTokenSource Budget(CancellationToken stop, int ms)
    {
        var budget = CancellationTokenSource.CreateLinkedTokenSource(stop);
        budget.CancelAfter(ms);
        return budget;
    }

    public void Dispose() => wake.Dispose();
    private sealed class ServerRejected(string message) : Exception(message);
}
