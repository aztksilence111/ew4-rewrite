using Ew4.Client;

namespace Ew4.Mods;

internal static class ContentValidation
{
    internal static void Check(ModBase baseline, Func<string, byte[]> read, IEnumerable<string> scenarios,
        HashSet<string> files, List<object>? diagnostics = null, bool startScenarios = true)
    {
        var content = baseline.Content(read, scenarios);
        foreach(var image in (content.Extensions.CommanderSkins?.Skins ?? []).SelectMany(s=>new[]{s.Image,s.Marker??s.Image}).Distinct())
        {
            try { _ = StbImageSharp.ImageResult.FromMemory(read(image),StbImageSharp.ColorComponents.RedGreenBlueAlpha); }
            catch(Exception e) when(e is not OutOfMemoryException) { throw new InvalidDataException("皮肤图片无法解码："+image,e); }
        }
        var errors = new List<string>();
        Exception? firstError = null;
        foreach (var scenario in content.Scenarios)
            try
            {
                var battle = content.Battle(scenario.Id);
                if (!content.Maps.ContainsKey(battle.MapId)) throw new InvalidDataException("剧本缺少地图");
                if (startScenarios && scenario.Mode != 3)
                {
                    var started = content.Start(scenario.Id, scenario.Mode == 2 ? battle.Factions.First(f => content.ConquestCountrySelectable(scenario.Id, f)).CountryId : null);
                    foreach (var diagnostic in started.MapDiagnostics)
                        diagnostics?.Add(new { scenario = scenario.Id, diagnostic.Code, diagnostic.Cell, diagnostic.Value });
                }
            }
            catch (Exception error) when (ModStore.Recoverable(error))
            { firstError ??= error; errors.Add(scenario.Id + ": " + error.Message); }
        if (errors.Count > 0) throw new InvalidDataException($"{errors.Count} 个剧本无法启动:\n" + string.Join('\n', errors), firstError);
        ResourceValidation.Check(read, files, content);
    }
}
