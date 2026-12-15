using System.Net;
using System.Text;
using System.Text.Json;
using Lab06.Server;

Console.OutputEncoding = Encoding.UTF8;
if (args is ["--inspect", var inspectPath, var since])
{
    Inspect.Run(inspectPath, long.Parse(since));
    return;
}
const string Usage = "Server [file-db] [cổng] [accounts.json] [IPv4-bind] / Server --inspect <file-db> <mốc>";
if (args.Contains("--help")) { Console.WriteLine(Usage); return; }
var path = args.ElementAtOrDefault(0) ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lab06_DeA", "server.db");
int port = args.Length > 1 ? int.Parse(args[1]) : 5050;
var accounts = args.Length > 2
    ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(args[2]))!
    : new Dictionary<string, string> { ["A"] = "lab-a", ["B"] = "lab-b", ["C"] = "lab-c" };
var address = args.Length > 3 ? IPAddress.Parse(args[3]) : IPAddress.Any;
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
using var host = new TcpHost(new Inventory(path), accounts, address, port);
host.Start();
Console.WriteLine($"Kho hàng đang nghe {address}:{host.Port}\nCSDL: {Path.GetFullPath(path)}");
try { await host.Run(stop.Token); }
catch (OperationCanceledException) when (stop.IsCancellationRequested) { }

