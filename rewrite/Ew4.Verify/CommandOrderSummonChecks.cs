using Ew4.Core;
using Ew4.Persistence;

internal static class CommandOrderSummonChecks
{
    internal static int Run(RuleEventBus bus)
    {
        int checks=0;
        void Check(bool value,string why){checks++;if(!value)throw new Exception("Summon: "+why);}
        void Reject(Action action,string why){try{action();}catch(RuleViolation){checks++;return;}throw new Exception("Accepted summon: "+why);}
        var fixture=WorldChecks.Example();
        var profile=fixture.Units[0].Combatant.Profile with{Id="fixture.rifle",Grade="0",Category="infantry",MaxHealth=150,Movement=7,
            Traits=new[]{"tyej.balance.unit.rifle"}};
        RecruitmentOffer Offer(string id,string tag,Resources cost,string grade="0")=>new(){Id=id,Cost=cost,
            Template=new(){Health=150,Profile=profile with{Id=tag,Grade=grade,Traits=new[]{tag}}},Support=new(){FoodConsumption=3}};
        var offers=new[]{Offer("rifle","tyej.balance.unit.rifle",new(100,10,5)),Offer("irregular","tyej.unit.irregular",new(80,3,3)),
            Offer("grenadier","tyej.summon.grenadier",new(120,20,6)),Offer("aaa.cheaper.upgraded","tyej.balance.unit.rifle",new(1,0,0),"2")}.ToDictionary(o=>o.Id);
        bus.RegisterOrderRecruitment(fixture.ScenarioId,new Dictionary<string,IReadOnlyDictionary<string,RecruitmentOffer>>{{"winner",offers}});
        foreach(var id in new[]{"s37","s41","s44","s76","s58","s59"}.Select(n=>"tyej.skill."+n+".active"))
        {
            var skill=bus.Skills[id];var r=skill.Order!;
            var source=new UnitState{Id="source",Owner="winner",CommanderId="summoner",Cell=40,RemainingMovement=7,
                Combatant=new(){Profile=profile,Health=150,SkillSlots=new[]{new SkillSlot(id,"summon.slot")}}};
            var world=fixture with{Width=9,Height=9,Round=2,ActiveFaction="winner",Units=new[]{source},Commanders=new[]{new CommanderRuntime{Id="summoner",Owner="winner"}},
                Cells=Enumerable.Range(0,81).Select(i=>new CellState{Owner="winner",BuildingKind=i==39||i==40&&r.Source.Terrains.Length==0?"city":null,
                    BuildingLevel=i==39||i==40&&r.Source.Terrains.Length==0?1:0,DefenseTerrain=r.Source.Terrains.FirstOrDefault()??"plain"}).ToArray(),
                Factions=fixture.Factions.Select(f=>f with{Resources=new(1000,1000,1000),Recruitment=offers.ToDictionary(p=>p.Key,_=>new RecruitmentGrant())}).ToArray(),
                ExtensionState=new Dictionary<string,long>{{"orders/unit.source/last_cell",41},{"orders/unit.source/last_round",1}}};
            Check(!CommandOrders.CanActivate(world,source,skill,bus),id+" needs its explicit historical source event");
            world=world with{ScenarioPlayerFaction="winner",TriggeredScenarioEvents=new[]{r.Unlock!},ScenarioEvents=new[]{new ScriptedScenarioEvent{Id=r.Unlock!}}};
            Check(CommandOrders.CanActivate(world,source,skill,bus),id+" enables with source, real base templates, price and slots; matches="+CommandOrders.Matches(world,source,source,r.Source)+" cost="+CommandOrders.SummonCost(world,source,skill,bus)+" cells="+CommandOrders.Candidates(world,source,skill).Length);
            var cost=CommandOrders.SummonCost(world,source,skill,bus)!;
            long Sum(Func<Resources,long> field)=> (long)Math.Ceiling(r.Profiles.Sum(p=>field(offers.Values.Single(o=>o.Template!.Profile.Id==p&&o.Template.Profile.Grade=="0").Cost))*(decimal)r.Price);
            Check(cost==new Resources(Sum(c=>c.Money),Sum(c=>c.Industry),Sum(c=>c.Food)),id+" base-stage batch price per resource");
            var cells=CommandOrders.Candidates(world,source,skill).Take(r.Profiles.Length).ToArray();
            WorldState Cast(WorldState w,string[] targets)=>WorldSkillActions.Execute(w,w.Revision,"source","summon.slot",null,bus,new(){Extensions=bus},targets:targets).State;
            var bytes=WorldSave.Encode(world);
            Reject(()=>Cast(world,cells.Take(cells.Length-1).ToArray()),id+" incomplete batch");
            var result=Cast(world,cells);
            var recruits=result.Units.Where(u=>u.Id!="source").ToArray();
            Check(recruits.Length==r.Profiles.Length&&recruits.All(u=>u.Acted&&u.RemainingMovement==0&&!u.MovedThisTurn&&!u.AttackedThisTurn
                &&u.CommanderId==null&&u.Combatant.Health==u.Combatant.MaximumHealth&&u.Experience==0&&u.Support.FoodConsumption==3),id+" fresh army cannot receive arrival-turn reactivation");
            Check(result.Factions.Single(f=>f.Id=="winner").Resources==new Resources(1000-cost.Money,1000-cost.Industry,1000-cost.Food),id+" one atomic debit");
            Check(WorldSave.Encode(world).SequenceEqual(bytes),id+" source snapshot unchanged");
            var restored=WorldSave.Decode(WorldSave.Encode(result),result.ContentRevision);
            Check(restored.Units.Where(u=>u.Id!="source").All(u=>u.OrderOrigin==new OrderSummonOrigin(id,"commander.summoner")),id+" origin roundtrip");
            var atLimit=world with{Units=new[]{source}.Concat(Enumerable.Range(0,r.SourceLimit).Select(i=>source with{Id="old."+i,Cell=i,
                CommanderId=null,Owner="loser",Combatant=source.Combatant with{SkillSlots=Array.Empty<SkillSlot>()},OrderOrigin=new(id,"commander.summoner")})).ToArray()};
            Check(!CommandOrders.CanActivate(atLimit,source,skill,bus),id+" transferred armies still count against source limit");
            var poor=world with{Factions=world.Factions.Select(f=>f with{Resources=new(0,0,0)}).ToArray()};
            Check(!CommandOrders.CanActivate(poor,source,skill,bus),id+" unavailable without full batch resources");
            Check(CommandOrders.AiAction(world,bus,new(){Extensions=bus})?.State.Units.Count==1+r.Profiles.Length,id+" AI executes a complete legal batch");
        }
        return checks;
    }
}
