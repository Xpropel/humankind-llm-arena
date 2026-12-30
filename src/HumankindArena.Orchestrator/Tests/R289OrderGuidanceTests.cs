using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR289OrderGuidanceTests(Action<string,Action> run)
    {
        static string Prompt()=>LlmResponseParser.BuildToolCallingSystemPrompt(0,"Example",0,4);
        static JsonObject Schema(string name)=>JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[name].OpenAiDefinition)!.AsObject();

        run("R289 order guidance lists indexed queue edits and never offers clear",()=>
        {
            var v=ExplicitQueueView();
            foreach (string name in new[]{"city_queue","research_queue"})
            {
                var ops=Schema(name)["function"]!["parameters"]!["properties"]!["op"]!["enum"]!.AsArray()
                    .Select(x=>x!.GetValue<string>()).ToArray();
                Assert(ops.Contains("move") && ops.Contains("remove") && !ops.Contains("clear"),"Queue schema changed.");
                var args=new Dictionary<string,string>{{"op","clear"}};
                if (name=="city_queue") args["cityId"]="791";
                RejectQueueInput(v,name=="research_queue",args);
            }
            string line=Prompt().Split('\n').Single(s=>s.Contains("**Queues**"));
            Assert(!line.Contains("clear",StringComparison.OrdinalIgnoreCase) &&
                line.Contains("`move` (`from`, `to`)") && line.Contains("`remove` (`index`)") &&
                line.Contains("0-based") && line.Contains("ParticipationDefinitionName"),"Prompt and queue selectors disagree.");
        });

        run("R289 order guidance requires a culture choice and binds the pending target",()=>
        {
            var v=Batch2BaseView(0);
            const string id="Culture_Era3_A";
            var reserve=new Dictionary<string,string>{{"defer","true"}};
            Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("missing","advance_era",reserve,v).Cmd==null,
                "Deferring without a selection was allowed.");
            reserve["culture"]=id;
            Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("reserve","advance_era",reserve,v).Cmd?.ActionType=="adopt_culture",
                "Reservation shape changed.");
            foreach(string op in new[]{"confirm","cancel"})
            {
                var args=new Dictionary<string,string>{{"op",op}};
                Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("missing","culture_transition",args,v).Cmd==null,
                    "A missing pending target was accepted.");
                args["target"]=id;
                Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("choice","culture_transition",args,v)
                    .Cmd?.Parameters["expectedCulture"]==id,"The pending selection was lost.");
            }
            string p=Prompt();
            Assert(p.Contains("`culture` ID") && p.Contains("`transcend=true`") && p.Contains("`defer=false`") &&
                p.Contains("`defer=true`") && p.Contains("`culture_transition(op, target)`") &&
                p.Contains("exact pending ID") && !p.Contains("advance_era(defer=true)"),"An example omits the required selection.");
        });

        run("R289 order guidance confines the head selector to queued purchases in both schemas",()=>
        {
            var v=ExplicitQueueView();
            var buy=new Dictionary<string,string>{{"cityId","791"},{"mode","money"},{"index","0"}};
            string? ActionType()=>SimulationOrderToolHandler.TranslateToBridgeCommand("pick","city_buyout",buy,v).Cmd?.ActionType;
            Assert(ActionType()=="buyout_construction","Queue head selection changed.");
            buy["available"]="true";buy["item"]="Workshop";
            Assert(ActionType()==null,"Direct purchase accepted a queue index.");
            buy.Remove("index");
            Assert(ActionType()=="buyout_available_construction","Catalog selection required a queue match.");
            var schema=Schema("city_buyout");
            void Check()
            {
                var f=schema["function"]!;
                var props=f["parameters"]!["properties"]!;
                string Hint(string field)=>props[field]!["description"]!.GetValue<string>();
                Assert(f["description"]!.GetValue<string>().Contains("available=true") &&
                    Hint("item").Contains("Match [0] uniquely if queued.") &&
                    Hint("index").Contains("Omit if direct."),"A catalog purchase was given queue-only instructions.");
            }
            Check();
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject>{schema},v);
            Check();
        });

        run("R291 focused battle reads distinguish roster overlap and checked cursor scopes",()=>
        {
            string line=Prompt().Split('\n').Single(s=>s.Contains("battle:<battleId>:roster")).TrimEnd('\r');
            Assert(TurnToolCatalog.AllSpecs["view_panel"].Cardinality==ToolCardinalityKind.ReadOnlyInspection &&
                line.Contains("view_panel(tab=\"military\",targetId=\"battle:<battleId>:roster\")") &&
                line.Contains("may list own IDs and visible contacts") &&
                line.Contains("For contacts alone try `battle:<battleId>:targets`"),
                "The prompt must allow a partial roster and a focused contact read.");
            Assert(line.Contains("In your ContenderRound, replace `:roster` with") &&
                line.Contains("`:unit:<battleUnitId>:moves` or `:unit:<battleUnitId>:targets` for your acting unit") &&
                line.Contains("`:attacks:<x>:<y>` for a visible cell") &&
                line.Contains("`battle:<battleId>:unit:<battleUnitId>:<x>:<y>`"),
                "Unit, contact and single-cell reads must use distinct selectors in the acting round.");
            Assert(line.Length<=538,"The tactical guidance exceeds its previous character budget.");
        });

        run("R291 focused battle reads retain cursor, refresh and phase guards",()=>
        {
            string line=Prompt().Split('\n').Single(s=>s.Contains("battle:<battleId>:roster"));
            Assert(line.Contains("Use only cursor-confirmed cell actions, including `move_attack`.") &&
                line.Contains("Refresh after each order.") &&
                line.Contains("Deployment and combat have separate end commands."),
                "A contact, range or unconfirmed cursor must not grant permission to act.");
            var actions=Schema("battle_command")["function"]!["parameters"]!["properties"]!["action"]!["enum"]!
                .AsArray().Select(x=>x!.GetValue<string>()).ToArray();
            Assert(actions.Contains("move_attack") && actions.Contains("end_deployment") && actions.Contains("end_round"),
                "The tactical prompt no longer matches the registered action names.");
        });
    }
}
