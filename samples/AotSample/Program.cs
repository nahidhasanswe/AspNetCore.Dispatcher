using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AspNetCore.Dispatcher;
using AotSample;
using Microsoft.Extensions.DependencyInjection;

// A Native AOT smoke test for AspNet.Core.Dispatcher. Every check prints PASS or FAIL; the exit code is
// the number of failures, so CI can run the published binary and trust the result.

var services = new ServiceCollection()
    .AddDispatcherCore(configuration =>
    {
        configuration.AddTracingBehavior();
        configuration.AddLoggingBehavior();
        configuration.AddValidationBehavior();
        configuration.AutoRegisterRequestProcessors = true;
    })
    .AddAotSampleDispatcherHandlers()
    .BuildServiceProvider();

var sender = services.GetRequiredService<ISender>();
var publisher = services.GetRequiredService<IPublisher>();
var failures = 0;

async Task Check(string name, Func<Task<bool>> run)
{
    try
    {
        var ok = await run();
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) failures++;
    }
    catch (Exception exception)
    {
        Console.WriteLine($"FAIL {name}: {exception.GetType().Name}: {exception.Message}");
        failures++;
    }
}

string[] Drain() { lock (Trace.Entries) { var copy = Trace.Entries.ToArray(); Trace.Entries.Clear(); return copy; } }

await Check("request with a reference response", async () => await sender.Send(new Greet("aot")) == "hello aot");
await Check("request with a value-type response", async () => await sender.Send(new Sum(2, 3)) == 5);
await Check("void request", async () => { Drain(); await sender.Send(new Store("x")); return Drain().SequenceEqual(new[] { "stored:x" }); });
await Check("validation fails into a Result", async () => { var r = await sender.Send(new PlaceOrder(0)); return !r.IsSuccess && r.Error!.ValidationFailures.Single().PropertyName == "Quantity"; });
await Check("validation passes", async () => (await sender.Send(new PlaceOrder(2))).Value == "placed 2");
await Check("exception handler recovers", async () => { Drain(); var v = await sender.Send(new Divide(1, 0)); return v == -1 && Drain().Contains("recovered"); });
await Check("exception action observes", async () =>
{
    Drain();
    try { await sender.Send(new Explode()); return false; }
    catch (InvalidOperationException) { return Drain().Contains("action"); }
});
await Check("pre and post processors", async () => { Drain(); var v = await sender.Send(new Audited(4)); return v == 8 && Drain().SequenceEqual(new[] { "pre", "post:8" }); });
await Check("notification reaches closed and open generic handlers", async () =>
{
    Drain();
    await publisher.Publish(new Sold("book"));
    var entries = Drain();
    return entries.Contains("sold:book") && entries.Contains("audit:Sold");
});
await Check("notification with no handler is a no-op", async () => { await publisher.Publish(new Nobody()); return true; });
await Check("stream", async () =>
{
    var items = new List<int>();
    await foreach (var item in sender.CreateStream(new Numbers(3))) items.Add(item);
    return items.SequenceEqual(new[] { 1, 2, 3 });
});

Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
return failures;
