using System.Text.Json;
using Ew4.Core;
using Ew4.Mods;

if (args.Length != 4) throw new ArgumentException("ModContentRepairCheck <base data> <frontend> <stage> <work>");
string data=Path.GetFullPath(args[0]), frontend=Path.GetFullPath(args[1]);
string stage=Path.GetFullPath(args[2]), work=Path.GetFullPath(args[3]);
string ResourcePath(string path) => path.StartsWith("frontend/",StringComparison.Ordinal)
    ? Path.Combine(frontend,path[9..]) : Path.Combine(data,path);
var files=new[]{"original","legacy","client","rewrite"}.Where(part=>Directory.Exists(Path.Combine(data,part)))
    .SelectMany(part=>Directory.EnumerateFiles(Path.Combine(data,part),"*",SearchOption.AllDirectories)
        .Where(p=>part!="legacy"||Path.GetDirectoryName(p)==Path.Combine(data,part))
        .Select(p=>Path.GetRelativePath(data,p).Replace('\\','/')))
    .Concat(["frontend/conquest-pages.json","frontend/city-names.json"]);
var raw=new ModBase(p=>File.ReadAllBytes(ResourcePath(p)),files,openRead:p=>File.OpenRead(ResourcePath(p)));
var baseline=StartupAssets.Prepare(raw,Path.Combine(work,"startup-assets")).Content;
using var document=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(stage,"mod.json")));
var old=document.RootElement;
var store=new ModStore(baseline,Path.Combine(work,"mods"),Path.Combine(work,"player"));
store.Seal(stage,old.GetProperty("id").GetString()!,old.GetProperty("name").GetString()!,
    old.GetProperty("version").GetString()!,old.GetProperty("scenarios").EnumerateArray().Select(x=>x.GetString()!).ToArray(),[]);
var verified=store.Validate(stage);
byte[] Read(string path)=>verified.Files.ContainsKey(path)?File.ReadAllBytes(Path.Combine(stage,path)):baseline.Read(path);
var content=baseline.Content(Read,verified.Scenarios);
var world=content.Start("conquest16","l16jin").Session.World;
int checks=0;
void Check(bool ok,string message){checks++;if(!ok)throw new InvalidDataException(message);}
FactionState Faction(string country)=>world.Factions.Single(f=>f.Id.EndsWith("."+country,StringComparison.Ordinal));
var russia=Faction("c15ru");
foreach(var other in world.Factions.Where(f=>f.Id!=russia.Id))
    Check(WorldDiplomacy.Relation(world,russia.Id,other.Id)=="neutral","Russia not neutral to "+other.Id);
Check(russia.AiGroupId=="l16.neutral","Russia military group");
var allies=new[]{"l16mn","l16hl","l16tv"}.Select(Faction).ToArray();
Check(allies.All(f=>f.AiGroupId=="l16.russian-allies"),"Regional Russian allies split");
Check(allies.Select(f=>f.Camp).Distinct().Count()==1&&allies[0].Camp!=russia.Camp,"Russian camp split");
using var opening=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Directory.GetParent(Directory.GetParent(stage)!.FullName)!.FullName,"opening-armies.json")));
foreach(var force in opening.RootElement.GetProperty("factions").EnumerateArray()){
    string country=force.GetProperty("country").GetString()!;
    var faction=Faction(country);
    Check(world.Units.Count(u=>u.Owner==faction.Id)==force.GetProperty("after").GetInt32(),"Opening unit count: "+country);
}
Check(world.Units.Count==opening.RootElement.GetProperty("after").GetInt32(),"Complete repaired opening count");
var result=new{verified.Version,verified.LogicRevision,Files=verified.Files.Count,Checks=checks,
    Countries=world.Factions.Count,OpeningUnits=world.Units.Count,Errors=0};
Directory.CreateDirectory(work);
File.WriteAllText(Path.Combine(Directory.GetParent(work)!.FullName,"runtime-verification.json"),JsonSerializer.Serialize(result));
Console.WriteLine(JsonSerializer.Serialize(result));
