// Headless test: run tools/fake_radio.py first, then this.
using Elenchus;

Temperature.Fahrenheit = args.Contains("F");
var findings = new Findings();
var session = await Session.ConnectAsync("127.0.0.1", 14992, Path.Combine(Path.GetTempPath(), "elenchus-test"), findings);
await Task.Delay(6000);
foreach (var m in session.Monitor.Meters().Select(Temperature.Show)) Console.WriteLine($"{m.Name} {m.Value:0.00} min {m.Min:0.00} max {m.Max:0.00} {m.Unit}");
foreach (var e in session.Monitor.EventsAfter(0)) Console.WriteLine($"[{e.Severity}] {e.Text}");
var history = session.Monitor.History();
Console.WriteLine($"history: {history.Count} points, {history.Count(p => p.Tx)} in transmit, last {history.LastOrDefault()}");
await session.DisposeAsync();
var added = KnownCodes.Load().Additions;
Console.WriteLine(Report.Title(findings.Items(), added));
Console.WriteLine(Report.Body(AppInfo.Version, findings.Radios(), findings.Items(), added));
