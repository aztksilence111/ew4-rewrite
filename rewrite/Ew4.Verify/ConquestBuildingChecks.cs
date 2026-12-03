using System.Text.Json;
using Ew4.Client;
using Ew4.Core;
using Ew4.Persistence;

internal static class ConquestBuildingChecks
{
    internal static object Run(string root, string output)
    {
        byte[] Read(string path) => File.ReadAllBytes(Path.Combine(root, "rewrite/data", path.StartsWith("data/") ? "legacy/" + path[5..] : path));
        var content = new ClientContent(Read, Directory.EnumerateFiles(Path.Combine(root,"rewrite/data/original"),"*.btl"));
        int checks = 0;
        void Check(bool ok, string label){if(!ok)throw new InvalidOperationException(label); checks++;}
        var reports = new List<object>();
        foreach(var scenario in content.Scenarios.Where(s=>s.Mode==2 && content.Battle(s.Id).Factions.Any(f=>f.CountryId=="rus")))
        {
            var start=content.Start(scenario.Id,"rus"); var world=start.Session.World;string player=start.Session.PlayerFaction;
            var buildings=world.Cells.Select((cell,index)=>(cell,index)).Where(p=>p.cell.Owner==player && p.cell.BuildingKind!=null).ToArray();
            foreach(var site in buildings)
            {
                var empty=world with { Units=world.Units.Where(u=>u.Cell!=site.index).ToArray(),
                    Factions=world.Factions.Select(f=>f.Id==player?f with {Resources=new(2157,1052,2000)}:f).ToArray() };
                var offers=start.Rules.Recruitment[player].Values.Where(o=>WorldActions.CanRecruit(empty,site.index,o)).ToArray();
                if(site.cell.BuildingKind=="city" && site.cell.BuildingLevel==7)
                {
                    Check(offers.Length>0,scenario.Id+": empty level-seven capital recruits");
                    var before=empty.Factions.Single(f=>f.Id==player).Resources;
                    var change=WorldActions.Recruit(empty,empty.Revision,site.index,"building-check.unit",offers[0],content.Extensions.Bus);
                    Check(change.State.Units.Any(u=>u.Id=="building-check.unit" && u.Cell==site.index),"capital recruitment commits");
                    Check(change.State.Factions.Single(f=>f.Id==player).Resources.Money<before.Money,"capital recruitment spends resources");
                }
                bool hasStep=start.Rules.Upgrades.Steps.Any(s=>s.Kind==site.cell.BuildingKind && s.FromLevel==site.cell.BuildingLevel);
                Check(WorldImprovements.CanUpgradeBuilding(empty,site.index,start.Rules.Upgrades)==hasStep,"upgrade availability matches configured level");
                if(hasStep)
                {
                    var result=WorldImprovements.UpgradeBuilding(empty,empty.Revision,site.index,start.Rules.Upgrades).State;
                    Check(result.Cells[site.index].BuildingLevel==site.cell.BuildingLevel+1,"upgrade commits one level");
                    Check(result.Cells[site.index].BuildingUpgradesThisTurn==1,"upgrade records turn limit");
                }
            }
            // Old-format snapshots, without the new base-template metadata, must
            // expose the same building actions after public load and selection.
            var clear=world with {Units=world.Units.Where(u=>!buildings.Any(p=>p.index==u.Cell)).ToArray(),
                Factions=world.Factions.Select(f=>f.Id==player?f with {Resources=new(2157,1052,2000)}:f).ToArray()};
            var session=start.Session with {World=clear}; session.Validate();
            string folder=Path.Combine(output,scenario.Id);Directory.CreateDirectory(folder);
            var slot=new ClientSlot(scenario.Id,"rus",SessionSave.Encode(session),SaveIdentity:"builtin");
            File.WriteAllBytes(Path.Combine(folder,"session.json"),JsonSerializer.SerializeToUtf8Bytes(slot,ClientGame.Json));
            File.WriteAllBytes(Path.Combine(folder,"account.json"),JsonSerializer.SerializeToUtf8Bytes(session.Account,ClientGame.Json));
            var host=new ClientGame(content,folder,saveIdentity:"builtin");
            JsonElement Call(string route,object body){using var d=JsonDocument.Parse(host.Dispatch("/api/"+route,JsonSerializer.Serialize(body)));Check(d.RootElement.GetProperty("ok").GetBoolean(),route+" succeeds");return d.RootElement.GetProperty("data").Clone();}
            var loaded=Call("load",new{});
            long revision=loaded.GetProperty("revision").GetInt64();
            foreach(var site in buildings)
            {
                var selection=Call("action",new {op="select",cell=site.index,revision});
                bool hasStep=start.Rules.Upgrades.Steps.Any(s=>s.Kind==site.cell.BuildingKind && s.FromLevel==site.cell.BuildingLevel);
                Check(selection.GetProperty("actionQuotes").GetProperty("upgrade").ValueKind!=JsonValueKind.Null==hasStep,"old save keeps upgrade quote");
                if(site.cell.BuildingKind=="city" && site.cell.BuildingLevel==7)
                    Check(selection.GetProperty("offers").GetArrayLength()>0,"old save keeps level-seven recruitment");
            }
            reports.Add(new {scenario=scenario.Id,buildings=buildings.Length,capitals=buildings.Count(p=>p.cell.BuildingKind=="city" && p.cell.BuildingLevel==7)});
        }
        return new {checks,errors=0,scenarios=reports};
    }
}
