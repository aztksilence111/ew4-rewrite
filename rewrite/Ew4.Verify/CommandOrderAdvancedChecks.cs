using Ew4.Core;
using Ew4.Persistence;

internal static class CommandOrderAdvancedChecks
{
    internal static int Run(RuleEventBus bus)
    {
        int checks=0;
        void Check(bool yes,string message) { checks++; if(!yes) throw new Exception("Order behavior: "+message); }
        void Reject(Action action,string message) { try {action();} catch(RuleViolation){checks++;return;} throw new Exception("Accepted invalid "+message); }
        var fixture=WorldChecks.Example();
        var basic=fixture.Units[0].Combatant.Profile with { Id="fixture.rifle",Category="infantry",MaxHealth=200,Movement=6,
            MinimumAttack=10,MaximumAttack=10,MaximumRange=3,AttackBands=new[]{new AttackBand(0,1)},
            DamageMultipliers=new Dictionary<string,float>{["infantry"]=1,["artillery"]=1,["fort"]=1,["cavalry"]=1,["naval"]=1} };
        UnitState U(string id,int cell,string category="infantry",int hp=200,string owner="winner",params string[] skills)=>new() {
            Id=id,Owner=owner,Cell=cell,RemainingMovement=6,Combatant=new(){Profile=basic with{Category=category,Id="fixture."+category},Health=hp,
                SkillSlots=skills.Select((s,i)=>new SkillSlot(s,"slot."+i)).ToArray()} };
        WorldState W(params UnitState[] units)=>fixture with {Width=9,Height=9,Round=1,ActiveFaction="winner",Units=units,
            Cells=Enumerable.Range(0,81).Select(_=>new CellState{Owner="winner"}).ToArray(),
            Factions=fixture.Factions.Select(f=>f with{Resources=new(1000,1000,1000),Human=false}).ToArray()};
        UnitState Get(WorldState w,string id)=>w.Units.Single(u=>u.Id==id);
        WorldState Cast(WorldState w,string source,string skill,string[]? targets=null,string? enemy=null,string? secondary=null)=>
            WorldSkillActions.Execute(w,w.Revision,source,Get(w,source).Combatant.SkillSlots.Single(s=>s.Id==skill).InstanceId,
                enemy,bus,new(){Extensions=bus},targets:targets??Array.Empty<string>(),secondaryTarget:secondary).State;
        WorldState Site(WorldState w,int cell,string kind="city",string owner="winner")=>w with{Cells=w.Cells.Select((c,i)=>i==cell?c with{BuildingKind=kind,BuildingLevel=1,Owner=owner}:c).ToArray()};

        var protect="tyej.skill.s22.active";
        var w=Cast(Site(W(U("a",40,"infantry",2,"winner",protect),U("enemy",39,"infantry",200,"loser")),40),"a",protect);
        var combat=CommandOrders.Resolve(w,Get(w,"a"),Get(w,"enemy"),false,bus);
        var result=Ew4Combat.Calculate(Get(w,"enemy").Combatant,Get(w,"a").Combatant with{OrderCombat=combat},1,new(1),new(){LethalStrikePreventsCounterattack=true});
        Check(result.DefenderDamage==1 && result.Counterattack,"survive preview retains one HP and legitimate counterattack");
        var incoming=CommandOrders.Incoming(w,"a","enemy",100,bus);
        Check(incoming.Damage==1 && Get(incoming.State,"a").Orders.Any(g=>g.Uses>0),"survive consumes only a lethal hit");
        Check(CommandOrders.Incoming(incoming.State,"a","enemy",100,bus).Damage==100,"survive cannot repeat");
        var nonlethal=CommandOrders.Incoming(w,"a","enemy",1,bus);
        Check(Get(nonlethal.State,"a").Orders.All(g=>g.Uses==0),"ordinary hit to exactly one HP does not consume survive");

        var redirect="tyej.skill.s09.active";
        w=Cast(W(U("a",40,"infantry",100,"winner",redirect),U("friend",39),U("enemy",38,"infantry",200,"loser")),"a",redirect,new[]{"friend"});
        var transfer=CommandOrders.Incoming(w,"friend","enemy",100,bus);
        Check(transfer.Damage==60 && Get(transfer.State,"a").Combatant.Health==60,"redirect transfers final 50 percent with 40 cap");
        Check(CommandOrders.Incoming(transfer.State,"friend","enemy",100,bus).Damage==100,"redirect is one use");
        Check(CommandOrders.Incoming(w,"a","enemy",100,bus).Damage==100,"recipient order does not also protect the source");
        Check(CommandOrders.Incoming(w,"friend","enemy",100,bus,mainAttack:false).Damage==100,"counterattack damage cannot trigger a main-attack redirect");

        var aura="tyej.skill.s12.passive";
        w=Site(W(U("a",40,"infantry",200,"winner",aura),U("friend",39,"fort"),U("enemy",38,"infantry",200,"loser")),40);
        Check(Math.Abs(CommandOrders.Resolve(w,Get(w,"friend"),Get(w,"enemy"),false,bus).Defense-.15)<.00001,"city commander protects fort");
        Check(CommandOrders.Resolve(w,Get(w,"a"),Get(w,"enemy"),false,bus).Defense==0,"fort protection excludes infantry garrison");

        var doctrine="tyej.common.legacy38";
        w=W(U("a",40,"infantry",200,"winner",doctrine));
        Check(CommandOrders.Income(w,40,new(100,50,30),new(100,50,30),bus)==new Resources(120,60,36),"teaching income is local twenty percent");
        w=w with{Units=new[]{Get(w,"a") with{Support=new(){IncomeMultiplier=1.8f}}}};
        Check(CommandOrders.Income(w,40,new(100,50,30),new(180,90,54),bus)==new Resources(180,90,54),"income mastery takes maximum rather than stacking");

        var construction="tyej.common.legacy30";
        var industry="tyej.skill.s43.passive2";
        w=Site(W(U("a",40,"infantry",200,"winner",construction,industry),U("engineer",39)),40);
        w=w with{Units=w.Units.Select(u=>u.Id!="engineer"?u:u with{Combatant=u.Combatant with{Profile=u.Combatant.Profile with{Traits=new[]{"engineer"}}}}).ToArray()};
        Check(CommandOrders.Discount(w,Get(w,"engineer"),"fort",new(100,100,0),new(100,100,0),bus)==new Resources(85,75,0),"construction per-resource minimum");
        Check(CommandOrders.Discount(w,Get(w,"engineer"),"construction",new(100,100,0),new(100,100,0),bus)==new Resources(85,85,0),"fort-only discount excludes airfield");
        Check(CommandOrders.SplashDamage(W(U("a",40,"infantry",200,"winner","tyej.common.legacy02")),U("a",40,"infantry",200,"winner","tyej.common.legacy02"),100,bus)==75,"fire resistance only protects splash");

        var direction="tyej.skill.s02.active";
        w=Site(W(U("a",40,"infantry",200,"winner",direction)),38,owner:"loser");
        Check(CommandOrders.EnemyTargets(w,Get(w,"a"),bus.Skills[direction]).Contains("cell.38"),"unoccupied hostile city is a valid directional target");
        w=Cast(w,"a",direction,enemy:"cell.38");
        Check(Get(w,"a").Orders.Any(g=>g.EnemyCell==38),"city direction stores actual cell");

        var artillery="tyej.skill.s01.active";
        w=Site(W(U("a",40,"infantry",200,"winner",artillery),U("gun",39,"artillery"),U("other",31,"artillery"),U("enemy",38,"fort",200,"loser")),40);
        w=Cast(w,"a",artillery,new[]{"gun"},"enemy");
        var after=CommandOrders.AfterBattle(w,w,"gun","enemy",bus);
        Check(CommandOrders.Resolve(after,Get(after,"other"),Get(after,"enemy"),true,bus).IgnoreTerrain==.5,"calibration activates after the selected gun fires");
        var moved=after with{Units=after.Units.Select(u=>u.Id=="enemy"?u with{Cell=37}:u).ToArray()};
        Check(CommandOrders.Resolve(moved,Get(moved,"other"),Get(moved,"enemy"),true,bus).IgnoreTerrain==0,"calibration invalidates on target displacement");

        var shock="tyej.skill.s38.active";
        w=Site(W(U("a",40,"infantry",200,"winner",shock),U("gun",31,"artillery"),U("enemy",39,"fort",200,"loser"),U("extra",38,"infantry",200,"loser")),39,owner:"loser");
        w=Cast(w,"a",shock,enemy:"enemy",secondary:"extra");
        after=CommandOrders.AfterBattle(w,w,"a","enemy",bus);
        after=CommandOrders.AfterBattle(after,after,"gun","enemy",bus);
        Check(Get(after,"enemy").Morale.Effective==-2 && Get(after,"extra").Morale.Effective==-1,"combined arms fires distinct shocks and one secondary branch");
        var repeated=CommandOrders.AfterBattle(after,after,"gun","enemy",bus);
        Check(Get(repeated,"enemy").Morale.Effective==-2,"same gun cannot shock twice");

        var scout="tyej.action.air_spotting";
        var observation=W(U("observer",40,"artillery",200,"winner",scout,"tyej.common.air12"),U("gun",39,"artillery"),U("enemy",38,"infantry",200,"loser"));
        observation=observation with{UnitLayers=new(){Enabled=true,Profiles=new Dictionary<string,UnitLayerProfile>{["fixture.scout"]=new(){Layer="air",AttackLayers=Array.Empty<string>()}}},
            Units=observation.Units.Select(u=>u.Id!="observer"?u:u with{Combatant=u.Combatant with{Profile=u.Combatant.Profile with{Id="fixture.scout"}}}).ToArray()};
        observation=Cast(observation,"observer",scout,new[]{"gun"});
        Check(Get(observation,"observer").Acted && Get(observation,"observer").RemainingMovement==0,"spotting consumes the aircraft's ordinary action");
        Check(CommandOrders.Resolve(observation,Get(observation,"observer"),Get(observation,"enemy"),true,bus).Attack==0,"spotting never buffs its source");
        Check(CommandOrders.Resolve(observation,Get(observation,"gun"),Get(observation,"enemy"),true,bus).Attack==.2,"spotting passive raises the base command to twenty percent");
        var fired=CommandOrders.AfterBattle(observation,observation,"gun","enemy",bus);
        Check(CommandOrders.Resolve(fired,Get(fired,"gun"),Get(fired,"enemy"),true,bus).Attack==0,"spotting is consumed on a main attack");
        var far=observation with{Units=observation.Units.Select(u=>u.Id=="observer"?u with{Cell=0}:u).ToArray()};
        Check(CommandOrders.Resolve(far,Get(far,"gun"),Get(far,"enemy"),true,bus).Attack==0,"spotting requires continuing observer proximity");

        var income="tyej.skill.s12.active";
        var city=Site(W(U("a",40,"infantry",200,"winner",income),U("fort",39,"fort")),40);
        city=city with{Units=city.Units.Select(u=>u.Id!="fort"?u:u with{Combatant=u.Combatant with{ConstructionTurns=3}}).ToArray()};
        city=city with{ExtensionState=new Dictionary<string,long>{{"orders/unit.a/last_cell",41},{"orders/unit.a/last_round",0}}};
        city=Cast(city,"a",income,new[]{"fort"});
        Check(CommandOrders.Income(city,40,new(0,20,0),new(0,20,0),bus).Industry==26,"construction order pays capped first future income");
        var next=CommandOrders.StartTurn(city,"winner",bus);
        Check(Get(next,"fort").Combatant.ConstructionTurns==2 && !Get(next,"fort").Acted,"construction reduces exactly one turn without manufacturing an action");
        Check(CommandOrders.Income(next,40,new(0,20,0),new(0,20,0),bus).Industry==26,"construction order pays second income");
        next=CommandOrders.StartTurn(next with{Round=2},"winner",bus);
        Check(CommandOrders.Income(next,40,new(0,20,0),new(0,20,0),bus).Industry==20,"construction income expires before a third payment");

        var escape="tyej.skill.s20.active";
        var advance=Cast(W(U("a",40,"infantry",200,"winner",escape),U("enemy",39,"infantry",1,"loser")),"a",escape);
        var dead=advance with{Units=advance.Units.Where(u=>u.Id!="enemy").ToArray()};
        dead=CommandOrders.AfterBattle(advance,dead,"a","enemy",bus);
        var destinations=CommandOrders.Candidates(dead,Get(dead,"a"),bus.Skills[escape]);
        Check(destinations.Contains("cell.39"),"two-stage battle movement first enters the defeated target cell");
        var advanced=Cast(dead,"a",escape,new[]{"cell.38"});
        Check(Get(advanced,"a").Cell==38 && !Get(advanced,"a").AttackedThisTurn,"two-stage move follows the enemy cell without rewriting prior history");
        var block=dead with{Cells=dead.Cells.Select((c,i)=>i==39?c with{Terrain=c.Terrain with{Sea=true}}:c).ToArray()};
        Check(CommandOrders.Candidates(block,Get(block,"a"),bus.Skills[escape]).Length==0,"battle movement cannot bypass an illegal first stage or embark");

        var rear="tyej.skill.s60.active";
        var back=W(U("a",40,"infantry",200,"winner",rear),U("rear",39),U("front",38));
        back=Cast(back,"a",rear,new[]{"rear","front"});
        Check(Get(back,"front").Cell==39 && Get(back,"front").Orders.Any(g=>g.Skill==rear),"rear destination protects the arriving unit");
        Check(Get(back,"rear").Orders.All(g=>g.Skill!=rear),"the outgoing rear unit does not receive rear protection");
        var impossible=W(U("a",40,"fort",200,"winner",rear),U("one",39,"artillery"),U("two",38,"artillery"));
        Check(!CommandOrders.CanActivate(impossible,Get(impossible,"a"),bus.Skills[rear],bus),"no legal pair disables the entire order before selection");
        var retreat="tyej.skill.s73.active";
        var pursuit=Cast(W(U("a",40,"cavalry",200,"winner",retreat),U("enemy",39,"infantry",1,"loser")),"a",retreat);
        var removed=pursuit with{Units=pursuit.Units.Where(u=>u.Id!="enemy").ToArray()};
        removed=CommandOrders.AfterBattle(pursuit,removed,"a","enemy",bus);
        var illegalFirst=removed with{Cells=removed.Cells.Select((c,i)=>i==39?c with{Terrain=c.Terrain with{Sea=true}}:c).ToArray()};
        Check(CommandOrders.Candidates(illegalFirst,Get(illegalFirst,"a"),bus.Skills[retreat]).Length==0,"deep pursuit cannot bypass the defeated target hex");

        var again="tyej.skill.s71.active";
        var spent=W(U("a",40,"infantry",200,"winner",again),U("enemy",38,"infantry",200,"loser"));
        spent=spent with{Units=spent.Units.Select(u=>u.Id=="a"?u with{MovedThisTurn=true,AttackedThisTurn=true,Acted=true,RemainingMovement=0}:u).ToArray()};
        var refreshed=Cast(spent,"a",again,new[]{"a"});
        var walked=WorldActions.Move(refreshed,refreshed.Revision,"a",39,new(){Extensions=bus}).State;
        Check(Get(walked,"a").Cell==39 && WorldBattle.Preview(walked,walked.Revision,"a","enemy",new(){Combat=new(){Extensions=bus}}).Main.DefenderDamage>0,"full reactivation performs a real movement and restores a legal main attack while retaining history");

        checks+=CommandOrderSummonChecks.Run(bus);

        foreach(var invalid in new[]{bus.Skills[protect] with{Order=bus.Skills[protect].Order! with{Plan="nonexistent"}},
            bus.Skills[protect] with{Order=bus.Skills[protect].Order! with{Conditions=new[]{"nonexistent"}}},
            bus.Skills[protect] with{Order=bus.Skills[protect].Order! with{Additional=new[]{new CommandOrder{Mode="nonexistent"}}}}})
            Reject(()=>CommandOrders.Validate(invalid,3),"unknown plan/condition/additional rule");
        Check(WorldSave.Encode(WorldSave.Decode(WorldSave.Encode(after),after.ContentRevision)).SequenceEqual(WorldSave.Encode(after)),"advanced plans and morale survive reload");
        return checks;
    }
}
