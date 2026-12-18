using System.Text.Json;
using Ew4.Client;
using Ew4.Core;
using Ew4.Persistence;

internal static class GeneralImplementationChecks
{
    internal static int Run(string root,string candidate)
    {
        int checks=0;
        void Check(bool value,string message) { checks++; if(!value) throw new Exception("General implementation: "+message); }
        byte[] Read(string path) => File.ReadAllBytes(Path.Combine(File.Exists(Path.Combine(candidate,path))?candidate:Path.Combine(root,"rewrite/data"),path));
        var scenarios=Directory.EnumerateFiles(Path.Combine(root,"rewrite/data/original"),"*.btl").Concat(Directory.EnumerateFiles(Path.Combine(candidate,"original"),"*.btl")).Select(Path.GetFileName).Distinct().Select(p=>p!).ToArray();
        var content=new ClientContent(path=>Read(path.StartsWith("data/",StringComparison.Ordinal)?"legacy/"+path[5..]:path),scenarios);
        using var design=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"颓垣饿鸠/source/skills/roster-design-20261104.json")));
        using var compiled=JsonDocument.Parse(Read("rewrite/general-implementation.json"));
        var rows=compiled.RootElement.GetProperty("commanders").EnumerateArray().ToDictionary(p=>p.GetProperty("person").GetString()!);
        var budgets=new Dictionary<int,int>();
        foreach(var p in design.RootElement.GetProperty("people").EnumerateArray())
        {
            string name=p.GetProperty("name").GetString()!, person=p.GetProperty("person_key").GetString()!;
            int id=rows[person].GetProperty("id").GetInt32(), tier=p.GetProperty("tier").GetInt32(), count=p.GetProperty("skill_slots").GetInt32();
            var commander=content.Catalogs.Runtime.Commanders[id].Definition;
            var common=p.GetProperty("common_skill_ids").GetString()!.Split('/',StringSplitOptions.RemoveEmptyEntries);
            var original=p.GetProperty("original_skill_ids").GetString()!.Split('/',StringSplitOptions.RemoveEmptyEntries);
            var equipped=commander.SkillSlots.OrderBy(s=>s.Order).Select(s=>s.Id).ToArray();
            Check(equipped.Length==count && equipped.Distinct().Count()==count,name+" slot count");
            Check(common.Length==(tier==3?4:tier==2?3:count) && (tier==3?count is >=4 and <=7:tier==2?count is 3 or 4:count is 1 or 2),name+" tier budget");
            Check(equipped.Count(s=>s.StartsWith("tyej.skill."))==original.Length,name+" exclusive budget");
            Check(id==1112 || equipped.SequenceEqual(common.Concat(original)),name+" exact reviewed loadout");
            foreach(var (field,ability) in new[]{("infantry","infantry"),("cavalry_armor","cavalry"),("artillery","artillery"),("naval","naval"),("fort","fort"),("aviation","tyej.aviation")})
                Check(commander.Stars.GetValueOrDefault(ability)==p.GetProperty(field).GetInt32(),name+" "+ability+" stars");
            Check(content.Catalogs.Runtime.Commanders[id].Training==p.GetProperty("training").GetInt32(),name+" training stars");
            Check(commander.Movement==p.GetProperty("movement").GetInt32(),name+" movement stars");
            Check(content.Catalogs.Accounts.CommanderCommerce[id]==p.GetProperty("commerce").GetInt32(),name+" commerce stars");
            budgets[tier]=budgets.GetValueOrDefault(tier)+1;
            foreach(var sid in equipped.Where(s=>!s.StartsWith("ew4.skill.")))
                Check(content.Extensions.Bus.Skills.TryGetValue(sid,out var skill) && (skill.Order!=null || skill.Maneuver!=null || skill.RecoveryNetwork!=null || skill.TerritoryAura!=null || skill.Effects.Count>0 || skill.NativeSkills.Length>0),name+" executable "+sid);
        }
        Check(budgets.GetValueOrDefault(1)==54 && budgets.GetValueOrDefault(2)==224 && budgets.GetValueOrDefault(3)==78,"complete tier population");
        foreach(var skill in content.Extensions.Bus.Skills.Values.Where(s=>s.Order!=null)) CommandOrders.Validate(skill,3);
        var definitions=JsonSerializer.Deserialize<ExtensionSkill[]>(Read("rewrite/definitions/general-skills.json"),Ew4.Legacy.ExtensionLoader.Json)!;
        Check(definitions.Length==257 && definitions.All(s=>content.Extensions.Bus.Skills.ContainsKey(s.Id)),"all 257 new definitions imported alongside the three existing Mao skills");
        checks+=CommandOrderAdvancedChecks.Run(content.Extensions.Bus);
        checks+=CommandOrderStaffChecks.Run(content.Extensions.Bus);
        using var staff=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"颓垣饿鸠/source/skills/staff-runtime.json")));
        foreach(var person in staff.RootElement.GetProperty("people").EnumerateArray())
        {
            int id=person.GetProperty("id").GetInt32();var commander=content.Catalogs.Runtime.Commanders[id].Definition;
            var expected=person.GetProperty("common").EnumerateArray().Select(s=>s.GetString()!).Append(person.GetProperty("active").GetString()!).ToArray();
            Check(commander.SkillSlots.OrderBy(s=>s.Order).Select(s=>s.Id).SequenceEqual(expected),"staff four-slot exact loadout "+id);
            Check(commander.SkillSlots.Count(s=>content.Extensions.Bus.Skills[s.Id].Kind=="active")==1,"staff three common plus one active "+id);
            foreach(var a in person.GetProperty("abilities").EnumerateObject())
            {
                int actual=a.Name=="movement"?commander.Movement:a.Name=="commerce"?content.Catalogs.Accounts.CommanderCommerce[id]
                    :commander.Stars.GetValueOrDefault(a.Name=="aviation"?"tyej.aviation":a.Name=="armor"?"tyej.armor":a.Name);
                Check(actual==a.Value.GetInt32(),"staff independent ability "+id+" "+a.Name);
            }
        }
        var legacyOwned=content.Catalogs.Accounts.FromDefinition(1001,"old.owned");
        legacyOwned=legacyOwned with{Learning=legacyOwned.Learning with{Abilities=legacyOwned.Learning.Abilities.Where(p=>!p.Key.Contains('.')).ToDictionary(p=>p.Key,p=>p.Value)}};
        var compatible=AccountCommanders.Resolve(legacyOwned,content.Catalogs.Accounts.Rules());
        Check(compatible.Stars["tyej.armor"]==content.Catalogs.Runtime.Commanders[1001].Definition.Stars["tyej.armor"],"old owned roster defaults newly added custom ability without rewriting cultivation");
        // Actual scenario loading verifies bindings, profile actions and saved skill namespaces.
        var start=content.Start("conquest1","fra");
        var restored=WorldSave.Decode(WorldSave.Encode(start.Session.World),start.Session.World.ContentRevision);
        Check(restored.Units.Count==start.Session.World.Units.Count,"actual Mod scenario save roundtrip");
        return checks;
    }
}
