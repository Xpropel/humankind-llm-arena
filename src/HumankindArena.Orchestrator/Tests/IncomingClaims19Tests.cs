using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunIncomingClaims19Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView View(string session="A",int native=84)
        {
            var v=FieldView();
            v.Meta.BridgeVersion="0.6.19";
            v.Meta.LoadId=session;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=2,IsAlive=true}];
            var row=new DemandDto{InitiatorEmpireIndex=2,TargetEmpireIndex=1,TurnCreated=90,
                GrievanceType="Disagreement",Status="Valid",GrievanceCount=2,TargetGainType="Money",MoneyValue=83,MoneyValueExact=83};
            Assert(DemandIdentity.Bind(v.Meta,row,native,session),"Incoming identity missing.");
            v.Diplomacy.Demands=[row];
            var term=new SurrenderDemandTermDto{IncomingReference=row.IncomingReference,DemandIndex=row.Index,Included=true,
                NumberOfGrievances=2,DemandGainType="Money",WarCostPerGrievance=5,WarCostPerGrievanceExact=5};
            var offer=new SurrenderPropositionDto{WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=1,
                Status="None",EditorSlot="CurrentSurrenderToOtherProposition",ReceivesEdits=true,
                IncludedTermsComplete=true,MustIncludeDemands=false,DemandTerms=[term],
                OfferReference=SurrenderBinding.OfferKey(session,1,v.Meta.Turn,2,1,61)};
            SurrenderBinding.Bind(v.Meta,offer,term,v.Diplomacy.Demands);
            v.Diplomacy.SurrenderPropositions=[offer];
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,OtherIsAlive=true,IsAtWar=true,DiplomaticState="War"}];
            return v;
        }
        run("Audit20 Active terms use the current claim and preserve the historical editor separately",()=>{
            var v=View();var offer=v.Diplomacy.SurrenderPropositions.Single();
            var term=offer.DemandTerms.Single();
            term.IsObsolete=true;term.MoneyGainedForObsolescence=0;
            string prior=SurrenderBinding.Review(offer);
            string panel=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            Assert(term.CurrentValidity==true && SurrenderLedger.Read(offer).KnownDebit==166m &&
                !panel.Contains("initial replacement") && !panel.Contains("initial obsolete"),
                "The draft cache overrode the active Money claim.");
            v.Meta.BridgeVersion="0.6.20";
            Assert(!PlayerViewBoundary.OwnNegotiations(v) && !SurrenderSelection.Confirmed(v,offer),
                "A mixed-generation offer was accepted.");
            term.IsObsolete=null;term.MoneyGainedForObsolescence=null;
            Assert(SurrenderSelection.Confirmed(v,offer) && PlayerViewBoundary.OwnNegotiations(v) &&
                prior!=SurrenderBinding.Review(offer),"A legacy review unexpectedly signed a live offer.");
            term.MoneyAmount=166;
            Assert(!PlayerViewBoundary.OwnNegotiations(v),"An old projected charge bypassed review.");
            term.MoneyAmount=null;
            term.CurrentValidity=null;
            Assert(!SurrenderSelection.Confirmed(v,offer) && !PlayerViewBoundary.OwnNegotiations(v),
                "Unreported validity was treated as approval.");
            term.CurrentValidity=true;
            v.Diplomacy.Demands.Clear();
            Assert(!PlayerViewBoundary.OwnNegotiations(v) && !SurrenderSelection.Confirmed(v,offer),
                "A claim survived its release from the active list.");
        });
        run("Audit20 Claim-bearing drafts require the same own or incoming party and a current amount",()=>{
            var v=View();v.Meta.BridgeVersion="0.6.20";
            var own=v.Diplomacy.Demands.Single();
            var draft=v.Diplomacy.SurrenderPropositions.Single();
            var term=draft.DemandTerms.Single();
            draft.WinnerEmpireIndex=own.InitiatorEmpireIndex=v.Meta.EmpireIndex;
            draft.LoserEmpireIndex=own.TargetEmpireIndex=2;
            draft.EditorSlot="ForcedOtherToSurrenderProposition";
            draft.OfferReference=SurrenderBinding.OfferKey("A",1,v.Meta.Turn,1,2,62);
            Assert(DemandIdentity.Bind(v.Meta,own,0,"A"),"Cannot bind the player's own claim.");
            term.DemandIndex=own.Index;term.IncomingReference=null!;
            Assert(DemandIdentity.Scoped(v) && SurrenderSelection.Confirmed(v,draft),"Own current claim rejected.");
            own.MoneyValueExact=84m;
            Assert(!DemandIdentity.Scoped(v) && !SurrenderSelection.Confirmed(v,draft),"Price change survived.");
            own.MoneyValueExact=83m;
            term.DemandIndex=4;
            Assert(!DemandIdentity.Scoped(v),"Another slot accepted for own active claim.");
        });
        run("Audit20 Notifications reject old settlement cache data without suppressing real zero amounts",()=>{
            var v=View();var notice=new TurnNotificationDto{Category="ForcedToSurrender",ObservedAtTurn=v.Meta.Turn};
            v.EventsAndNotifications.RecentNotifications=[notice];
            notice.Payload["IncludedDemands"]=JsonSerializer.SerializeToElement(new[]{new{IsObsolete=true,
                MoneyGainedForObsolescence=0,DemandGainType="Money",NumberOfGrievances=2}});
            Assert(ClaimNoticeGuard.Scoped(v),"Historical evidence no longer decodes.");
            v.Meta.BridgeVersion="0.6.20";
            Assert(!ClaimNoticeGuard.Scoped(v) && !EnginePanelInspector.InspectPanel(v,"events","").Contains("IsObsolete"),
                "A legacy cache escaped through the forced surrender notice.");
            notice.Payload.Clear();
            notice.Payload["IncludedDemands"]=new[]{new{DemandGainType="Money",DemandGain=new{GainParam=0}}};
            Assert(ClaimNoticeGuard.Scoped(v),"Genuine zero dropped.");
            notice.Fields["moneyGainedForObsolescence"]="0";
            Assert(!ClaimNoticeGuard.Scoped(v),"A textual projection survived.");
        });
        run("Audit19 Incoming claims reject raw foreign numbers and bind the signed selection to one receiving seat",()=>{
            var v=View();
            var row=v.Diplomacy.Demands.Single();
            var offer=v.Diplomacy.SurrenderPropositions.Single();
            var term=offer.DemandTerms.Single();
            string Label()=>DemandIdentity.Label(row);
            string Review()=>DemandBinding.Review(v.Meta,v.Diplomacy.Demands,2,"AcceptDemands");
            Assert(row.IncomingReference.Length==64 && row.Index!=84 && Label().StartsWith('D') &&
                PlayerViewBoundary.OwnNegotiations(v) && Label()==DemandIdentity.Label(term) && Review().Length==64,
                "Local selector failed to bind the current claim and draft.");
            string prompt=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            Assert(prompt.Contains("Demand#"+Label()) && !prompt.Contains("Demand#84 ") && !prompt.Contains(row.IncomingReference),
                "Foreign slot or internal proof appeared in the player display.");
            string original=row.IncomingReference;
            row.IncomingReference=null;
            Assert(!PlayerViewBoundary.OwnNegotiations(v) && Review()=="","Unsigned foreign claim passed.");
            row.IncomingReference=original;
            term.IncomingReference=null;
            Assert(!PlayerViewBoundary.OwnNegotiations(v),"Unsigned surrender term passed.");
            term.IncomingReference=original;
            term.MoneyPerGrievanceExact=90;
            Assert(!PlayerViewBoundary.OwnNegotiations(v),"Mismatched money accepted.");
            term.MoneyPerGrievanceExact=83;
            v.Diplomacy.Demands.Add(row);
            Assert(!PlayerViewBoundary.OwnNegotiations(v) && Review()=="","Duplicate claim accepted.");
            v.Diplomacy.Demands.RemoveAt(1);
            v.Meta.EmpireIndex=3;
            Assert(!DemandIdentity.Valid(v.Meta,row) && !DemandIdentity.Bind(v.Meta,row,84,"A"),"Bystander read another claim.");
            v.Meta.EmpireIndex=1;
            var own=new DemandDto{InitiatorEmpireIndex=1,TargetEmpireIndex=2};
            Assert(DemandIdentity.Bind(v.Meta,own,0,"A") && own.Index==0 && own.IncomingReference==null &&
                DemandIdentity.Label(own)=="0" && DemandIdentity.Valid(v.Meta,own),"Own grievance link at slot zero changed.");
        });
        run("Audit19 A demand toggle requires the exact prefixed player selector and a fresh native position",()=>{
            var v=View();
            var claim=v.Diplomacy.Demands.Single();
            GameActionCommandDto? Toggle(string id)=>SimulationOrderToolHandler.TranslateToBridgeCommand("test","surrender_terms",
                new(){["op"]="propose",["submit"]="false",["empireId"]="2",["excludeDemands"]=id},v).Cmd;
            string shown=DemandIdentity.Label(claim);
            var accepted=Toggle(shown);
            Assert(accepted!=null && accepted.Parameters["excludeDemandIndices"]==shown &&
                Toggle("84")==null && Toggle(claim.Index.ToString())==null && Toggle("D0"+claim.Index)==null &&
                Toggle("D84")==null && Toggle("D-2")==null,"Wrong demand selection crossed the translator.");
            var current=SurrenderSelection.Parse(accepted!.Parameters);
            Assert(current!=null && current.Check(v)==null && current.Check(View("reloaded"))!=null,
                "A foreign or reloaded selector survived the client check.");
            int? Position(int[] native)=>SurrenderBinding.DemandPosition(native,claim.Index,i=>i==84?claim.Index:-1);
            Assert(Position([5,84,10])==1 && Position([84,5,10])==0 && Position([84,84])==null && Position([5])==null,
                "Missing, reordered or repeated button was bound by stale position.");
            var bridge=V065Code("src/HumankindLLMBridge/Orders/SurrenderOrders.cs");
            Assert(bridge.Contains("displayed.TryGetValue(t.DemandIndex") && bridge.Contains("selection.ClaimChoiceMatches") &&
                bridge.Contains("SurrenderBinding.Review(latest)!=checkedTerms") && bridge.Contains("SurrenderBinding.OfferKey"),
                "An old native slot could bypass the private surrender signature.");
        });
        run("Audit19 Reload changes private demand references while the public research fingerprint stays comparable",()=>{
            var a=View("first",84);
            var b=View("second",102);
            string Digest(EmpireCompleteHumanView v)=>ScenarioPlan.Fingerprint(new Dictionary<int,EmpireCompleteHumanView>{{1,v}});
            Assert(a.Diplomacy.Demands[0].Index!=b.Diplomacy.Demands[0].Index &&
                SurrenderBinding.Review(a.Diplomacy.SurrenderPropositions[0])!=SurrenderBinding.Review(b.Diplomacy.SurrenderPropositions[0]) &&
                Digest(a)==Digest(b),"A private signature or allocator order entered the research fingerprint.");
            b.Diplomacy.Demands[0].MoneyValueExact=90;
            Assert(Digest(a)!=Digest(b),"A material public term disappeared from the fingerprint.");
            var notice=new TurnNotificationDto{Category="ForcedToSurrender"};
            a.EventsAndNotifications.RecentNotifications=[notice];
            notice.Payload["IncludedDemands"]=JsonSerializer.SerializeToElement(new[]{new{DemandGainType="Money",NumberOfGrievances=2}});
            Assert(ClaimNoticeGuard.Scoped(a),"Public historical amounts rejected.");
            notice.Payload["IncludedDemands"]=JsonSerializer.SerializeToElement(new[]{new{DemandIndex=84}});
            Assert(!ClaimNoticeGuard.Scoped(a),"A nested historical slot leaked.");
            notice.Payload.Clear();
            notice.Payload["Decision"]=new {Effects=new[] {new{incomingReference="not public"}}};
            Assert(!ClaimNoticeGuard.Scoped(a),"A private seal survived arbitrary nested typed data.");
            notice.Payload["Decision"]=JsonSerializer.SerializeToElement(new{Vote=new{CrisisVoteIndex=1}});
            Assert(!ClaimNoticeGuard.Scoped(a),"A private identifier survived nested JSON outside IncludedDemands.");
            notice.Payload.Clear();notice.Fields["DemandIndex"]="84";
            Assert(!ClaimNoticeGuard.Scoped(a),"A textual historical slot leaked.");
        });
    }
}
