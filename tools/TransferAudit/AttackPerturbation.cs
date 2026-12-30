using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    bool perturbAttacks;
    readonly List<string> missedAttacks=new();
    int attackControls;
    void PerturbAttack(ActionWitness w,J proof)
    {
        J Change(J source,Action<JsonNode> edit){
            var node=JsonNode.Parse(source.GetRawText())!;edit(node);return JsonSerializer.SerializeToElement(node);
        }
        void Invalid(string label,ActionWitness row,J ticket){
            int start=checks.Count;
            ManualAttack(row,ticket);
            attackControls++;
            if(!checks.Skip(start).Any(c=>c.Status=="Mismatch"))missedAttacks.Add($"{row.T}/{row.Seat}/{row.Round}/{label}");
            checks.RemoveRange(start,checks.Count-start);
        }
        bool death=proof.P("ObservedTargetDeath").Known();
        var root=death?"ObservedTargetDeath":"ObservedTargetImpact";
        if(!proof.P(root).Known())return;
        void Receipt(string name,Action<JsonNode> edit)=>Invalid(name,w,Change(proof,n=>edit(n[root]!)));
        void Selection(string name,Action<JsonNode> edit)=>Receipt(name,n=>edit(n["Selection"]!));
        void Arg(string name,Action<JsonNode> edit)=>Invalid(name,w with {Args=Change(w.Args,edit)},proof);
        void EditedProof(string name,Action<JsonNode> edit)=>Invalid(name,w,Change(proof,edit));
        EditedProof("failure",n=>n["EngineFailureFlags"]=new JsonArray("Rejected"));
        EditedProof("timeout",n=>n["IsTimeout"]=true);
        EditedProof("post",n=>n["PostOrderResponseValue"]=0);
        EditedProof("type",n=>n["ActionType"]="move_army");
        EditedProof("erase",n=>n[root]=null);EditedProof("omitted",n=>n.AsObject().Remove(root));
        EditedProof("conflict",n=>n[death?"ObservedTargetImpact":"ObservedTargetDeath"]=new JsonObject());
        Receipt("id",n=>n["ActionId"]="other");Receipt("order",n=>n["OrderType"]="OrderBattleMove");
        Receipt("origin",n=>n["AttackOrigin"]=-1);Receipt("late",n=>n["ObservedAtFrame"]=w.Frame+1);
        Receipt("unit",n=>n["OwnUnitGuid"]=0);
        Selection("game",n=>n["GameId"]="other");Selection("load",n=>n["LoadId"]="other");
        Selection("seat",n=>n["Viewer"]=w.Seat+1);Selection("turn",n=>n["Turn"]=w.T+1);
        Selection("battle",n=>n["BattleGuid"]=0);Selection("phase",n=>n["Phase"]="Deployment");
        Selection("local-turn",n=>n["BattleTurn"]=-1);Selection("round",n=>n["Round"]=-1);
        Selection("own",n=>n["Unit"]=0);Selection("from",n=>n["From"]=-1);
        Selection("to",n=>n["To"]=-1);Selection("contact",n=>n["Target"]="visible:1:unknown");
        Selection("via",n=>n["PenultimateTileIndex"]=-1);
        Arg("action",n=>n["action"]="move_unit");Arg("unit-id",n=>n["battleUnitId"]="0");
        Arg("battle-id",n=>n["battleId"]="0");Arg("x",n=>n["x"]=-1);Arg("y",n=>n["y"]=-1);
        Invalid("body",w with {Body="Battle 0 verified."},proof);
        Invalid("duplicate",w with {Body=w.Body+"\n"+w.Body},proof);
        if(death){
            Receipt("death",n=>n["IsDead"]=false);
            Invalid("conflicting-amount",w with {Body=w.Body+" The selected contact's native damage ratio for this attack was 0."},proof);
        }
        else{
            Receipt("counter1",n=>n["PriorAttackCount"]=-1);Receipt("counter2",n=>n["PriorMoveAttackCount"]=-1);
            Receipt("start",n=>n["SelectionFrame"]=w.Frame+1);
            Receipt("amount",n=>n["PrimaryAttackDamage"]=987654321);
            Receipt("self",n=>n["OwnIsDead"]=!proof.P(root).B("OwnIsDead"));
        }
    }
}
