using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Lab06;

public record Product(string Sku, string Name, long Qty, long NameVersion);
public record Operation(Guid OpId, string Kind, string Sku, long Delta = 0,
    string? NewName = null, long? BaseNameVersion = null);
public record Change(long Seq, string Branch, Operation Op, string Status,
    Product Result, string CreatedUtc, string? Reason = null);
public record Request(string Type, string? Branch = null, string? Password = null,
    long LastSeq = 0, Operation? Op = null)
{
    public Guid RequestId { get; init; } = Guid.NewGuid();
}
public record Reply(Guid RequestId, string? Error = null, bool Permanent = false,
    long LastSeq = 0, Product[]? Products = null, Change[]? Changes = null,
    Guid? AckOpId = null, string? InventoryId = null);
public record Endpoint(string Host, int Port, string Branch, string Password);

public sealed class Wire(TcpClient client) : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private readonly NetworkStream stream = client.GetStream();
    private readonly byte[] buffer = new byte[4096];
    private int start, end;

    public async Task<T> Read<T>(CancellationToken stop, int maxBytes)
    {
        using var message = new MemoryStream();
        while (true)
        {
            if (start == end)
            {
                end = await stream.ReadAsync(buffer, stop);
                start = 0;
                if (end == 0) throw new EndOfStreamException();
            }
            int newline = Array.IndexOf(buffer, (byte)10, start, end - start);
            int length = (newline < 0 ? end : newline) - start;
            if (message.Length + length > maxBytes) throw new InvalidDataException("Bản tin quá lớn.");
            message.Write(buffer, start, length);
            start += length;
            if (newline < 0) continue;
            start++;
            return JsonSerializer.Deserialize<T>(Utf8.GetString(message.ToArray()), Json)
                ?? throw new InvalidDataException("Bản tin trống.");
        }
    }

    public Task Write<T>(T data, CancellationToken stop) =>
        stream.WriteAsync(Utf8.GetBytes(JsonSerializer.Serialize(data, Json) + "\n"), stop).AsTask();

    public async Task<Reply> Exchange(Request request, CancellationToken stop)
    {
        await Write(request, stop);
        var reply = await Read<Reply>(stop, 32 * 1024 * 1024);
        if (reply.RequestId != request.RequestId) throw new InvalidDataException("Sai ID phản hồi.");
        return reply;
    }

    public void Dispose() => client.Dispose();
}

