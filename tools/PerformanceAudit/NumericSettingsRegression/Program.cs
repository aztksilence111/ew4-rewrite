using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Ew4.Legacy;

byte[] input = File.ReadAllBytes(args[0]);
var rows = JsonSerializer.Deserialize<EquipmentSetting[]>(input, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
var isDefault = typeof(EquipmentSettings).GetMethod("IsDefault", BindingFlags.Static | BindingFlags.NonPublic)!
    .CreateDelegate<Func<byte[], bool>>();
var samples = new List<object>();
void Check(bool value, string label) { if (!value) throw new Exception(label); }
void Measure(string stage, Action action, int count)
{
    long bytes = GC.GetAllocatedBytesForCurrentThread(); var timer = Stopwatch.StartNew();
    for (int i = 0; i < count; i++) action();
    timer.Stop(); bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
    samples.Add(new { stage, count, ms = timer.Elapsed.TotalMilliseconds, allocatedBytes = bytes });
}
Measure("first-default-check", () => Check(isDefault(input), "Default table rejected"), 1);
Measure("repeated-default-check", () => Check(isDefault(input), "Default table changed"), 50);
Measure("repeated-construction", () => Check(new EquipmentSettings(rows).Changed.Count == 0, "Defaults became overrides"), 50);
var row = rows.First(r => r.LegacyIds.Length > 1);
Array.Reverse(row.LegacyIds);
Check(new EquipmentSettings(rows).Changed.Count == 0, "Alias ordering changed default detection");
int previous = row.LegacyIds[0]; row.LegacyIds[0] = 10000000;
Check(new EquipmentSettings(rows).Changed.ContainsKey(10000000), "Mutated alias array reused an old signature");
row.LegacyIds[0] = previous;
int index = Array.IndexOf(rows, row);
rows[index] = row with { Description = "modified after default comparison" };
Check(new EquipmentSettings(rows).Find(row.Id)?.Description == "modified after default comparison", "Mutable input was cached");
rows[index] = row;
Check(Enumerable.Range(0, 8).AsParallel().All(_ => new EquipmentSettings(rows).Changed.Count == 0), "Concurrent default comparisons differ");
File.WriteAllText(args[1], JsonSerializer.Serialize(new { errors = 0, checks = 5, rows = rows.Length,
    inputSha256 = Convert.ToHexStringLower(SHA256.HashData(input)), samples, desktopOnly = true }));
Console.WriteLine(JsonSerializer.Serialize(new { errors = 0, rows = rows.Length, checks = 5 }));
