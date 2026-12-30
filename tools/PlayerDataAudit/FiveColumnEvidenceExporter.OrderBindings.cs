using System.Globalization;
using System.Text.Json;

public static partial class FiveColumnEvidenceExporter
{
    private sealed partial class OpeningEvidence
    {
        private static bool Missing(JsonElement o,string name) =>
            !o.TryGetProperty(name,out var e) || e.ValueKind==JsonValueKind.Null;
        private static bool Paid(JsonElement o,string name) => o.TryGetProperty(name,out var amount) &&
            amount.ValueKind==JsonValueKind.Number && amount.TryGetDecimal(out var n) && n>=0;
        private static string Parameter(JsonElement obj,string name) =>
            obj.TryGetProperty(name,out var e) && e.ValueKind==JsonValueKind.Number ?
                e.GetRawText() : ReadOptString(obj,name);

        private static bool MatchPurchase(RunParsedState entry, JsonElement action,JsonElement p,
            JsonElement args,ToolCallIndexEntry tool,int turn,int seat)
        {
            if (tool.ToolName!="develop_deposit" || ReadOptString(args,"op")!="buyout" ||
                ReadOptString(action,"ActionId")!=tool.Id || ReadOptString(action,"ActionType")!="buyout_available_construction" ||
                !action.TryGetProperty("ObservedBuyout",out var observed) || observed.ValueKind!=JsonValueKind.Object ||
                ReadOptString(action,"OrderType")!="OrderBuyoutAvailableConstruction" ||
                ReadOptString(observed,"OrderType")!="OrderBuyoutAvailableConstruction" ||
                ReadOptString(observed,"ActionId")!=tool.Id || ReadOptString(observed,"GameId")!=entry.GameId ||
                ReadOptString(observed,"LoadId")!=entry.LoadId || ReadOptInt(observed,"ViewerEmpireIndex")!=seat ||
                ReadOptInt(observed,"Turn")!=turn || Id(observed,"ConstructionId")=="" ||
                ReadOptBool(observed,"HasBeenBoughtOut")!=true || ReadOptBool(observed,"Completed")!=true ||
                ReadOptString(observed,"FailureFlags")!="None" || !Missing(observed,"Project") ||
                !Missing(observed,"PopulationInvested") || !Paid(observed,"MoneyPaidExact") ||
                !Paid(observed,"InfluencePaidExact"))return false;
            string currency=ReadOptString(args,"currency"), city=Parameter(args,"cityId"), item=ReadOptString(args,"item");
            return currency is "Influence" or "Money" && ReadOptString(p,"currency")==currency &&
                ReadOptString(observed,"OrderCurrencyType")==currency && ReadOptString(observed,"HasBeenBuyWith")==currency &&
                city.Length>0 && ReadOptString(p,"settlementGuid")==city && Id(observed,"SettlementGuid")==city &&
                !string.IsNullOrWhiteSpace(item) && ReadOptString(p,"constructibleName")==item &&
                ReadOptString(observed,"DefinitionName")==item &&
                ReadOptInt(observed,"TileIndex") is int tile && tile>=0 &&
                ReadOptString(p,"tileIndex")==tile.ToString(CultureInfo.InvariantCulture);
        }

        private static bool MatchBattle(string kind,string order,JsonElement p,JsonElement args)
        {
            string id=Parameter(args,"battleId"), op=ReadOptString(args,"action");
            if (id.Length==0 || ReadOptString(p,"battleGuid")!=id) return false;
            if (kind!="battle_tactical")
                return (op,kind,order) is
                    ("confirm","confirm_battle","OrderBattleConfirmation") or
                    ("instant","instant_resolve_battle","OrderBattleSetInstantResolve") or
                    ("retreat","retreat_battle","OrderBattleRetreat") or
                    ("surrender","battle_surrender","OrderBattleSurrender");
            if (op!=ReadOptString(p,"operation"))return false;
            if (op is not ("end_deployment" or "end_round") &&
                (Parameter(args,"battleUnitId").Length==0 ||
                Parameter(args,"battleUnitId")!=ReadOptString(p,"battleUnitGuid")))return false;
            return (op,order) is ("move_unit","OrderBattleMove") or
                ("attack_unit" or "attack_district","OrderBattleAttack") or
                ("move_attack" or "move_attack_district","OrderBattleMoveAndAttack") or
                ("swap_units","OrderBattleMoveSwap") or ("end_unit","OrderBattleEndUnitRound") or
                ("reorder_reserve","OrderBattleChangeReserveUnitOrder") or
                ("deploy_reserve","OrderBattleUnitConfirmDeployment") or
                ("end_deployment","OrderBattleEndDeployment") or ("end_round","OrderBattleEndRound");
        }

