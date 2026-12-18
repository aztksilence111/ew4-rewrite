using Ew4.Core;
using Ew4.Persistence;

internal static class CommandOrderStaffChecks
{
    internal static int Run(RuleEventBus bus)
    {
        int checks=0;
        void Check(bool value,string message){checks++;if(!value)throw new Exception("Staff operation: "+message);}
        void Reject(Action action,string message){try{action();}catch(RuleViolation){checks++;return;}throw new Exception("Accepted staff operation: "+message);}
        var fixture=WorldChecks.Example();
        var basic=fixture.Units[0].Combatant.Profile with{Id="staff.rifle",Category="infantry",MaxHealth=500,Movement=9,
            MinimumAttack=12,MaximumAttack=12,MaximumRange=3,AttackBands=new[]{new AttackBand(0,1)},
            DamageMultipliers=new Dictionary<string,float>{["infantry"]=1,["artillery"]=1,["fort"]=1,["cavalry"]=1,["naval"]=1}};
        string Skill(int n)=>$"tyej.staff.{n:00}";
        UnitState U(string id,int cell,string category="infantry",int n=0,string owner="winner",string? ability=null)=>new(){Id=id,Cell=cell,Owner=owner,RemainingMovement=9,
            Combatant=new(){Profile=basic with{Id="staff."+category,Category=category,CommanderAbility=ability},Health=500,
                SkillSlots=n==0?Array.Empty<SkillSlot>():new[]{new SkillSlot(Skill(n),"staff.slot")}}};
        UnitState Get(WorldState w,string id)=>w.Units.Single(u=>u.Id==id);
        WorldState W(params UnitState[] units)=>fixture with{Width=9,Height=9,Round=1,ActiveFaction="winner",Units=units,
            Cells=Enumerable.Range(0,81).Select(_=>new CellState{Owner="winner"}).ToArray(),
            Factions=fixture.Factions.Select(f=>f with{Resources=new(1000,1000,1000),Human=false}).ToArray()};
        WorldState Site(WorldState w,int cell,string owner="winner")=>w with{Cells=w.Cells.Select((c,i)=>i==cell?c with{Owner=owner,BuildingKind="city",BuildingLevel=1}:c).ToArray()};
        WorldBattleRules Battle()=>new(){Combat=new(){Extensions=bus},CheckFactionSurvival=false,ResolveIgnition=false,RecalculateLocalMorale=false,KillMoraleProbability=0,SuppressionProbability=0};
        WorldMoveRules move=new(){Extensions=bus};
        WorldState Cast(WorldState w,int n,string[]? targets=null,string? enemy=null,string? secondary=null)=>WorldSkillActions.Execute(w,w.Revision,"s","staff.slot",enemy,bus,move,targets:targets??Array.Empty<string>(),secondaryTarget:secondary,battle:Battle()).State;
        void Saved(WorldState w,string message)=>Check(WorldSave.Decode(WorldSave.Encode(w),w.ContentRevision).ExtensionState.Count==w.ExtensionState.Count,message);
        foreach(int n in Enumerable.Range(1,14))Check(bus.Skills[Skill(n)].Order!=null && bus.Skills[Skill(n)].Cooldown==(n is 1 or 5?4:n==13?6:5),"definition and cooldown "+n);

        var w=W(U("s",40,n:1),U("gun",39,"artillery"));
        var swapped=Cast(w,1,new[]{"s","gun"});
        Check(Get(swapped,"s").Cell==39 && Get(swapped,"gun").Cell==40 && !Get(swapped,"s").MovedThisTurn,"real swap preserves actions");
        var bypass=swapped with{ExtensionState=swapped.ExtensionState.Where(p=>!p.Key.EndsWith("/ready",StringComparison.Ordinal)).ToDictionary(p=>p.Key,p=>p.Value)};
        Reject(()=>Cast(bypass,1,new[]{"s","gun"}),"swap quota survives skill cooldown reset");Saved(swapped,"swap record saves");

        w=W(U("s",40,n:4),U("friend",39),U("e",38,owner:"loser"));
        var entrenched=Cast(w,4,new[]{"friend"});
        Check(Get(entrenched,"friend").RemainingMovement==0 && !Get(entrenched,"friend").Acted,"entrench spends only movement");
        Check(CommandOrders.Resolve(entrenched,Get(entrenched,"friend"),Get(entrenched,"e"),false,bus).Defense==.15,"entrench damage channel");
        var displaced=entrenched with{Units=entrenched.Units.Select(u=>u.Id=="friend"?u with{Cell=30}:u).ToArray()};
        Check(CommandOrders.Resolve(displaced,Get(displaced,"friend"),Get(displaced,"e"),false,bus).Defense==0,"entrench expires on displacement");
        Saved(entrenched,"movement lock saves");

        w=W(U("s",40,n:7),U("friend",39) with{Combatant=U("friend",39).Combatant with{Health=100}});
        var healed=Cast(w,7,new[]{"friend"});
        Check(Get(healed,"friend").Combatant.Health==160 && Get(healed,"friend").RemainingMovement==0 && !Get(healed,"friend").Acted,"scaled recovery with real movement sacrifice");

        w=W(U("s",40,n:5),U("friend",39));
        w=w with{Cells=w.Cells.Select((c,i)=>i==38?c with{DefenseTerrain="forest",Terrain=c.Terrain with{TerrainCost=6}}:c).ToArray()};
        var mountain=Cast(w,5,new[]{"friend"});
        Check(WorldActions.Reachable(mountain,"friend",move)[38].Remaining==7,"mountain reduces actual infantry entry cost once");

        w=W(U("s",40,n:3),U("gun",39,"artillery") with{MovedThisTurn=true,RemainingMovement=0});
        var relocation=Cast(w,3,new[]{"gun"});
        var destinations=CommandOrders.Candidates(relocation,Get(relocation,"s"),bus.Skills[Skill(3)]);
        Check(destinations.Length>0,"heavy relocation provides real adjacent destinations");
        var relocated=Cast(relocation,3,new[]{destinations[0]});
        Check(Get(relocated,"gun").Cell!=39 && Get(relocated,"gun").RemainingMovement==0 && !Get(relocated,"gun").AttackedThisTurn,"heavy relocation preserves spent movement and attack");
        Saved(relocation,"multi-actor relocation saves before path selection");

        w=W(U("s",40,n:6),U("friend",39),U("e",38,owner:"loser"));
        var retreat=Cast(w,6,new[]{"friend"});
        retreat=WorldBattle.Attack(retreat,retreat.Revision,"friend","e",Battle()).State;
        Check(CommandOrders.HasPending(retreat,Get(retreat,"s"),bus.Skills[Skill(6)]),"actual infantry attack opens withdrawal");
        destinations=CommandOrders.Candidates(retreat,Get(retreat,"s"),bus.Skills[Skill(6)]);
        Check(destinations.Length>0,"withdrawal offers legal adjacent cells");
        var withdrawn=Cast(retreat,6,new[]{destinations[0]});
        Check(Get(withdrawn,"friend").Cell!=39 && Get(withdrawn,"friend").AttackedThisTurn,"withdrawal moves real unit without refreshing attack");
        var trapped=retreat with{Cells=retreat.Cells.Select((c,i)=>c with{Terrain=c.Terrain with{Active=retreat.Units.Any(u=>u.Cell==i)}}).ToArray()};
        Check(CommandOrders.Candidates(trapped,Get(trapped,"s"),bus.Skills[Skill(6)],bus).SequenceEqual(new[]{"stay"}),"trapped withdrawal can skip without a route");
        var skipped=Cast(trapped,6,new[]{"stay"});
        Check(!CommandOrders.HasPending(skipped,Get(skipped,"s"),bus.Skills[Skill(6)]) && Get(skipped,"friend").Cell==39,"skip completes pending actor without moving");
        var lost=retreat with{Units=retreat.Units.Where(u=>u.Id!="friend").ToArray()};
        var skippedLost=Cast(lost,6,new[]{"stay"});
        Check(!CommandOrders.HasPending(skippedLost,Get(skippedLost,"s"),bus.Skills[Skill(6)]),"dead pending actor does not block later decisions");

        w=W(U("s",40,n:8),U("friend",39),U("e",38,owner:"loser"));
        w=w with{Cells=w.Cells.Select((c,i)=>i==38?c with{DefenseTerrain="forest"}:c).ToArray()};
        var delayed=Cast(w,8,new[]{"e"});
        delayed=delayed with{Units=delayed.Units.Where(u=>u.Id!="s").ToArray(),ActiveFaction="loser"};
        var delayedTurn=CommandOrders.StartTurn(delayed,"loser",bus);
        Check(Get(delayedTurn,"e").RemainingMovement==7,"delay survives source death and reduces next owner movement once");
        Check(CommandOrders.StartTurn(delayedTurn,"loser",bus).Units.Single(u=>u.Id=="e").RemainingMovement==7,"delay turn replay does not subtract again");Saved(delayedTurn,"hostile delay saves");

        w=W(U("s",40,n:9) with{Combatant=U("s",40,"artillery",9).Combatant},U("e",39,"fort",owner:"loser"));
        var attacked=Cast(w,9,enemy:"e");
        Check(Get(attacked,"e").Combatant.Health<500 && Get(attacked,"s").AttackedThisTurn,"artillery active fires a real attack");
        var reactivated=attacked with{Units=attacked.Units.Select(u=>u.Id=="s"?u with{Acted=false,RemainingMovement=9}:u).ToArray()};
        Check(WorldActions.Reachable(reactivated,"s",move).Count==0,"artillery locks extra and ordinary displacement after reactivation");
        Reject(()=>Cast(w with{Units=w.Units.Select(u=>u.Id=="s"?u with{MovedThisTurn=true}:u).ToArray()},9,enemy:"e"),"moved artillery cannot prepare");Saved(attacked,"real attack saves");

        w=W(U("s",40,n:10),U("friend",39));
        var contacted=Cast(w,10,new[]{"friend"});
        Check(Get(contacted,"friend").RemainingMovement==13,"contact adds four actual movement points");
        Check(WorldActions.Reachable(contacted,"friend",move).Values.Any(c=>c.Path.Count==5),"contact reaches beyond original nine-point budget");
        var moved=WorldActions.Move(contacted,contacted.Revision,"friend",38,move).State;
        Check(Get(moved,"friend").Orders.Single(g=>g.Plan=="op_contact").Uses==1,"successful ordinary movement consumes contact");Saved(contacted,"contact voucher saves");
        var spent=w with{Units=w.Units.Select(u=>u.Id=="friend"?u with{MovedThisTurn=true,RemainingMovement=0}:u).ToArray()};
        contacted=Cast(spent,10,new[]{"friend"});
        Check(Get(contacted,"friend").RemainingMovement==0,"contact never refreshes spent movement");
        var fresh=contacted with{Units=contacted.Units.Select(u=>u with{Acted=false,MovedThisTurn=false,RemainingMovement=9}).ToArray()};
        var next=CommandOrders.StartTurn(fresh,"winner",bus);
        Check(Get(next,"friend").RemainingMovement==13,"spent contact delivers next owner turn");
        Check(CommandOrders.StartTurn(next,"winner",bus).Units.Single(u=>u.Id=="friend").RemainingMovement==13,"turn replay cannot repeat contact");
        var ally=W(U("s",40,n:10),U("ally",39,owner:"loser"));
        ally=ally with{DiplomaticRelations=new[]{new DiplomaticRelation("loser","winner","allied")}};
        contacted=Cast(ally,10,new[]{"ally"});
        Check(Get(contacted,"ally").RemainingMovement==9,"allied contact waits for recipient owner turn");
        next=CommandOrders.StartTurn(contacted with{ActiveFaction="loser"},"loser",bus);
        Check(Get(next,"ally").RemainingMovement==13,"allied contact has independent owner-turn voucher");
        var broken=contacted with{DiplomaticRelations=Array.Empty<DiplomaticRelation>(),ActiveFaction="loser"};
        next=CommandOrders.StartTurn(broken,"loser",bus);
        Check(Get(next,"ally").RemainingMovement==9,"broken alliance invalidates pending contact");

        w=W(U("s",40,"cavalry",12),U("e",39,owner:"loser"));
        w=WorldActions.Move(w,w.Revision,"s",31,move).State;
        var detour=Cast(w,12);
        Check(CommandOrders.AttackLocked(detour,Get(detour,"s")),"cavalry detour sacrifices ordinary attack");
        var cells=CommandOrders.Candidates(detour,Get(detour,"s"),bus.Skills[Skill(12)]);
        Check(cells.Length>0,"cavalry has legal four-point destination");
        var completed=Cast(detour,12,new[]{cells[0]});
        Check(Get(completed,"s").Cell!=31 && !CommandOrders.HasPending(completed,Get(completed,"s"),bus.Skills[Skill(12)]),"independent detour completes once");
        var forced=completed with{Units=completed.Units.Select(u=>u.Id=="s"?u with{Acted=false,RemainingMovement=9}:u).ToArray()};
        Reject(()=>WorldBattle.Attack(forced,forced.Revision,"s","e",Battle()),"reactivation cannot clear attack lock");Saved(detour,"extra path command saves");

        w=W(U("s",40,"cavalry",14,ability:"tyej.armor"),U("e",22,owner:"loser"));
        Reject(()=>Cast(w,14,enemy:"e"),"stationary tank cannot wedge");
        var ranged=WorldActions.Move(w,w.Revision,"s",24,move).State;
        Check(CommandOrders.CanActivate(ranged,Get(ranged,"s"),bus.Skills[Skill(14)],bus),"tank records ordinary net distance");
        attacked=Cast(ranged,14,enemy:"e");
        Check(Get(attacked,"e").Combatant.Health<500 && Get(attacked,"s").AttackedThisTurn,"armor active fires a real attack");

        w=W(U("s",40,n:11),U("friend",31),U("e",39,owner:"loser"));
        w=w with{Units=w.Units.Select(u=>u.Id=="s"?u with{Combatant=u.Combatant with{Profile=u.Combatant.Profile with{Id="staff.air"}}}:u).ToArray(),
            UnitLayers=new(){Enabled=true,Profiles=new Dictionary<string,UnitLayerProfile>{["staff.air"]=new(){Layer="air",AttackLayers=new[]{"surface"},CounterattackLayers=Array.Empty<string>()}}}};
        attacked=Cast(w,11,enemy:"e");
        Check(Get(attacked,"e").Combatant.Health<500 && Get(attacked,"s").AttackedThisTurn,"air-ground executes ordinary aircraft attack");
        Check(CommandOrders.Resolve(attacked,Get(attacked,"friend"),Get(attacked,"e"),true,bus).Attack==.15,"surviving hit enables one ground follow-up");
        next=CommandOrders.AfterBattle(attacked,attacked,"friend","e",bus);
        Check(CommandOrders.Resolve(next,Get(next,"friend"),Get(next,"e"),true,bus).Attack==0,"ground follow-up consumes mark");

        // Real recruitment vocabulary and resources, not a generic refund effect.
        var offer=new RecruitmentOffer{Id="staff.recruit",Template=U("r",0).Combatant,Cost=new(101,11,3),BuildingKinds=new[]{"city"}};
        w=Site(W(U("s",40,n:2)),39);
        w=w with{Factions=w.Factions.Select(f=>f with{Recruitment=new Dictionary<string,RecruitmentGrant>{{offer.Id,new()}}}).ToArray()};
        var discount=Cast(w,2,enemy:"cell.39");
        Check(WorldActions.RecruitmentCost(discount,39,offer,bus)==new Resources(81,9,3),"site voucher rounds each resource up");
        var recruited=WorldActions.Recruit(discount,discount.Revision,39,"new",offer,bus).State;
        Check(recruited.Factions.Single(f=>f.Id=="winner").Resources.Money==919,"recruit payment uses actual discount");
        Check(WorldActions.RecruitmentCost(recruited,39,offer,bus)==offer.Cost,"successful recruitment consumes voucher");

        w=Site(W(U("s",40,n:13),U("raider",38)),39,"loser");
        w=w with{Factions=w.Factions.Select(f=>f with{Recruitment=new Dictionary<string,RecruitmentGrant>{{offer.Id,new()}}}).ToArray()};
        var sabotaged=Cast(w,13,enemy:"cell.39",secondary:"raider");
        Check(CommandOrders.AttackLocked(sabotaged,Get(sabotaged,"raider")),"sabotage sacrifices selected infantry attack");
        Check(!CommandOrders.RecruitmentBlocked(sabotaged,39),"sabotage waits for target owner turn");
        next=CommandOrders.StartTurn(sabotaged with{ActiveFaction="loser"},"loser",bus);
        Check(CommandOrders.RecruitmentBlocked(next,39) && !WorldActions.CanRecruit(next,39,offer),"ordinary player and AI recruit gate blocks target owner turn");
        var sourceDead=next with{Units=next.Units.Where(u=>u.Id!="s").ToArray()};
        Check(CommandOrders.RecruitmentBlocked(sourceDead,39),"completed sabotage survives source death");Saved(sourceDead,"sabotage survives save without source");
        var captured=WorldActions.Move(sourceDead with{ActiveFaction="winner"},sourceDead.Revision,"raider",39,move).State;
        captured=captured with{Cells=captured.Cells.Select((c,i)=>i==39?c with{Owner="loser"}:c).ToArray()};
        Check(!CommandOrders.RecruitmentBlocked(captured,39),"captured and returned facility cannot resurrect sabotage token");
        next=CommandOrders.StartTurn(sourceDead with{Round=2},"loser",bus);
        Check(!CommandOrders.RecruitmentBlocked(next,39),"sabotage expires after one owner turn");
        return checks;
    }
}
