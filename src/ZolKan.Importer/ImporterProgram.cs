using System.Net;
using Npgsql;
using ZolKan.Importer;

Console.OutputEncoding = System.Text.Encoding.UTF8;
var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Db")
    ?? throw new InvalidOperationException("Set ConnectionStrings__Db. The README has the local value.");

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

HttpClient NewClient() => new(new SocketsHttpHandler { CookieContainer = new CookieContainer() }) { Timeout = TimeSpan.FromMinutes(2) };

IPriceSource[] sources =
[
    new ShufersalSource(NewClient()),
    new CerberusSource(NewClient(), "7290803800003", "יוחננוף", "yohananof"), // its only club is for employees
    new CerberusSource(NewClient(), "7290873255550", "טיב טעם", "TivTaam", new("1", "מועדון טיב טעם")),
    new LaibSource(NewClient(), "7290696200003", "ויקטורי", new("2", "כרטיס אשראי ויקטורי")),
];

await using var db = NpgsqlDataSource.Create(connectionString);
if (args is ["photos"])
{
    var http = NewClient();
    http.DefaultRequestHeaders.UserAgent.ParseAdd("supermarket-basket-photos/1.0");
    await new PhotoImporter(db, Console.WriteLine).RunAsync(http, stop.Token);
    return 0;
}
var failures = await new PriceImporter(db, Console.WriteLine).RunAsync(sources, City.BatYam, stop.Token);
return failures == 0 ? 0 : 1; // a non-zero exit is what makes a scheduled job show up as failed