        private static bool MatchesCue(RunParsedState entry,JsonElement action,JsonElement p,
            JsonElement args,ToolCallIndexEntry tool,Cue cue,bool payment,int turn,int seat,int openingFrame,int validationFrame)
        {
            if (!cue.Enabled || cue.Id.Length==0) return false;
            switch(cue.Tool)
            {
                case "develop_deposit":
                    return payment && cue.Price.HasValue && ReadOptString(p,"currency")=="Influence" &&
                        action.GetProperty("ObservedBuyout").GetProperty("InfluencePaidExact").GetDecimal()==cue.Price.Value &&
                        ReadOptString(p,"settlementGuid")==cue.Id && ReadOptString(p,"constructibleName")==cue.Item &&
                        ReadOptString(p,"tileIndex")==cue.Tile?.ToString(CultureInfo.InvariantCulture) &&
                        ReadOptInt(args,"x")==cue.X && ReadOptInt(args,"y")==cue.Y;
                case "city_queue":
                    // Moving or removing an existing queue entry says nothing about permission to produce.
                    return ReadOptString(action,"ActionType")=="enqueue_construction" &&
                        ReadOptString(action,"OrderType")=="OrderEnqueueConstructible" &&
                        ReadOptString(action,"ActionId")==tool.Id+"_0" &&
                        ReadOptString(p,"settlementGuid")==cue.Id && Parameter(args,"cityId")==cue.Id &&
                        ReadOptString(args,"item").Length>0 && ReadOptString(args,"item")==ReadOptString(p,"constructibleName") &&
                        (ReadOptString(args,"op"),ReadOptString(p,"atTop")) is ("add","false") or ("top","true");
                case "battle_command":
                    // A later deployment or assault on the same battle does not certify the opening phase.
                    var obs=tool.Observation;
                    return ReadOptString(action,"ActionId")==tool.Id &&
                        ReadOptString(p,"battleGuid")==cue.Id && obs.ValueKind==JsonValueKind.Object &&
                        ReadOptString(obs,"GameId")==entry.GameId && ReadOptString(obs,"LoadId")==entry.LoadId &&
                        ReadOptInt(obs,"Turn")==turn && ReadOptInt(obs,"EmpireIndex")==seat &&
                        ReadOptInt(obs,"InputFrame") is int frame && frame>=openingFrame && frame<=validationFrame &&
                        obs.TryGetProperty("ActionIds",out var ids) && ids.ValueKind==JsonValueKind.Array &&
                        ids.GetArrayLength()==1 && ids[0].ValueKind==JsonValueKind.String && ids[0].GetString()==tool.Id &&
                        obs.TryGetProperty("Input",out var input) &&
                        Rows(input,"Selections").Take(2).ToArray() is [var choice] &&
                        choice.TryGetProperty("OwnBattle",out var battle) && battle.ValueKind==JsonValueKind.Object &&
                        Id(battle,"BattleGuid")==cue.Id && ReadOptString(battle,"BattleState")==cue.Phase &&
                        ReadOptInt(battle,"EmpireIndex")==seat && ReadOptBool(battle,"OwnContenderVerified")==true &&
                        ReadOptBool(battle,"IsFinished")==false &&
                        (ReadOptString(action,"ActionType")!="battle_tactical" || ReadOptString(p,"phase")==cue.Phase);
                default: return false;
            }
        }
    }
}
