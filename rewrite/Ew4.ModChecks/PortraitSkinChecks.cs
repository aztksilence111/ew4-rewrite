using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ew4.Client;
using Ew4.Core;
using Ew4.Legacy;
using Ew4.Mods;

internal static class PortraitSkinChecks
{
    internal static int Run(string root, string? outputDirectory = null)
    {
        int checks=0;void Check(bool yes,string label){checks++;if(!yes)throw new Exception("Portrait Mod: "+label);}
        outputDirectory ??= Path.Combine(root,"build/portrait-gallery/qa");
        string run=Path.Combine(outputDirectory,"mod-check",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(run);
        string data=Path.Combine(root,"rewrite/data");byte[] Read(string p)=>File.ReadAllBytes(p.StartsWith("frontend/")?Path.Combine(root,"rewrite/Ew4.Web/wwwroot",p[9..]):Path.Combine(data,p));
        byte[] ExampleRead(string p){string file=Path.Combine(root,"rewrite/mod-kit/examples/commander-skins",p);return File.Exists(file)?File.ReadAllBytes(file):Read(p.StartsWith("data/")?"legacy/"+p[5..]:p);}
        var example=new ClientContent(ExampleRead,["conquest1.btl"]);
        var exampleSkins=example.Extensions.CommanderSkins!.Skins;
        Check(exampleSkins.Length==3 && exampleSkins[0].Panel?.SkillOverrides?.Count==1
            && exampleSkins[1].Panel?.ReplaceAbilities==true && exampleSkins[2].Panel==null,"documented partial, full and portrait-only examples load");
        var paths=Directory.EnumerateFiles(data,"*",SearchOption.AllDirectories).Select(p=>Path.GetRelativePath(data,p).Replace('\\','/')).Concat(["frontend/conquest-pages.json","frontend/city-names.json"]);
        var baseline=new ModBase(Read,paths);var content=baseline.Content(Read,["conquest1"]);string id=content.Catalogs.Runtime.Commanders.First().Value.Definition.Id;
        byte[] Png(int size){using var stream=new MemoryStream();var rgba=new byte[size*size*4];for(int i=0;i<rgba.Length;i+=4){rgba[i]=34;rgba[i+1]=119;rgba[i+2]=194;rgba[i+3]=255;}
            new StbImageWriteSharp.ImageWriter().WritePng(rgba,size,size,StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha,stream);return stream.ToArray();}
        string author=Path.Combine(run,"author");Directory.CreateDirectory(Path.Combine(author,"rewrite/skins"));
        void Put(string path,object value)=>File.WriteAllBytes(Path.Combine(author,path),JsonSerializer.SerializeToUtf8Bytes(value,new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Put("rewrite/extension.json",new{schema=1,apiVersion=3,metagame="rewrite/metagame.json"});
        Put("rewrite/metagame.json",new MetagameRules{Objectives=[new("skin.first","task","首位将领","",[new("commanderOwned")],new(),Internal:true),new("skin.future","achievement","未来奖励","",[new("commanderOwned",999)],new(),Internal:true)]});
        File.WriteAllBytes(Path.Combine(author,"rewrite/skins/demo.png"),Png(256));
        var store=new ModStore(baseline,Path.Combine(run,"mods"),Path.Combine(run,"saves"));store.Seal(author,"portrait-demo","Portrait demo","1",["conquest1"]);
        string prior=store.Validate(author).LogicRevision;
        var partial=new CommanderSkinPanel("远征统帅",new() { ["artillery"]=8 },
            SkillOverrides:new() { [0]=new("ew4.skill.0",2), [1]=null });
        var full=new CommanderSkinPanel(Abilities:new() { ["training"]=6 },ReplaceAbilities:true,Skills:[new("ew4.skill.1")]);
        const string fixtureImage="rewrite/skins/demo.png";
        foreach(var invalid in new CommanderSkinPanel[]
        {
            new(Abilities:new() { ["artillery"]=-1 }),
            new(Abilities:new() { ["unknown.ability"]=1 }),
            new(Skills:[new("unknown.skill")]),
            new(Skills:[new("ew4.skill.1",0)]),
            new(SkillOverrides:new() { [64]=null }),
            new(Skills:[],SkillOverrides:new())
        })
        {
            var library=new CommanderSkinLibrary(1,[new("bad",id,"bad",fixtureImage,Panel:invalid)]);
            try { library.ValidatePanelReferences(content.Catalogs.Runtime,null); }
            catch(RuleViolation error) when(error.Code=="skins.panel") { Check(true,"rejected invalid skin panel");continue; }
            Check(false,"invalid skin panel accepted");
        }
        Put(CommanderSkinLibrary.Path,new CommanderSkinLibrary(1,[
            new("demo.blue",id,"远征服",fixtureImage,Unlock:["skin.first"],UnlockDescription:"获得任意一位将领后解锁",Automatic:true,Panel:partial),
            new("demo.future",id,"纪念服",fixtureImage,Unlock:["skin.future"],UnlockDescription:"未来成就尚未完成",Panel:full),
            new("demo.full",id,"训练服",fixtureImage,Panel:full),
            new("demo.empty",id,"空技能",fixtureImage,Panel:new(Skills:[])),
            new("demo.portrait",id,"仅头像",fixtureImage)]));
        store.Seal(author,"portrait-demo","Portrait demo","1",["conquest1"]);Check(store.Validate(author).LogicRevision==prior,"skins preserve Mod save namespace");
        var installed=store.Import(author,"portrait-demo","Portrait demo");store.Activate(installed.Key);
        JsonNode Gallery(object command){var response=JsonNode.Parse(store.Dispatch("/api/portraits",JsonSerializer.Serialize(command,new JsonSerializerOptions(JsonSerializerDefaults.Web))))!;Check((bool?)response["ok"]==true,"gallery request "+response["message"]);return response["data"]!;}
        JsonNode Row(JsonNode gallery)=>gallery["entries"]!.AsArray().Single(e=>(string?)e!["id"]==id)!;
        var gallery=Gallery(new{});Check(Row(gallery)["skins"]!.AsArray().Count==5,"skins served to client");
        JsonNode Select(string offer)=>Gallery(new{op="select",commander=id,offer,revision=(long)gallery["revision"]!,knownVersion=(string)gallery["identity"]!});
        gallery=Select("demo.full");
        Check((int?)Row(gallery)["activePanel"]?["abilities"]?["training"]==6 && (string?)Row(gallery)["activePanel"]?["skills"]?[0]?["id"]=="ew4.skill.1","selection serves resolved skill and ability view");
        gallery=Select("demo.empty");
        Check(Row(gallery)["activePanel"]?["skills"]?.AsArray().Count==0,"empty skill list explicitly clears");
        gallery=Select("demo.portrait");
        Check(Row(gallery)["activePanel"]==null && Row(gallery)["portrait"]!=null,"portrait-only selection uses base panel");
        gallery=Gallery(new{op="upload",commander=id,revision=(long)gallery["revision"]!,knownVersion=(string)gallery["identity"]!,portrait=Convert.ToBase64String(Png(384)),marker=Convert.ToBase64String(Png(128))});
        Check(Row(gallery)["activePanel"]==null,"custom upload uses base panel");
        string image=(string)Row(gallery)["portrait"]!;
        Check(store.ReadContent("r-"+installed.Key+"/"+image).Length>0,"versioned custom portrait route");
        store.Activate(null);Check(Gallery(new{})["entries"]!.AsArray().All(e=>e!["portrait"]==null),"vanilla profile isolated");
        Check(store.ReadContent("r-"+installed.Key+"/"+image).Length>0,"in-flight Mod portrait stays in original profile");
        store.Activate(installed.Key);Check((string?)Gallery(new{})["entries"]!.AsArray().Single(e=>(string?)e!["id"]==id)!["portrait"]==image,"Mod profile survives switching");
        using var output=new MemoryStream();store.ExportSaves(output,"test","web");using var zip=new ZipArchive(new MemoryStream(output.ToArray()));
        Check(zip.Entries.Any(e=>e.FullName.EndsWith("/portraits/library.json"))&&zip.Entries.Count(e=>e.FullName.EndsWith(".png"))==2,"export includes portrait map and derivatives");
        var restored=new ModStore(baseline,Path.Combine(run,"restored-mods"),Path.Combine(run,"restored-saves"));Check(restored.ImportSaves(new MemoryStream(output.ToArray())).Imported,"portrait files import");
        string fixture=Path.Combine(outputDirectory,"skin-demo.ew4mod");if(File.Exists(fixture))File.Delete(fixture);store.Export(installed.Key,fixture);
        return checks;
    }
}
