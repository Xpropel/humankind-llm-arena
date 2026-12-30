using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

public static partial class FiveColumnEvidenceExporter
{
    private static void CheckPilotBindings(string parent,string repo,string release)
    {
        const string game="pilot-game", load="pilot-load", key="pilot-test", receipt="89abcdef89abcdef89abcdef89abcdef";
        const string item="Extractor_Test";
        string run=CreateSyntheticRun(parent,key,game,load,release,new string('a',32),new string('b',32),new string('c',32),
            new[]{"m","m"},new[]{(1,9,1)},"",false,false,false,false,false);
        string dir=Path.Combine(run,"turns","turn_0009","empire_1");
        string ctrl=Directory.CreateDirectory(Path.Combine(run,"operator_control")).FullName;
        File.Delete(Path.Combine(dir,"call_02_request.json"));
        string Hash(byte[] raw)=>Convert.ToHexString(SHA256.HashData(raw));
        var cases=new[]{"valid","wrong-seat","wrong-hash","wrong-view","broken-chain","wrong-receipt","wrong-round","unoffered",
            "missing-digest","duplicate-sequence","wrong-arg","missing-payment","wrong-payment","wrong-city","wrong-tile",
            "wrong-item","wrong-order","wrong-action","wrong-load","wrong-viewer","wrong-amount","changed-price","no-price","bad-native",
            "wrong-frame","money","unaffordable","unknown","blocked","mismatch-count","failed-call","wrong-model",
            "battle","wrong-battle","wrong-phase","wrong-native-order","wrong-sequence","duplicate-tool",
            "missing-view","wrong-cue","missing-receipt","reused-id","coherent-zero","wrong-status","wrong-battle-seat","bad-afford-text"};
        foreach (string variant in cases)
        {
            bool provenDeposit=variant is "valid" or "coherent-zero" or "reused-id";
            bool battle=variant is "wrong-battle-seat" or "battle" or "wrong-battle" or "wrong-phase" or "wrong-native-order";
            string name=battle?"battle_command":"develop_deposit";
            string currency=variant=="money"?"Money":"Influence";
            bool allowed=variant!="blocked";
            bool? affordable=variant=="unknown"?null:variant!="unaffordable";
            var view=new
            {
                Meta=new{GameId=game,LoadId=load,Turn=9,EmpireIndex=1,SandboxFrame=73,BridgeVersion=release,IsAlive=true,
                    WorldWidth=10,WorldHeight=4},
                UnavailableSections=Array.Empty<string>(),
                Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{new{TileIndex=19,Column=9,Row=1,TerritoryIndex=3,VisibilityState="LiveVisible"}},
                    ExploredTerritories=new[]{new{TerritoryIndex=3,OwnerEmpireIndex=1,SettlementGuid=81}}},
                Military=new{ActiveBattles=new[]{new{BattleGuid=77,BattleState="ContenderRound",IsFinished=false,AttackerEmpireIndex=1,
                    DefenderEmpireIndex=0,ViewerTurn=new{EmpireIndex=1,OwnContenderVerified=true,BattleState="ContenderRound"}}}},
                Settlements=new[]{new{SettlementGuid=81,Status="City",CityFlags=variant is "blocked" or "unaffordable" ? "None" : "Captured",IsAbleToProduce=false,
                    DepositDevelopmentOptions=new[]{new{TileIndex=19,Column=9,Row=1,DepositIndex=2,TerritoryIndex=3,
                        ExtractorDefinitionName=item,AlreadyExtracted=false,CanBuyWithInfluence=allowed,CanAffordInfluence=affordable,
                        CanBuyWithMoney=true,CanAffordMoney=true,
                        InfluenceTotalExact=variant=="no-price"?null:variant=="changed-price"?130m:variant=="coherent-zero"?0m:(decimal?)120m}}}}
            };
            byte[] raw=JsonSerializer.SerializeToUtf8Bytes(view);
            using (var file=File.Create(Path.Combine(dir,"human_view.json.gz")))
            using (var zip=new GZipStream(file,CompressionLevel.Fastest)) zip.Write(raw);
            File.WriteAllBytes(Path.Combine(ctrl,"turn_0009.json"),JsonSerializer.SerializeToUtf8Bytes(new
            {
                Schema=1,Mode="IndependentPlayerOpening",RunId=key,GameId=game,LoadId=load,Turn=9,SandboxFrame=73,
                ArchiveSeatSha256=new[]{new{Seat=1,Sha256=variant=="wrong-view"?GenesisHash:Hash(raw)}}
            }));
            string afford=affordable switch {true=>"yes",false=>"no",_=>"unknown"};
            string buy=allowed?"allowed":"blocked";
            string text="observation\n[Opening observations T9 E1 F73. Check current options before acting.]\n"+
                "Battle 77 phase ContenderRound.\nCaptured city 81 production unavailable.\n"+
                $"City 81 deposit tile 19 influence buyout rule {buy}, affordable {afford}.\n";
            if(variant=="bad-afford-text")text=text.Replace("affordable yes","affordable no",StringComparison.Ordinal);
            if(variant=="wrong-cue")text=text.Replace("tile 19","tile 20",StringComparison.Ordinal);
            var payload=JsonSerializer.SerializeToUtf8Bytes(new{stream=false,model="m",
                tools=new[]{new{type="function",function=new{name=variant=="unoffered"?"map_hex":name}}},
                messages=new[]{new{role="user",content=text}}});
            File.WriteAllBytes(Path.Combine(dir,"call_01_request.json"),payload);
            string args=battle?"""{"action":"end_round","battleId":"77"}""":
                JsonSerializer.Serialize(new{op="buyout",currency,cityId="81",item,x=9,y=1});
            var llm=new
            {
                RequestSha256=variant=="wrong-hash"?GenesisHash:Hash(payload),CallSequence=1,Turn=9,
                EmpireIndex=variant=="wrong-seat"?0:1,Round=1,PhaseKind="Interactive",SubPhaseIndex=1,
                RequestedModel="m",ServedModel=variant=="wrong-model"?"z":"m",StreamRequested=false,SseChunkCount=0,
                WireMatches=true,HttpStatusCode=200,Succeeded=variant!="failed-call",ParseSucceeded=true,
                ReturnedToolDigests=variant=="missing-digest"?Array.Empty<string>():new[]{ToolDigest("tc",name,args)}
            };
            string record=JsonSerializer.Serialize(llm)+"\n";
            File.WriteAllText(Path.Combine(run,"llm_calls.jsonl"),variant=="duplicate-sequence"?record+record:record);
            var observation=new{GameId=game,LoadId=load,Turn=9,EmpireIndex=1,InputFrame=74,ActionIds=new[]{"tc"},
                Input=new{Selections=new[]{new{OwnBattle=new{BattleGuid=77,EmpireIndex=variant=="wrong-battle-seat"?0:1,OwnContenderVerified=true,
                    IsFinished=false,BattleState=variant=="wrong-phase"?"Deployment":"ContenderRound"}}}}};
            string tool=JsonSerializer.Serialize(new{Turn=9,EmpireIndex=1,Round=1,ToolName=name,ToolCallId="tc",
                ProviderCallSequence=variant=="wrong-sequence"?2:1,ArgumentsJson=variant=="wrong-arg"?"{}":args,
                ReceiptId=variant=="missing-receipt"?"":receipt,Succeeded=true,PendingVerification=false,VerifiedActions=1,
                Observation=observation,OrderRows=variant=="mismatch-count"?2:1})+"\n";
            if (variant=="reused-id")
            {
                // The same provider ID in a later round is not the receipt of the first command.
                byte[] next=JsonSerializer.SerializeToUtf8Bytes(new{model="m",stream=false,
                    tools=new[]{new{type="function",function=new{name="map_hex"}}},
                    messages=new[]{new{role="user",content="next"}}});
                File.WriteAllBytes(Path.Combine(dir,"call_02_request.json"),next);
                File.AppendAllText(Path.Combine(run,"llm_calls.jsonl"),JsonSerializer.Serialize(new
                {
                    RequestSha256=Hash(next),CallSequence=2,Turn=9,EmpireIndex=1,Round=2,PhaseKind="Interactive",
                    SubPhaseIndex=1,RequestedModel="m",ServedModel="m",StreamRequested=false,SseChunkCount=0,
                    WireMatches=true,HttpStatusCode=200,Succeeded=true,ParseSucceeded=true,
                    ReturnedToolDigests=new[]{ToolDigest("tc","map_hex","{}")}
                })+"\n");
                tool+=JsonSerializer.Serialize(new{Turn=9,EmpireIndex=1,Round=2,ToolName="map_hex",ToolCallId="tc",
                    ProviderCallSequence=2,ArgumentsJson="{}",Succeeded=true,PendingVerification=false,VerifiedActions=0,OrderRows=0})+"\n";
            }
            else File.Delete(Path.Combine(dir,"call_02_request.json"));
            File.WriteAllText(Path.Combine(run,"tool_calls.jsonl"),variant=="duplicate-tool"?tool+tool:tool);

            var payment=new{
                ActionId="tc",GameId=game,LoadId=variant=="wrong-load"?"stale":load,
                ViewerEmpireIndex=variant=="wrong-viewer"?0:1,Turn=9,SettlementGuid=variant=="wrong-city"?82:81,
                ConstructionId=900,DefinitionName=variant=="wrong-item"?"another":item,TileIndex=variant=="wrong-tile"?17:19,
                OrderType="OrderBuyoutAvailableConstruction",OrderCurrencyType=variant=="wrong-payment"?"Money":currency,
                HasBeenBuyWith=currency,MoneyPaidExact=0m,InfluencePaidExact=variant=="missing-payment"?null:
                    variant=="wrong-amount"?-1m:variant=="coherent-zero"?0m:(decimal?)120m,HasBeenBoughtOut=true,Completed=true,FailureFlags="None"
            };
            var action=new{
                Turn=9,EmpireIndex=1,Round=variant=="wrong-round"?2:1,SubPhaseIndex=1,PhaseKind="Interactive",
                ReceiptId=variant=="wrong-receipt"?"different":receipt,ActionId="tc",ToolCallId="tc",
                Succeeded=variant!="wrong-status",Outcome="Applied",IsTimeout=false,PostOrderResponse="Valid",OrderResponse="Valid",
                PostOrderResponseValue=variant=="bad-native"?2:1,ValidationFrame=variant=="wrong-frame"?72:75,
                OrderType=battle?(variant=="wrong-native-order"?"OrderBattleAttack":"OrderBattleEndRound"):
                    (variant=="wrong-order"?"OrderBuyoutConstructionAt":"OrderBuyoutAvailableConstruction"),
                ActionType=battle?"battle_tactical":(variant=="wrong-action"?"enqueue_construction":"buyout_available_construction"),
                Parameters=battle?(object)new{battleGuid=variant=="wrong-battle"?"76":"77",operation="end_round",phase="ContenderRound"}:
                    new{settlementGuid="81",tileIndex="19",constructibleName=item,currency},
                ObservedBuyout=battle||variant=="missing-view"?null:payment,
                confirmedFields=new[]{"DepositDevelopmentOptionDto.CanBuyWithInfluence","BattleCompleteState.BattleState"},
                PrevHash=GenesisHash
            };
            var json=JsonSerializer.SerializeToElement(action);
            var dict=json.EnumerateObject().ToDictionary(f=>f.Name,f=>f.Value);
            dict["Hash"]=JsonSerializer.SerializeToElement(variant=="broken-chain"?GenesisHash:ComputeCanonicalHashExcluding(json,"Hash"));
            File.WriteAllText(Path.Combine(run,"action_audit.jsonl"),JsonSerializer.Serialize(dict)+"\n");
            var report=BuildReport(new[]{run},repo);
            var field=report.FieldLedger.Single(x=>x.Model=="DepositDevelopmentOptionDto" && x.Field=="CanBuyWithInfluence");
            var cost=report.FieldLedger.Single(x=>x.Model=="DepositDevelopmentOptionDto" && x.Field=="CanAffordInfluence");
            var phase=report.FieldLedger.Single(x=>x.Model=="BattleCompleteState" && x.Field=="BattleState");
            bool bound=variant is not ("wrong-seat" or "wrong-hash" or "wrong-view" or "duplicate-sequence" or
                "failed-call" or "wrong-model");
            if(field.Col3_ModelReceivedInPromptOrTool!=(bound && variant is not ("wrong-cue" or "bad-afford-text")) ||
                cost.Col3_ModelReceivedInPromptOrTool!=(bound && variant is not ("unknown" or "wrong-cue" or "bad-afford-text")) ||
                phase.Col3_ModelReceivedInPromptOrTool!=bound ||
                field.Col4_ToolSelectable!=(bound && !battle && variant is not ("unoffered" or "wrong-cue" or "bad-afford-text")) ||
                phase.Col4_ToolSelectable!=(bound && battle) ||
                report.FieldLedger.Any(x=>x.Model=="SettlementCompleteState" && x.Field=="IsAbleToProduce" && x.Col4_ToolSelectable) ||
                field.Col5_OrderAndResultAligned!=provenDeposit || cost.Col5_OrderAndResultAligned!=provenDeposit ||
                phase.Col5_OrderAndResultAligned!=(variant=="battle") ||
                provenDeposit && field.Col5FirstWitness?.CallSequence!=1 ||
                variant=="broken-chain" && report.OrderLedger.Any(o=>o.Col5_OrderAndResultAligned))
                throw new InvalidDataException($"Pilot binding failed for {variant}. Deposit={field.Col3WireHits}/{field.Col4_ToolSelectable}/{field.Col5ReceiptHits}, battle={phase.Col3WireHits}/{phase.Col4_ToolSelectable}/{phase.Col5ReceiptHits}.");
        }
        Console.WriteLine($"FiveColumnEvidenceExporter matched {cases.Length} opening, wire and payment cases.");
    }
}
