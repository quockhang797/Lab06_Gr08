using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Lab06.Server;

public sealed class TcpHost(Inventory inventory, IReadOnlyDictionary<string, string> accounts, IPAddress address, int port)
    : IDisposable
{
    private readonly TcpListener listener = new(address, port);
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    public void Start() => listener.Start();
    public void Dispose() => listener.Stop();

    public async Task Run(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(stop); }
            catch (SocketException ex)
            {
                // Máy khách mất mạng ngay lúc đang kết nối có thể làm Accept báo lỗi.
                // Chỉ bỏ qua kết nối đó và nghe tiếp, không để cả máy chủ dừng.
                Console.Error.WriteLine("Bỏ qua kết nối lỗi: " + ex.Message);
                await Task.Delay(100, stop);
                continue;
            }
            _ = Task.Run(() => Handle(client, stop));
        }
    }

    private async Task Handle(TcpClient client, CancellationToken stop)
    {
        try
        {
            client.NoDelay = true;
            using var wire = new Wire(client);
            string? branch = null;
            while (!stop.IsCancellationRequested)
            {
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(stop);
                budget.CancelAfter(TimeSpan.FromSeconds(15));
                var request = await wire.Read<Request>(budget.Token, 16 * 1024);
                Reply reply;
                try
                {
                    switch (request.Type)
                    {
                        case "LOGIN" when branch is null:
                            if (request.Branch is null || !accounts.TryGetValue(request.Branch, out var password)
                                || password != request.Password)
                                throw new ArgumentException("Sai chi nhánh hoặc mật khẩu.");
                            branch = request.Branch;
                            reply = new(request.RequestId, InventoryId: inventory.Id);
                            break;
                        case "SNAPSHOT" when branch is not null:
                            reply = inventory.Snapshot(request);
                            break;
                        case "SYNC" when branch is not null:
                            reply = inventory.Sync(branch, request);
                            break;
                        default:
                            throw new ArgumentException("Yêu cầu không hợp lệ cho phiên này.");
                    }
                }
                catch (Exception ex) when (ex is ArgumentException or OverflowException)
                {
                    reply = new(request.RequestId, ex.Message, Permanent: true);
                }
                catch (SqliteException ex)
                {
                    Console.Error.WriteLine(ex.Message);
                    reply = new(request.RequestId, "CSDL đang bận hoặc gặp lỗi. Sẽ thử lại.");
                }
                await wire.Write(reply, budget.Token);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException
            or JsonException or DecoderFallbackException or InvalidDataException)
        {
            // Kết thúc phiên. Bản ghi đã commit vẫn có thể được gửi lại theo OpId.
        }
        catch (Exception ex)
        {
            // Lỗi ngoài dự kiến: ghi ra màn hình máy chủ để dễ tìm nguyên nhân, máy khách sẽ tự nối lại.
            Console.Error.WriteLine("Phiên lỗi ngoài dự kiến: " + ex);
        }
        finally { client.Dispose(); }
    }
}


