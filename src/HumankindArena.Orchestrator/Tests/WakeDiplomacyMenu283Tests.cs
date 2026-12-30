using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunWakeDiplomacyMenu283(Action<string,Action> run,Func<int,int,string,EmpireCompleteHumanView> make)
    {
        const string tool="diplomacy";
        static DiplomaticActionOptionDto Button(string name)=>new(){Action=name,FailureFlags="None",CanAfford=true,IsAvailable=true};
        static MajorDiplomaticRelationDto Add(EmpireCompleteHumanView v,int e,params string[] names)
        {
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=e,IsAlive=true});
            var row=new MajorDiplomaticRelationDto{OtherEmpireIndex=e,OtherIsAlive=true,IsFullyKnown=true,
                DiplomaticState="Peace",IsAtWar=false,AvailableActions=names.Select(Button).ToList()};
            v.Diplomacy.MajorRelations.Add(row);
            return row;
        }
        EmpireCompleteHumanView Offered()
        {
            var v=make(2,36,"Proposed");
            Add(v,0,"BreakCulturalAgreement","BreakEconomicalAgreement","BreakInformationAgreement","BreakMilitaryAgreement",
                "DeclareEndOfAlliance","StartToFillGiftProposition","ProposeMilitaryAgreement");
            return v;
        }
        static bool Can(EmpireCompleteHumanView v,int peer,string name)
        {
            var args=new Dictionary<string,string>{{"empireId",peer.ToString()},{"action",name}};
            return PlayerReplyScope.Allows(TurnToolCatalog.AllSpecs["diplomacy"],args,v) &&
                SimulationOrderToolHandler.TranslateToBridgeCommand("choice","diplomacy",args,v).Cmd!=null;
        }
        // Local serialization only, through the session's real palette and quota layer.
        static JsonElement Wire(EmpireCompleteHumanView v,bool replies=true)
        {
            var menu=EmpireTurnToolSession.PlayerPalette(v,new HashSet<string>(),manual:true,replies:replies);
            var final=SessionQuotaMenu.Show(menu,new Dictionary<string,int>());
            var profile=new LlmEndpointProfile{ProviderName="XS",Model="deepseek-v4.1-flash-1214",ReasoningEffort="max",
                MaxOutputTokens=393216,RequireServedModelMatch=true,Stream=false,ParallelToolCalls=true};
            List<LlmChatMessage> messages=[new(){Role="system",Content="Synthetic"},new(){Role="user",Content="Choices"}];
            using var doc=JsonDocument.Parse(OpenAiStreamingClient.BuildChatCompletionsPayloadJson(
                profile,messages,false,final.OpenAiTools,"auto",true));
            var tools=doc.RootElement.GetProperty("tools");
            Assert(tools.EnumerateArray().Select(t=>t.GetProperty("function").GetProperty("name").GetString())
                .SequenceEqual(final.ActiveToolNames),"Tool and name alignment changed.");
            return tools.Clone();
        }
        static JsonElement Fn(JsonElement tools)=>tools.EnumerateArray().Select(t=>t.GetProperty("function"))
            .Single(t=>t.GetProperty("name").GetString()=="diplomacy");
        static JsonElement Fields(JsonElement fn)=>fn.GetProperty("parameters").GetProperty("properties");
        static string[] Actions(JsonElement fn)=>Fields(fn).GetProperty("action").GetProperty("enum").EnumerateArray()
            .Select(x=>x.GetString()!).ToArray();
        static int[] Peers(JsonElement fn)=>Fields(fn).GetProperty("empireId").GetProperty("enum").EnumerateArray()
            .Select(x=>x.GetInt32()).ToArray();

        run("R283 treaty wake sends two choices instead of nine and leaves the ordinary catalog intact",()=>{
            var v=Offered();
            var original=Fn(Wire(v,false));var actual=Fn(Wire(v));
            Assert(Actions(original).Length==9 && Actions(original).Contains("OpenGift") &&
                Actions(actual).SequenceEqual(["SignTreaty","IgnoreTreaty"]) && Peers(actual).SequenceEqual([1]),
                "A strategic verb or an unrelated partner survived.");
            var json=actual.GetRawText();
            Assert(Fields(actual).EnumerateObject().Count()==2 && actual.GetProperty("parameters").GetProperty("required")
                .EnumerateArray().Select(x=>x.GetString()).SequenceEqual(["empireId","action"]) &&
                json.Contains("T38 E2 F36") && json.Contains("E1 SignTreaty/IgnoreTreaty") &&
                !json.Contains("Gift") && !json.Contains("currency") && !json.Contains("ProposeMilitaryAgreement"),
                "Gift editor, misleading description or lost required arguments.");
            Assert(Can(v,1,"SignTreaty") && Can(v,1,"IgnoreTreaty") && !Can(v,1,"CounterTreaty") &&
                !Can(v,0,"OpenGift") && !Can(v,0,"DeclareEndOfAlliance"),"A notice must not expand dispatch.");
            Assert(Encoding.UTF8.GetByteCount(json)<Encoding.UTF8.GetByteCount(original.GetRawText()) &&
                Fn(Wire(v,false)).GetRawText()==original.GetRawText() &&
                JsonSerializer.Serialize(TurnToolCatalog.AllSpecs.Values.Select(s=>s.OpenAiDefinition).ToList()).Length<=52_000,
                "A shared definition or the schema budget changed.");
        });
        run("R283 consecutive wake requests rebuild the exact peer and do not mutate the first JSON",()=>{
            var v=make(1,53,"Proposed");var r=v.Diplomacy.MajorRelations.Single();
            var t=r.PendingTreatyPropositions.Single();
            t.InitiatorEmpireIndex=r.Conflict.Treaty.InitiatorEmpireIndex=2;
            t.SignerEmpireIndex=r.Conflict.Treaty.SignerEmpireIndex=1;
            r.AvailableActions=[Button("SignTreaty"),Button("IgnoreTreaty"),Button("BreakMilitaryAgreement")];
            Add(v,0,"StartToFillGiftProposition","DeclareEndOfAlliance");
            var first=Fn(Wire(v));
            v.Meta.SandboxFrame++;v.Meta.SeatObservationSequence++;v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddSeconds(1);
            var second=Fn(Wire(v));
            Assert(first.GetRawText().Contains("E1 F53") && second.GetRawText().Contains("E1 F54") &&
                new[]{first,second}.All(fn=>Peers(fn).SequenceEqual([2]) &&
                    Actions(fn).SequenceEqual(["SignTreaty","IgnoreTreaty"])),"Wrong partner or stale request.");
            r.AvailableActions[1].IsAvailable=false;
            Assert(Actions(Fn(Wire(v))).SequenceEqual(["SignTreaty"]) && !Can(v,2,"IgnoreTreaty") &&
                Actions(first).Length==2,"A later selection changed a previous menu or retained an obsolete row.");
        });
        run("R283 treaty choices follow signer, counter terms, affordability and current rows",()=>{
            var v=Offered();var r=v.Diplomacy.MajorRelations[0];
            r.AvailableActions[0].CanAfford=false;
            Assert(Actions(Fn(Wire(v))).SequenceEqual(["IgnoreTreaty"]),"A disabled signature suppressed refusal.");
            r.AvailableActions[0].CanAfford=true;r.AvailableActions[1].FailureFlags="WrongTreatyStatus";
            Assert(Actions(Fn(Wire(v))).SequenceEqual(["SignTreaty"]),"A blocked refusal suppressed signing.");
            r.AvailableActions[1].FailureFlags="None";
            var offer=r.PendingTreatyPropositions.Single();var mirror=r.Conflict.Treaty;
            r.DiplomaticState=r.Conflict.RelationState=r.Conflict.EffectiveState="Peace";r.IsAtWar=false;
            r.WarStartingTurn=r.WarInitiatorEmpireIndex=-1;v.Diplomacy.NumberOfWars=0;
            offer.TreatyType=mirror.Category="Alliance";
            r.AvailableActions[2]=Button("CounterTreaty");r.AvailableActions.Add(Button("InsultTreaty"));
            string[] answers=["SignTreaty","IgnoreTreaty","CounterTreaty","InsultTreaty"];
            Assert(Actions(Fn(Wire(v))).SequenceEqual(answers) && answers.All(a=>Can(v,1,a)),
                "A live counter or insult was dropped.");
            offer.PropositionStatus=mirror.Status="Countered";offer.InitiatorEmpireIndex=mirror.InitiatorEmpireIndex=2;
            Assert(Actions(Fn(Wire(v))).SequenceEqual(["IgnoreTreaty","InsultTreaty"]) &&
                !Can(v,1,"CounterTreaty") && !Can(v,1,"SignTreaty"),"Unpriced signing or second counter advertised.");
            offer.Bribe=mirror.Bribe=10;offer.BribeExact=mirror.BribeExact=10;
            Assert(Actions(Fn(Wire(v))).SequenceEqual(["SignTreaty","IgnoreTreaty","InsultTreaty"]) &&
                Can(v,1,"SignTreaty"),"A reviewable counter lost signing.");
            var outgoing=make(1,40,"Proposed");
            Add(outgoing,0,"DeclareEndOfAlliance");
            Assert(!Wire(outgoing).EnumerateArray().Any(x=>x.GetProperty("function").GetProperty("name").GetString()==tool),
                "A sender was invited to answer its own offer.");
        });
        run("R283 treaty wake preserves other contacts' agreement, posted gift and enforced demand replies",()=>{
            var v=Offered();var peer=v.Diplomacy.MajorRelations[1];
            peer.AvailableActions.AddRange(new[]{"AcceptGift","RefuseGift","AcceptDemands","RefuseDemands",
                "StallForTime","WithdrawDemands"}.Select(Button));
            v.Diplomacy.PendingGifts=[new(){InitiatorEmpireIndex=0,OtherEmpireIndex=2,IsInitiator=false,
                ProposedAtTurn=38,Status="Proposed",MoneyExact=25,MoneyCurrent=25,InfluenceExact=0,InfluenceCurrent=0,
                Review=new string('C',64)}];
            v.Meta.MandatoryTurnBlockers.Add(new(){Category="EnforcedDemand",ReferenceId="0"});
            var claim=new DemandDto{InitiatorEmpireIndex=0,TargetEmpireIndex=2,Status="Valid",TurnCreated=38,
                GrievanceType="Disagreement",TargetGainType="Money",MoneyValue=35,MoneyValueExact=35,GrievanceCount=1};
            Assert(DemandIdentity.Bind(v.Meta,claim,7,"fixture"),"Invalid demand fixture.");
            v.Diplomacy.Demands=[claim];
            var third=Add(v,3,"SignAgreement","IgnoreAgreement","CounterAgreement","InsultAgreement");
            third.PendingAgreementProposition=new(){Category="Military",Status="Proposed",TurnProposed=38,
                InitiatorEmpireIndex=3,SignerEmpireIndex=2};
            var expected=new Dictionary<int,string[]>{
                [0]=["AcceptGift","RefuseGift","AcceptDemands","RefuseDemands"],
                [1]=["SignTreaty","IgnoreTreaty"],[3]=["SignAgreement","IgnoreAgreement","CounterAgreement","InsultAgreement"]};
            var fn=Fn(Wire(v));var verbs=Actions(fn);var text=Fields(fn).GetProperty("action").GetProperty("description").GetString()!;
            Assert(Peers(fn).SequenceEqual([0,1,3]) && verbs.Length==10 &&
                verbs.ToHashSet().SetEquals(expected.Values.SelectMany(x=>x)) &&
                !fn.GetRawText().Contains(new string('C',64)) && !fn.GetRawText().Contains(claim.IncomingReference!),
                "A legal family was lost, duplicated or exposed private fields.");
            foreach(var (id,options) in expected)
                Assert(text.Contains($"E{id} {string.Join("/",options)}.") &&
                    verbs.All(a=>Can(v,id,a)==options.Contains(a)),"An action crossed partners.");
            Assert(!Can(v,0,"StallForTime") && !Can(v,0,"WithdrawDemands") &&
                !Can(v,1,"SignAgreement") && !Can(v,3,"SignTreaty"),"Mixed reply widened authority.");
            string Dossier(int id)=>(string)typeof(TurnPromptAssembler).GetMethod("BuildWakeUpPeerDiplomacyDossier",
                System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!.Invoke(null,new object[]{v,id})!;
            string[] Shown(int id)=>Dossier(id).Split('\n').Single(x=>x.Contains("Available Reply Actions"))
                .Split("**Available Reply Actions**: ")[1].Split("; ").Select(x=>x.Split('`')[1]).ToArray();
            foreach(var (id,options) in expected)
                Assert(Shown(id).ToHashSet().SetEquals(options),"Dossier reply list differs from this peer's menu.");
            var embassy=string.Join("\n",EnginePanelInspector.FormatPerEmpireDemandsLines(v,peer));
            Assert(embassy.Contains("`StallForTime` is currently available.") && Dossier(0).Contains("Stall=outside this reply") &&
                !Dossier(0).Contains("`StallForTime` is currently available."),"An ordinary button was offered during the wake.");
            v.Meta.MandatoryTurnBlockers.Clear();
            Assert(Shown(0).ToHashSet().SetEquals(["AcceptGift","RefuseGift"]) && !Can(v,0,"AcceptDemands") &&
                Dossier(0).Contains("Accept=outside this reply") && Dossier(0).Contains("Demand#") &&
                !Actions(Fn(Wire(v))).Contains("AcceptDemands"),"An ordinary demand was advertised with a posted gift.");
            v.Meta.MandatoryTurnBlockers.Add(new(){Category="EnforcedDemand",ReferenceId="0"});
            v.Diplomacy.Demands.Clear();
            Assert(Shown(0).ToHashSet().SetEquals(["AcceptGift","RefuseGift"]) && !Can(v,0,"RefuseDemands") &&
                MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v).Single(x=>x.Category=="EnforcedDemand")
                    .ShortPromptLine.Contains("No reply confirmed available"),
                "An unbound claim invented a reply or removed the obligation.");
            v.Diplomacy.Demands=[claim];
            v.Diplomacy.MajorRelations[0].PendingTreatyPropositions.Clear();
            Assert(!Can(v,1,"IgnoreTreaty") && Can(v,3,"SignAgreement"),"A consumed offer survived a batch refresh.");
        });
        run("R283 one peer can require a treaty reply and a separate agreement reply",()=>{
            var v=make(2,53,"Proposed");var r=v.Diplomacy.MajorRelations.Single();
            var t=r.PendingTreatyPropositions.Single();
            r.DiplomaticState=r.Conflict.RelationState=r.Conflict.EffectiveState="Peace";r.IsAtWar=false;
            r.WarStartingTurn=r.WarInitiatorEmpireIndex=-1;v.Diplomacy.NumberOfWars=0;
            t.TreatyType=r.Conflict.Treaty.Category="Alliance";
            r.AvailableActions[0].DestinationState="Alliance";r.AvailableActions[1].DestinationState="Peace";
            var p=new DiplomaticPropositionDto{Category="Cultural",Status="Countered",InitiatorEmpireIndex=2,
                SignerEmpireIndex=2,TurnProposed=38};
            r.PendingAgreementProposition=r.Conflict.Agreement=p;
            r.AvailableActions.AddRange(new[]{"SignAgreement","IgnoreAgreement","CounterAgreement"}.Select(Button));
            Assert(Actions(Fn(Wire(v))).ToHashSet().SetEquals(["SignTreaty","IgnoreTreaty","IgnoreAgreement"]) &&
                Can(v,1,"SignTreaty") && Can(v,1,"IgnoreAgreement") && !Can(v,1,"SignAgreement"),
                "An unpriced agreement removed a treaty reply or borrowed its terms.");
            v.Economy.MoneyStock=100;v.Economy.MoneyStockExact=100;
            p.Bribe=8;p.BribeExact=8;
            Assert(Actions(Fn(Wire(v))).ToHashSet().SetEquals(["SignTreaty","IgnoreTreaty","SignAgreement","IgnoreAgreement"]) &&
                Can(v,1,"SignAgreement") && !Can(v,1,"CounterAgreement"),"Independent offers lost their reply directions.");
        });
        run("R283 agreement-only wake keeps the earlier specialized menu",()=>{
            var v=make(2,56,"");var r=v.Diplomacy.MajorRelations.Single();
            r.DiplomaticState=r.Conflict.RelationState=r.Conflict.EffectiveState="Peace";r.IsAtWar=false;
            r.WarStartingTurn=r.WarInitiatorEmpireIndex=-1;v.Diplomacy.NumberOfWars=0;
            r.PendingAgreementProposition=r.Conflict.Agreement=new(){Category="Military",Status="Proposed",TurnProposed=38,
                InitiatorEmpireIndex=1,SignerEmpireIndex=2};
            r.AvailableActions=[Button("SignAgreement"),Button("IgnoreAgreement"),Button("CounterAgreement"),Button("StartToFillGiftProposition")];
            foreach(var row in r.AvailableActions)row.InfluenceCostExact=0;
            var fn=Fn(Wire(v));
            Assert(fn.GetProperty("description").GetString()!.Contains("Answer the current agreement") &&
                Actions(fn).SequenceEqual(["SignAgreement","IgnoreAgreement","CounterAgreement"]),"Agreement-only path changed.");
        });
        run("R285 resolving the only treaty leaves the other contacts' exact reply pairs on the next wire",()=>{
            var v=Offered();
            var peer=v.Diplomacy.MajorRelations.Single(r=>r.OtherEmpireIndex==0);
            peer.AvailableActions.AddRange(new[]{"AcceptGift","RefuseGift","AcceptDemands","RefuseDemands",
                "StallForTime","WithdrawDemands"}.Select(Button));
            v.Diplomacy.PendingGifts=[new(){InitiatorEmpireIndex=0,OtherEmpireIndex=2,IsInitiator=false,
                ProposedAtTurn=38,Status="Proposed",MoneyExact=25,MoneyCurrent=25,InfluenceExact=0,InfluenceCurrent=0,
                Review=new string('C',64)}];
            var claim=new DemandDto{InitiatorEmpireIndex=0,TargetEmpireIndex=2,Status="Valid",TurnCreated=38,
                GrievanceType="Disagreement",TargetGainType="Money",MoneyValue=35,MoneyValueExact=35,GrievanceCount=1};
            Assert(DemandIdentity.Bind(v.Meta,claim,7,"fixture"),"Invalid claim.");
            v.Diplomacy.Demands=[claim];
            v.Meta.MandatoryTurnBlockers.Add(new(){Category="EnforcedDemand",ReferenceId="0"});
            var third=Add(v,3,"SignAgreement","IgnoreAgreement","CounterAgreement","InsultAgreement");
            third.PendingAgreementProposition=new(){Category="Military",Status="Proposed",TurnProposed=38,
                InitiatorEmpireIndex=3,SignerEmpireIndex=2};
            var first=Fn(Wire(v));
            var signed=v.Diplomacy.MajorRelations.Single(r=>r.OtherEmpireIndex==1);
            signed.PendingTreatyPropositions.Clear();signed.Conflict.Treaty=null;
            signed.DiplomaticState=signed.Conflict.RelationState=signed.Conflict.EffectiveState="Peace";
            signed.IsAtWar=false;signed.WarInitiatorEmpireIndex=signed.WarStartingTurn=-1;
            signed.TurnWhenStateBegun=v.Meta.Turn;v.Diplomacy.NumberOfWars=0;
            foreach(var a in signed.AvailableActions)a.IsAvailable=false;
            v.Meta.SandboxFrame++;v.Meta.SeatObservationSequence++;v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddSeconds(1);
            var ordinary=Fn(Wire(v,false));var wake=Fn(Wire(v));
            string labels=Fields(wake).GetProperty("action").GetProperty("description").GetString()!;
            string[] claims=["AcceptGift","RefuseGift","AcceptDemands","RefuseDemands"];
            string[] offers=["SignAgreement","IgnoreAgreement","CounterAgreement","InsultAgreement"];
            Assert(Peers(first).SequenceEqual([0,1,3]) && Actions(first).Contains("SignTreaty") &&
                Peers(wake).SequenceEqual([0,3]) && Actions(wake).ToHashSet().SetEquals(claims.Concat(offers)) &&
                labels.Contains("E0 "+string.Join("/",claims)+".") && labels.Contains("E3 "+string.Join("/",offers)+".") &&
                claims.All(a=>Can(v,0,a) && !Can(v,3,a)) && offers.All(a=>Can(v,3,a) && !Can(v,0,a)),
                "Selected partners or remaining replies changed after peace.");
            Assert(Fields(wake).EnumerateObject().Count()==2 && !wake.GetRawText().Contains("Gift flow") &&
                !wake.GetRawText().Contains(claim.IncomingReference!) && !wake.GetRawText().Contains(new string('C',64)) &&
                Actions(ordinary).Contains("OpenGift") && Actions(ordinary).Contains("StallForTime") &&
                Fn(Wire(v,false)).GetRawText()==ordinary.GetRawText() &&
                Encoding.UTF8.GetByteCount(wake.GetRawText())<Encoding.UTF8.GetByteCount(ordinary.GetRawText()),
                "Reply review leaked, ordinary catalog changed or schema grew.");
            third.PendingAgreementProposition=null;
            Assert(Peers(Fn(Wire(v))).SequenceEqual([0]) && Actions(Fn(Wire(v))).SequenceEqual(claims),
                "Posted gifts or enforced replies lost when the last agreement cleared.");
            v.Meta.MandatoryTurnBlockers.Clear();
            Assert(Actions(Fn(Wire(v))).SequenceEqual(["AcceptGift","RefuseGift"]) && !Can(v,0,"AcceptDemands"),
                "Ordinary demands or gift editors appeared during the gift reply.");
            v.Diplomacy.PendingGifts.Clear();
            v.Meta.MandatoryTurnBlockers.Add(new(){Category="EnforcedDemand",ReferenceId="0"});
            Assert(Actions(Fn(Wire(v))).SequenceEqual(["AcceptDemands","RefuseDemands"]) && !Can(v,0,"StallForTime"),
                "A lone enforced bundle was not limited to its own replies.");
        });

        EmpireCompleteHumanView Returned()
        {
            var v=make(2,57,"");var r=v.Diplomacy.MajorRelations.Single();
            r.DiplomaticState=r.Conflict.RelationState=r.Conflict.EffectiveState="Peace";r.IsAtWar=false;
            r.WarStartingTurn=r.WarInitiatorEmpireIndex=-1;v.Diplomacy.NumberOfWars=0;
            r.PendingAgreementProposition=r.Conflict.Agreement=new(){Category="Military",Status="Countered",
                InitiatorEmpireIndex=2,SignerEmpireIndex=2,TurnProposed=37};
            r.AvailableActions=[Button("SignAgreement"),Button("IgnoreAgreement"),Button("CounterAgreement"),Button("InsultAgreement")];
            foreach(var row in r.AvailableActions)row.InfluenceCostExact=0;
            v.Economy.MoneyStock=0;v.Economy.MoneyStockExact=0;
            Add(v,0,"ProposeInformationAgreement","BreakMilitaryAgreement");
            return v;
        }
        run("R285 a returned counter with no quote keeps refusal and insult while a quoted zero allows signing",()=>{
            var v=Returned();var r=v.Diplomacy.MajorRelations[0];var p=r.PendingAgreementProposition!;
            string sig=MandatoryDecisionService.BuildSameTurnWakeUpSignature(v);
            var unknown=Fn(Wire(v));
            Assert(Peers(unknown).SequenceEqual([1]) && Actions(unknown).SequenceEqual(["IgnoreAgreement","InsultAgreement"]) &&
                Can(v,1,"IgnoreAgreement") && Can(v,1,"InsultAgreement") && !Can(v,1,"CounterAgreement") &&
                !Can(v,1,"SignAgreement") && !Can(v,0,"IgnoreAgreement") && !Can(v,0,"ProposeInformationAgreement") &&
                sig==MandatoryDecisionService.BuildSameTurnWakeUpSignature(v),"Missing price or unrelated peer gained an action.");
            v.Meta.Turn++;v.Meta.SandboxFrame++;v.Meta.SeatObservationSequence++;v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddSeconds(1);
            p.Bribe=0;p.BribeExact=0;r.AvailableActions[0].MoneyCost=0;r.AvailableActions[0].MoneyCostExact=0;
            var priced=Fn(Wire(v));
            Assert(Can(v,1,"SignAgreement") && Actions(priced).SequenceEqual(["SignAgreement","IgnoreAgreement","InsultAgreement"]) &&
                priced.GetProperty("description").GetString()!.Contains("T39 E2 F58") &&
                !Actions(unknown).Contains("SignAgreement"),"A real zero was conflated with a missing quote.");
            p.Bribe=7;p.BribeExact=7;r.AvailableActions[0].MoneyCost=7;r.AvailableActions[0].MoneyCostExact=7;
            r.AvailableActions[0].CanAfford=false;
            Assert(!Can(v,1,"SignAgreement") && Actions(Fn(Wire(v))).SequenceEqual(["IgnoreAgreement","InsultAgreement"]),
                "An unaffordable signature became available.");
            v.Economy.MoneyStock=7;v.Economy.MoneyStockExact=7;r.AvailableActions[0].CanAfford=true;
            var other=Add(v,3,"SignAgreement","IgnoreAgreement","CounterAgreement");
            other.PendingAgreementProposition=new(){Category="Economical",Status="Proposed",TurnProposed=v.Meta.Turn,
                InitiatorEmpireIndex=3,SignerEmpireIndex=2};
            var both=Fn(Wire(v));
            string text=Fields(both).GetProperty("action").GetProperty("description").GetString()!;
            Assert(Peers(both).SequenceEqual([1,3]) && text.Contains("E1 SignAgreement/IgnoreAgreement/InsultAgreement.") &&
                text.Contains("E3 SignAgreement/IgnoreAgreement/CounterAgreement.") &&
                Can(v,3,"CounterAgreement") && !Can(v,1,"CounterAgreement") && Can(v,1,"SignAgreement") &&
                !Can(v,3,"InsultAgreement"),"Two simultaneous agreements pooled directions.");
        });
        run("R285 no enabled agreement reply keeps the obligation and panel without unrelated actions",()=>{
            var v=Returned();var r=v.Diplomacy.MajorRelations[0];
            foreach(var row in r.AvailableActions)row.IsAvailable=false;
            string signature=MandatoryDecisionService.BuildSameTurnWakeUpSignature(v);
            var names=Wire(v).EnumerateArray().Select(x=>x.GetProperty("function").GetProperty("name").GetString()).ToArray();
            Assert(!names.Contains(tool) && names.Contains("view_panel") && Actions(Fn(Wire(v,false))).Contains("BreakMilitaryAgreement") &&
                signature.Length>0 && MandatoryDecisionService.BuildSameTurnWakeUpSignature(v)==signature &&
                MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v).Any(x=>x.IsHardEngineLock &&
                    x.ReferenceId=="1:Agreement:Countered" && x.ShortPromptLine.Contains("No reply confirmed available")),
                "Hiding the unavailable tool must not release a mandatory response.");
        });
        run("R285 incomplete contacts, ambiguous reply data and older viewers keep the supplied schema",()=>{
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.BridgeVersion="0.6.19",v=>v.Meta.SeatObservationSequence=null,
                v=>v.Diplomacy.GrievanceViewerEmpireIndex=1,v=>v.UnavailableSections.Add("Domain10.Diplomacy"),
                v=>v.Diplomacy.MajorRelations[0].AvailableActions.Add(Button("IgnoreAgreement")),
                v=>v.Diplomacy.MajorRelations[0].Conflict.Agreement=new(){Category="Military",Status="Countered",
                    TurnProposed=37,SignerEmpireIndex=2,InitiatorEmpireIndex=2,BribeExact=4,Bribe=4}})
            {
                var v=Returned();
                var menu=TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>());
                DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(menu,v,null,true,true);
                int i=menu.ActiveToolNames.IndexOf(tool);
                var prior=(JsonObject)menu.OpenAiTools[i];string text=prior.ToJsonString();
                var duties=MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v);
                change(v);DiplomacyAgreementOptions.SingleReply(menu,v,duties);
                Assert(ReferenceEquals(prior,menu.OpenAiTools[i]) && prior.ToJsonString()==text,
                    "A stale, conflicting or partial view replaced the schema.");
            }
        });
        run("R283 no enabled reply hides only diplomacy and preserves its hard lock",()=>{
            var v=Offered();
            foreach(var row in v.Diplomacy.MajorRelations[0].AvailableActions)row.IsAvailable=false;
            var names=Wire(v).EnumerateArray().Select(x=>x.GetProperty("function").GetProperty("name").GetString()).ToArray();
            Assert(!names.Contains(tool) && names.Contains("view_panel") &&
                MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v).Any(x=>x.ReferenceId=="1:Treaty:Proposed"),
                "A stale action was offered or removing the tool cleared the duty.");
        });
        run("R283 treaty wake declines a partial, conflicting or legacy projection without touching the source",()=>{
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.BridgeVersion="0.6.19",v=>v.Meta.GameId="",v=>v.Meta.SeatObservationSequence=null,
                v=>v.Diplomacy.GrievanceViewerEmpireIndex=1,v=>v.UnavailableSections.Add("Domain10.Diplomacy"),
                v=>v.Diplomacy.MajorRelations[0].IsFullyKnown=false,
                v=>v.Diplomacy.MajorRelations[0].Conflict.Treaty.TurnProposed--,
                v=>v.Diplomacy.MajorRelations[0].AvailableActions.Add(Button("SignTreaty")),
                v=>v.Diplomacy.MajorRelations[0].PendingTreatyPropositions.Add(v.Diplomacy.MajorRelations[0].PendingTreatyPropositions[0])})
            {
                var v=Offered();
                var menu=TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>());
                DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(menu,v,null,true,true);
                int index=menu.ActiveToolNames.IndexOf(tool);
                var prior=(JsonObject)menu.OpenAiTools[index];
                var raw=prior.ToJsonString();
                var pending=MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v);
                change(v);DiplomacyAgreementOptions.SingleReply(menu,v,pending);
                Assert(ReferenceEquals(prior,menu.OpenAiTools[index]) && prior.ToJsonString()==raw,"Unsafe reply menu replacement.");
            }
        });
    }
}
