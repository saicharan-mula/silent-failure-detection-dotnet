using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry;
using OpenTelemetry.Trace;

Directory.CreateDirectory("out");
using var source = new ActivitySource("Checkout.Experiment");
using var traces = Sdk.CreateTracerProviderBuilder().AddSource("Checkout.Experiment")
    .SetSampler(new AlwaysOnSampler()).AddProcessor(new Audit()).Build();
using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
await using var app = builder.Build();
var root = Directory.CreateTempSubdirectory("checkout-");
Ledger Db(string name) => new(Path.Combine(root.FullName, name + ".db"));
string[] stores = ["intent", "orders", "payments", "stock"];
foreach (var name in stores)
{
    using var db = Db(name);
    db.Database.EnsureCreated();
    if (name == "intent") continue;
    app.MapPost("/" + name, (Entry entry) => {
        using var ledger = Db(name);
        ledger.Add(entry);
        ledger.SaveChanges();
        return Results.Ok();
    });
}

async Task Post(string path, Entry row)
{
    using var response = await http.PostAsJsonAsync(path, row);
    response.EnsureSuccessStatusCode();
}

app.MapPost("/checkout", async (Command c) => {
    using var span = source.StartActivity("checkout");
    span?.SetTag("case.id", c.Id);
    if (c.Mode == "unavailable")
    {
        span?.SetStatus(ActivityStatusCode.Error);
        return Results.StatusCode(503);
    }
    using (var db = Db("intent"))
    {
        db.Add(new Entry(c.Id, c.Quote, 0));
        db.SaveChanges();
    }
    int charged = c.Mode is "drift" or "badQuote" ? c.List : c.Quote;
    if (c.Mode != "noPayment")
        await Post("payments", new(c.Id, charged, 0));
    if (c.Mode != "noOrder")
        await Post("orders", new(c.Id, charged, c.Mode switch {
            "lag3" => 3, "lag9" => 9, _ => 0 }));
    await Post("stock", new(c.Id, 1, 0));
    if (c.Mode == "replay") await Post("stock", new(c.Id, 1, 0));
    return Results.Ok(new { c.Id, state = "received" });
});

app.Urls.Add("http://127.0.0.1:0");
await app.StartAsync();
http.BaseAddress = new Uri(app.Urls.Single());
var cases = new List<(Command c, int status)>();
string[] modes = ["clean","lag3","lag9","noOrder","noPayment","replay","drift","badQuote"];
for (int i = 0; i < 100; i++)
foreach (string mode in modes)
{
    int list = 1000 + 10 * i;
    int quote = mode == "badQuote" ? list : list - list / 10;
    var c = new Command(cases.Count + 1, mode, list, quote);
    using var response = await http.PostAsJsonAsync("checkout", c);
    cases.Add((c, (int)response.StatusCode));
}
using var probe = await http.PostAsJsonAsync("checkout", new Command(0,"unavailable",0,0));
await app.StopAsync();
Console.WriteLine($"Probe {probe.StatusCode}, spans {Audit.Count}, errors {Audit.Errors.Count}, successful {cases.Count(x => x.status==200)}");
if ((int)probe.StatusCode != 503 || Audit.Errors.Count != 1 || !Audit.Errors.Contains(0)
    || Audit.Count != 801 || cases.Any(x => x.status != 200))
    throw new Exception("HTTP or span control failed");
Console.WriteLine("PASS: 800 HTTP 200, 800 non-error spans; separate 503 and error span observed");
ILookup<int, Entry> Read(string name)
{
    using var db = Db(name);
    return db.Entries.AsNoTracking().ToList().ToLookup(e => e.Checkout);
}
var intent = Read("intent");
var orders = Read("orders");
var payments = Read("payments");
var stock = Read("stock");
if (intent.Count != 800) throw new Exception("Incomplete intent ledger");
using var raw = File.CreateText("out/cases.csv");
raw.WriteLine("id,mode,list,quote,http,spanError,order,visibleAt,payment,units");
foreach (var (c, status) in cases)
{
    var o = orders[c.Id].SingleOrDefault();
    raw.WriteLine($"{c.Id},{c.Mode},{c.List},{intent[c.Id].Single().Value},{status},{Audit.Errors.Contains(c.Id)},{o?.Value},{o?.Visible},{payments[c.Id].SingleOrDefault()?.Value},{stock[c.Id].Sum(e=>e.Value)}");
}
using var summary = File.CreateText("out/results.csv");
summary.WriteLine("age,rule,tp,fp,fn,tn");
foreach (int age in new[] {0,3,5,9,10})
foreach (string rule in new[] {"http","agreement","quote","policy"})
{
    int tp=0, fp=0, fn=0, tn=0;
    foreach (var (c, status) in cases)
    {
        var o = orders[c.Id].Where(e => e.Visible <= age).ToArray();
        var p = payments[c.Id].ToArray();
        int units = stock[c.Id].Sum(e => e.Value);
        int quote = intent[c.Id].Single().Value;
        bool alarm = rule == "http" ? status >= 400 :
            Checks.Violates(rule, o, p, units, quote, c.List);
        bool fault = c.Mode is "noOrder" or "noPayment" or "replay" or "drift" or "badQuote";
        if (fault && alarm) tp++;
        else if (alarm) fp++;
        else if (fault) fn++;
        else tn++;
    }
    string line = $"{age},{rule},{tp},{fp},{fn},{tn}";
    Console.WriteLine(line);
    summary.WriteLine(line);
}
root.Delete(true);

record Command(int Id, string Mode, int List, int Quote);
record Entry(int Checkout, int Value, int Visible)
{
    public int Id { get; set; }
}
class Ledger(string path) : DbContext
{
    public DbSet<Entry> Entries => Set<Entry>();
    protected override void OnConfiguring(DbContextOptionsBuilder options)
        => options.UseSqlite($"Data Source={path};Pooling=False");
}
class Audit : BaseProcessor<Activity>
{
    public static int Count;
    public static readonly HashSet<int> Errors = new();
    public override void OnEnd(Activity span)
    {
        Interlocked.Increment(ref Count);
        if (span.Status == ActivityStatusCode.Error)
            lock (Errors) Errors.Add((int)span.GetTagItem("case.id")!);
    }
}
