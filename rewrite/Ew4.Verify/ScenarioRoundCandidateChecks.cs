using System.Text.Json;
using Ew4.Core;
using Ew4.Persistence;

internal static class ScenarioRoundCandidateChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool value, string message) { checks++; if (!value) throw new InvalidOperationException(message); }
        ScenarioCondition Round(string compare, long value) => new() { Type = "round", Compare = compare, Value = value };
        ScenarioCondition State(string key, long value) => new() { Type = "state", Key = key, Value = value };
        ScriptedScenarioEvent Event(string id, ScenarioCondition condition, string key) => new() {
            Id = id, Condition = condition, Effects = [new() { Type = "add_state", Key = key, Value = 1 }] };
        var source = new[] {
            Event("later", Round("ge", 6), "scenario/later"),
            Event("trigger", Round("eq", 1), "scenario/chain"),
            Event("chain", State("scenario/chain", 1), "scenario/done"),
            Event("mixed", new() { Type="all", Conditions=[Round("ge",3), State("scenario/chain",1)] }, "scenario/mixed"),
            Event("not", new() { Type="not", Conditions=[Round("eq",4)] }, "scenario/not"),
            Event("any", new() { Type="any", Conditions=[Round("eq",1),State("scenario/chain",1)] }, "scenario/any"),
            Event("resource-first", new() { Type="all", Conditions=[State("scenario/chain",1),Round("ge",3)] }, "scenario/ordered"),
            Event("repeat", Round("ge",1), "scenario/repeat") with { Repeat = new() { EveryRounds=2, StartRound=1 } },
            Event("popup", Round("eq",2), "scenario/popup") with { Popup = new() { Title="消息", Choices=[new() { Id="ok",Text="继续" }] } }
        };
        var prepared = ScenarioEventCatalog.Copy(source);
        Check(prepared is ScenarioEventCatalog, "owned event catalog");
        var catalog = (ScenarioEventCatalog)prepared;
        Check(catalog.EvaluationCandidates(1).Select(e=>e.Id).SequenceEqual(new[]{"trigger","chain","not","any","resource-first","repeat"}), "stable order and conservative dynamic fallback");
        Check(ReferenceEquals(catalog.EvaluationCandidates(1),catalog.EvaluationCandidates(1)), "same-round reuse");
        var world = WorldChecks.Example() with { ScenarioPlayerFaction="winner" };
        // Every comparison, nested prefix, long boundary and round cache eviction.
        foreach(string compare in new[]{"eq","ne","gt","ge","lt","le"})
        foreach(long value in new[]{long.MinValue,0L,1L,3L,long.MaxValue})
        {
            var one = ScenarioEventCatalog.Copy(new[]{Event("one",new(){Type="all",Conditions=[new(){Type="all",Conditions=[Round(compare,value)]},State("scenario/x",1)]},"scenario/x")});
            var owned=(ScenarioEventCatalog)one;
            for(int round=1;round<=8;round++)
                Check(owned.EvaluationCandidates(round).Count == (ScenarioRules.Compare(round,compare,value)?1:0), "round gate comparison");
        }
        var raw = source.Select(ScenarioRules.Copy).ToArray();
        var before = world with { ScenarioEvents=raw };
        var after = world with { ScenarioEvents=prepared };
        for(int round=1;round<=9;round++)
        {
            before=before with{Round=round};after=after with{Round=round};
            for(int step=0;step<4;step++)
            {
                var a=ScenarioRules.Evaluate(before);var b=ScenarioRules.Evaluate(after);
                Check(JsonSerializer.Serialize(a.Notices)==JsonSerializer.Serialize(b.Notices),"notices and event order");
                before=a.State;after=b.State;
                Check(WorldSave.Encode(before).SequenceEqual(WorldSave.Encode(after)),"world and both RNG equivalent");
                if(ScenarioRules.Pending(before) is not {} popup) break;
                before=ScenarioRules.Choose(before,before.Revision,popup.Id,"ok").State;
                after=ScenarioRules.Choose(after,after.Revision,popup.Id,"ok").State;
            }
        }
        // Raw caller-owned definitions have no round snapshot to retain.
        var mutable = new List<ScenarioCondition>{Round("eq",99)};
        var mutableEvent = Event("mutable",new(){Type="all",Conditions=mutable},"scenario/mutable");
        var mutableWorld=world with{ScenarioEvents=[mutableEvent]};
        Check(ScenarioRules.Evaluate(mutableWorld).State.TriggeredScenarioEvents.Count==0,"raw initial condition");
        mutable[0]=Round("eq",1);
        Check(ScenarioRules.Evaluate(mutableWorld).State.TriggeredScenarioEvents.Contains("mutable"),"raw mutation observed");
        return checks;
    }
}
