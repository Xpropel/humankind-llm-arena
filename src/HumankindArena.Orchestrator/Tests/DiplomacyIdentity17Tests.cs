using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunEliminationNotice316(Action<string,Action> run)
    {
        const string change="- [War status changed] E2 is no longer at war with you. Current relationship PartialyEliminated. Check city control and resource access.";
        const string extra="- [Game notification] E1 eliminated E2.";
        const string full=change+"\n"+extra;
        static TurnNotificationDto Notice(int id=17)=>new()
        {
            NotificationId=id,ViewerEmpireIndex=1,ObservedAtTurn=27,FirstSeenTurn=27,IsNewThisTurn=true,
            Category="EmpireHasBeenEliminated",DataType="EmpireHasBeenEliminatedNotificationData",
            Channel="Empire",Flags="NarratorRead",Status="None",PayloadComplete=true,
            Fields={{"EliminatedEmpireIndex","2"},{"EliminationInitiator","1"}},
            Payload={{"EliminatedEmpireIndex",2},{"EliminationInitiator",1}}
        };
        static EmpireCompleteHumanView Frame(bool after)
        {
            int tick=after?12:11;
            var v=new EmpireCompleteHumanView();
            v.Meta=new(){GameId="synthetic",LoadId="sample",BridgeVersion="0.6.20",Turn=27,
                WorldWidth=4,WorldHeight=4,EmpireIndex=1,NumberOfMajorEmpires=4,EmpireGuid=51,IsAlive=true,
                SandboxFrame=tick,SeatObservationSequence=tick,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(tick),
                KnownFameStandings=[new(){EmpireIndex=1,IsAlive=true,IsSelf=true},new(){EmpireIndex=2,IsAlive=!after}]};
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,IsFullyKnown=true,OtherIsAlive=!after,
                IsAtWar=!after,DiplomaticState=after?"PartialyEliminated":"War"}];
            v.EventsAndNotifications=new(){NotificationCount=after?1:0,UnreadableNotificationCount=0,NotificationsTruncated=false};
            if(after)v.EventsAndNotifications.RecentNotifications.Add(Notice());
            return v;
        }
        static ToolSessionContext Start(EmpireCompleteHumanView v)
        {
            var ctx=new ToolSessionContext(27,1,new ArenaMatchConfig(),null!,null!,null!);
            ctx.SeedMidTurnAlertBaseline(v);
            return ctx;
        }
        run("R316 a fresh received elimination adds one independent line to the existing war update",()=>
        {
            var a=Frame(false);var b=Frame(true);
            var n=b.EventsAndNotifications.RecentNotifications.Single();
            n.Payload["EliminatedEmpireIndex"]=JsonSerializer.SerializeToElement(2);
            n.Payload["EliminationInitiator"]=JsonSerializer.SerializeToElement(1);
            n.Summary="Unverified attribution";
            var ctx=Start(a);
            string update=ctx.BuildSimultaneousMidTurnAlertIfChanged(b);
            Assert(update==full && ctx.BuildSimultaneousMidTurnAlertIfChanged(b)=="" &&
                ToolDeliveryProof.NoticePart(update+"\n\n",true),"Lost the relation, echoed free text or repeated a notice.");
        });
        run("R316 a matching post-tool refresh preserves existing framing and the response limit",()=>
        {
            foreach(int excess in new[]{0,1})
            {
                var a=Frame(false);var b=Frame(true);
                var call=new LlmToolCall{Id="sample",Name="view_panel"};
                string body=new('x',8192-1-full.Length+excess);
                var result=new ToolProcessOutcome(true,body,new(),b);
                var update=Start(a).BuildMidTurnAlert(b,false,new TurnEconomicChanges.Completed(call,result,a));
                var returned=result.AppendTurnAlert(update);
                Assert(update==(excess==0?full:change) && result.Feedback==body && result.TurnAlert==null &&
                    returned.TurnAlert==ReadAlertBoundary.From("\n"+update) && returned.Feedback==body+"\n"+update &&
                    returned.Feedback.Length<=8192 && returned.AuditedActions.Count==0,"Altered the receipt or exceeded the response budget.");
            }
        });
        run("R316 stale, incomplete or contradictory notification data cannot credit a player",()=>
        {
            foreach(var edit in new Action<TurnNotificationDto>[] {
                n=>n.Category="YourEmpireHasBeenEliminated",n=>n.DataType="OtherNotificationData",n=>n.Channel="Other",
                n=>n.ViewerEmpireIndex=2,n=>n.ObservedAtTurn=26,n=>{n.FirstSeenTurn=26;n.IsNewThisTurn=false;},
                n=>n.Status="Dismissed",n=>n.Flags="NarratorRead|Obsolete",n=>n.Turn=26,n=>n.TurnSource="Unknown",
                n=>n.PayloadComplete=false,n=>n.Fields["EliminatedEmpireIndex"]="02",n=>n.Payload["EliminationInitiator"]=0,
                n=>n.Fields.Remove("EliminationInitiator"),n=>n.Payload["EliminatedEmpireIndex"]="2",
                n=>n.Payload.Add("Unexpected",1),n=>{n.Fields["EliminationInitiator"]="0";n.Payload["EliminationInitiator"]=0;},
                n=>{n.Fields["EliminatedEmpireIndex"]="3";n.Payload["EliminatedEmpireIndex"]=3;} })
            {
                var b=Frame(true);edit(b.EventsAndNotifications.RecentNotifications.Single());
                Assert(Start(Frame(false)).BuildSimultaneousMidTurnAlertIfChanged(b)==change,"Unbound elimination or missing original status.");
            }
        });
        run("R316 both snapshots must agree on scope, inbox, living opponent and new loss",()=>
        {
            foreach(var edit in new Action<EmpireCompleteHumanView,EmpireCompleteHumanView>[] {
                (a,b)=>a.Meta.GameId="other",(a,b)=>b.Meta.LoadId="other",(a,b)=>a.Meta.EmpireGuid++,
                (a,b)=>a.Meta.Turn--,(a,b)=>b.Meta.EmpireIndex=0,(a,b)=>a.Meta.IsAlive=false,
                (a,b)=>a.Meta.SandboxFrame++,(a,b)=>b.Meta.SeatObservationSequence--,(a,b)=>a.Meta.CapturedAtUtc=b.Meta.CapturedAtUtc,
                (a,b)=>a.Meta.KnownFameStandings.RemoveAt(1),(a,b)=>b.Meta.KnownFameStandings[1].IsAlive=true,
                (a,b)=>a.Diplomacy.MajorRelations[0].OtherIsAlive=null,(a,b)=>b.Diplomacy.MajorRelations[0].OtherIsAlive=true,
                (a,b)=>a.Diplomacy.MajorRelations[0].IsFullyKnown=false,(a,b)=>b.Diplomacy.MajorRelations[0].IsAtWar=null,
                (a,b)=>b.Diplomacy.MajorRelations[0].DiplomaticState="Peace",(a,b)=>a.EventsAndNotifications.NotificationsTruncated=true,
                (a,b)=>b.EventsAndNotifications.UnreadableNotificationCount=1,(a,b)=>a.EventsAndNotifications.NotificationCount=null,
                (a,b)=>{a.EventsAndNotifications.RecentNotifications.Add(Notice());a.EventsAndNotifications.NotificationCount=1;},
                (a,b)=>{b.EventsAndNotifications.RecentNotifications.Add(Notice(18));b.EventsAndNotifications.NotificationCount=2;},
                (a,b)=>{b.EventsAndNotifications.RecentNotifications.Clear();b.EventsAndNotifications.NotificationCount=0;} })
            {
                var a=Frame(false);var b=Frame(true);edit(a,b);
                Assert(!Start(a).BuildSimultaneousMidTurnAlertIfChanged(b).Contains(extra),"A weak or ambiguous pair credited the viewer.");
            }
            var ctx=Start(Frame(false));
            var quiet=Frame(false);quiet.EventsAndNotifications=Frame(true).EventsAndNotifications;
            Assert(ctx.BuildSimultaneousMidTurnAlertIfChanged(quiet)=="" &&
                ctx.BuildSimultaneousMidTurnAlertIfChanged(Frame(true))==change,"A prior read was reused after a later change.");
        });

        static EmpireCompleteHumanView At(int tick,bool first=false,bool second=false)
        {
            var v=Frame(first);
            v.Meta.SandboxFrame=tick;
            v.Meta.SeatObservationSequence=tick*3;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(tick);
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=3,IsAlive=!second});
            v.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=3,IsFullyKnown=true,OtherIsAlive=!second,
                IsAtWar=!second,DiplomaticState=second?"PartialyEliminated":"War"});
            if(second)
            {
                var next=Notice(18);
                next.Fields["EliminatedEmpireIndex"]="3";
                next.Payload["EliminatedEmpireIndex"]=3;
                v.EventsAndNotifications.RecentNotifications.Add(next);
                v.EventsAndNotifications.NotificationCount++;
            }
            return v;
        }
        run("R316 two opponents eliminated in separate observations retain their distinct notifications",()=>
        {
            var ctx=Start(At(11));
            Assert(ctx.BuildSimultaneousMidTurnAlertIfChanged(At(12,true))==full,"Lost first notice.");
            ctx.ObserveQuietInbox(At(12,true));
            string second=ctx.BuildSimultaneousMidTurnAlertIfChanged(At(13,true,true));
            Assert(second==full.Replace("E2","E3") && ctx.BuildSimultaneousMidTurnAlertIfChanged(At(14,true,true))=="",
                "The old same-turn row masked the second notification or repeated an attribution.");
            var retained=At(13,true,true);
            var old=retained.EventsAndNotifications.RecentNotifications[0];
            old.Status="Dismissed";old.Flags="Obsolete|NarratorRead";
            Assert(Start(At(12,true)).BuildSimultaneousMidTurnAlertIfChanged(retained)==full.Replace("E2","E3"),
                "A dismissed older row masked a fresh active notification.");
            foreach(var edit in new Action<List<TurnNotificationDto>>[] {
                rows=>{rows[0].Fields["EliminationInitiator"]="3";rows[0].Payload["EliminationInitiator"]=3;},
                rows=>{rows[0].Fields["EliminatedEmpireIndex"]="3";rows[0].Payload["EliminatedEmpireIndex"]=3;},
                rows=>rows[1].NotificationId=17,
                rows=>{rows[0].FirstSeenTurn=26;rows[0].IsNewThisTurn=false;},
                rows=>{rows[0].DataType="OtherNotificationData";rows[0].Category="Other";} })
            {
                var b=At(13,true,true);edit(b.EventsAndNotifications.RecentNotifications);
                Assert(!Start(At(12,true)).BuildSimultaneousMidTurnAlertIfChanged(b).Contains("[Game notification]"),
                    "An edited identity or duplicate target credited another elimination.");
            }
        });
        run("R316 a gap requires a new complete baseline in the original load before a later change",()=>
        {
            static ToolSessionContext Gap()
            {
                var ctx=Start(At(11));
                var partial=At(12);
                partial.EventsAndNotifications.NotificationsTruncated=true;
                ctx.BuildSimultaneousMidTurnAlertIfChanged(partial);
                return ctx;
            }
            Assert(Gap().BuildSimultaneousMidTurnAlertIfChanged(At(13,true))==change,"A gap supplied a cause.");
            var resumed=Gap();
            Assert(resumed.BuildSimultaneousMidTurnAlertIfChanged(At(13))=="" &&
                   resumed.BuildSimultaneousMidTurnAlertIfChanged(At(14,true))==full,"A valid later pair stayed disabled.");
            foreach(var edit in new Action<EmpireCompleteHumanView>[] {
                v=>v.Meta.GameId="other",v=>v.Meta.LoadId="other",v=>v.Meta.EmpireGuid++,
                v=>v.Meta.SeatObservationSequence=35,v=>v.Meta.SandboxFrame=10,
                v=>v.EventsAndNotifications=At(13,true).EventsAndNotifications })
            {
                var ctx=Gap();var baseline=At(13);edit(baseline);
                ctx.ObserveQuietInbox(baseline);
                Assert(ctx.BuildSimultaneousMidTurnAlertIfChanged(At(14,true))==change,"Reused an old ID or another session.");
            }
        });
        run("R316 silent observations consume IDs and an ambiguous clock breaks the evidence chain",()=>
        {
            var ctx=Start(At(11));
            var quiet=At(12);quiet.EventsAndNotifications=At(12,true).EventsAndNotifications;
            ctx.ObserveQuietInbox(quiet);
            ctx.ObserveQuietInbox(At(13));
            Assert(ctx.BuildSimultaneousMidTurnAlertIfChanged(At(14,true))==change,"Credited an earlier silent receipt.");
            var same=Start(At(11));
            var changed=At(11);changed.Diplomacy.MajorRelations[0].OtherIsAlive=false;
            same.ObserveQuietInbox(changed);
            same.ObserveQuietInbox(At(11));
            Assert(same.BuildSimultaneousMidTurnAlertIfChanged(At(12,true))==change,"A reused timestamp restored the baseline.");
            var failed=Start(At(11));failed.MarkRefreshFailed();
            Assert(failed.BuildSimultaneousMidTurnAlertIfChanged(At(12,true))==change,"A failed refresh was ignored.");
            var partialRead=Start(At(11));var incomplete=At(12);
            incomplete.EventsAndNotifications=At(12,true).EventsAndNotifications;
            incomplete.EventsAndNotifications.NotificationsTruncated=true;
            partialRead.ObserveQuietInbox(incomplete);
            partialRead.ObserveQuietInbox(At(13));
            Assert(partialRead.BuildSimultaneousMidTurnAlertIfChanged(At(14,true))==change,
                "An ID from an incomplete list was later credited as new.");
        });
    }

    private static void RunDiplomacyIdentity17Tests(Action<string,Action> Run)
    {
        RunEliminationNotice316(Run);
        Run("R267. An offer receipt binds one exact action and numeric peer",()=>
        {
            const string op="IgnoreTreaty";
            Assert(ToolDeliveryProof.MatchesOfferSelection("{\"empireId\":2,\"action\":\"IgnoreTreaty\"}",op,2),
                "Reordered fields lost the selection.");
            foreach(string? input in new string?[]{null,"","{","[]","null","{\"empireId\":2,\"action\":\"IgnoreAgreement\"}",
                "{\"action\":\"IgnoreTreaty\",\"empireId\":\"2\"}","{\"action\":\"IgnoreTreaty\",\"empireId\":2.0}",
                "{\"action\":\"IgnoreTreaty\",\"empireId\":3}","{\"action\":\"IgnoreTreaty\",\"empireId\":2,\"empireId\":2}",
                "{\"action\":\"IgnoreTreaty\",\"empireId\":2} {}","{\"action\":\"\uD800\",\"empireId\":2}"})
                Assert(!ToolDeliveryProof.MatchesOfferSelection(input,op,2),"Ambiguous offer evidence was accepted.");
        });
        static EmpireCompleteHumanView World(bool? war,string state="Peace")
        {
            var v=FieldView(1);
            v.Meta.IsAlive=true;
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,OtherEmpireName="Partner",
                DiplomaticState=state,IsAtWar=war,WarScoreStatus=war==true?"Direct":"None"}];
            return v;
        }

        Run("P11 a historical AI deficit counter cannot affect a new player opening fingerprint",()=>
        {
            var v=World(false);
            var all=new Dictionary<int,EmpireCompleteHumanView>{{1,v}};
            string before=ScenarioPlan.Fingerprint(all);
            v.Economy.ConsecutiveTurnsInMoneyDeficit=123;
            Assert(ScenarioPlan.Fingerprint(all)==before &&
                !JsonSerializer.Serialize(ScenarioPlan.Describe(all)).Contains("ConsecutiveTurnsInMoneyDeficit"),
                "Internal debt duration influenced the player experiment.");
        });

        Run("Diplomacy. Opening identities distinguish disabled, unverified, absent and measured leverage", () =>
        {
            var v = World(false);
            var r = v.Diplomacy.MajorRelations.Single();
            var views = new Dictionary<int, EmpireCompleteHumanView> { [1] = v };
            string Sign() => ScenarioPlan.Fingerprint(views);
            JsonElement Seat() => JsonSerializer.SerializeToElement(ScenarioPlan.Describe(views))[0];
            JsonElement Stock() => Seat().GetProperty("Relations")[0].GetProperty("MyLeverageStock");
            Assert(OpeningDecisions.Version >= 14, "The previous opening hash format cannot be reused.");
            v.Diplomacy.ExpansionActive = false;
            string off = Sign();
            r.MyLeverageStockExact = 128.125m;
            Assert(off == Sign() && Stock().ValueKind == JsonValueKind.Null &&
                !Seat().GetProperty("Rules").GetProperty("DiplomacyExpansionActive").GetBoolean(),
                "Disabled expansion emitted an unused balance.");
            v.Diplomacy.ExpansionActive = null;
            string unverified = Sign();
            Assert(unverified != off && Stock().ValueKind == JsonValueKind.Null, "Unknown flag copied optional stock.");
            r.MyLeverageStockExact = null;
            v.Diplomacy.ExpansionActive = true;
            string missing = Sign();
            r.MyLeverageStockExact = 0m;
            string zero = Sign();
            Assert(Stock().GetDecimal() == 0m, "Activation lost a verified zero.");
            r.MyLeverageStockExact = 0.001m;
            Assert(Stock().GetDecimal() == 0.001m &&
                new HashSet<string> { off, unverified, missing, zero, Sign() }.Count == 5,
                "Changing the expansion, stock presence or amount must change the opening identity.");
        });

        Run("DiplomacyIdentity17. Era zero, eliminated, non-war and missing readings survive the wire separately",()=>
        {
            var old=JsonSerializer.Deserialize<MajorDiplomaticRelationDto>(
                """{"OtherEmpireIndex":2,"OtherEraIndex":0,"OtherIsAlive":false,"IsAtWar":false}""")!;
            var missing=JsonSerializer.Deserialize<MajorDiplomaticRelationDto>("{}")!;
            var again=JsonSerializer.Deserialize<MajorDiplomaticRelationDto>(JsonSerializer.Serialize(missing))!;
            Assert(old.OtherEraIndex==0 && old.OtherIsAlive==false && old.IsAtWar==false &&
                again.OtherEraIndex==null && again.OtherIsAlive==null && again.IsAtWar==null,
                "Missing peer data became an eliminated Neolithic partner at peace.");
            var v=World(null);
            string panel=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            Assert(panel.Contains("Era Unknown") && panel.Contains("Alive=`Unknown`") && !panel.Contains("No current war") &&
                EnginePanelInspector.CurrentWarScore(v.Diplomacy.MajorRelations[0])=="Unknown",
                "No data was presented as a known age or a confirmed non-war.");
            v.Diplomacy.MajorRelations=[old];
            string eliminated=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            Assert(eliminated.Contains("Era 0") && eliminated.Contains("Alive=`False`"),"Actual era zero or eliminated status lost.");
        });

        Run("DiplomacyIdentity17. Neither a one-way contact nor a reused embassy authorizes another seat",()=>
        {
            for(int seat=0;seat<4;seat++)
            {
                int peer=(seat+1)%4;
                Assert(DiplomaticViewerRules.BoundContact(seat,peer,seat,peer,true) &&
                    !DiplomaticViewerRules.BoundContact(seat,peer,seat,peer,false) &&
                    !DiplomaticViewerRules.BoundContact(seat,peer,(peer+1)%4,peer,true) &&
                    !DiplomaticViewerRules.BoundContact(seat,peer,seat,(peer+1)%4,true) &&
                    !DiplomaticViewerRules.BoundContact(seat,seat,seat,seat,true),
                    "Wrong side, slot or owner accepted.");
            }
            var bus=V065Code("src/HumankindLLMBridge/DiplomaticTelegramBus.cs");
            Assert(bus.Contains("DiplomaticViewerRules.BoundContact(empireIndex,j,") &&
                bus.Contains("ResolveKnownMajorEmpires(gameSnap, other.EmpireIndex).Contains(req.SenderEmpireIndex)"),
                "Telegram recipient filtering bypassed the seat or reciprocal contact gate.");
        });

        Run("DiplomacyIdentity17. Snapshot extraction uses the effective embassy state independently of the linked AI entity",()=>
        {
            string source=V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs");
            Assert(source.Contains("OtherEraIndex = other == null ? null") &&
                source.Contains("OtherIsAlive = other?.IsAlive") &&
                source.Contains("var effectiveState = emb.UsedState") &&
                source.Contains("effectiveState == DiplomaticStateType.War") &&
                !source.Contains("bool isAtWar = rel != null"),"Unbound AI entity became a political fact.");
            var v=World(true,"VassalToExternal");
            var peer=v.Diplomacy.MajorRelations[0];
            peer.WarScoreStatus="Linked";
            Assert(EnginePanelInspector.IsLinkedConflict(peer) &&
                EnginePanelInspector.CurrentWarScore(peer)=="No separate score","Linked war was given a direct score.");
        });

        Run("DiplomacyIdentity17. A one-way partner remains visible with the native contact, era and action rows",()=>
        {
            var v=World(false,"PartialyKnown");
            var peer=v.Diplomacy.MajorRelations.Single();
            peer.IsFullyKnown=false;
            peer.OtherIsAlive=true;
            peer.OtherEraIndex=3;
            peer.MyWarSupport=7;
            peer.TheirWarSupport=11;
            peer.TheirWarSupportKnown=true;
            peer.AvailableActions=[new(){Action="IntroduceYourself",IsAvailable=false,FailureFlags="StateChanged"}];
            var manuals=new ManualRepository(Path.Combine(TestProjectRoot,"manuals"));
            string panel=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            string prompt=TurnPromptAssembler.Assemble(v,manuals,null,null,0).Item1;
            Assert(panel.Contains("Contact=PartialyKnown") && !panel.Contains("Contact=Met") &&
                panel.Contains("Era 3") && panel.Contains("Partner") && EnginePanelInspector.OtherSupport(peer)=="11" &&
                prompt.Contains("Contact=`PartialyKnown`") && !prompt.Contains("Contact=`Met`"),
                "A single-sided observation disappeared or became mutual.");
            var advice=SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto{
                ActionType="diplomatic_action",Parameters=new(){{"otherEmpireIndex","2"},{"action","IntroduceYourself"}}},v);
            Assert(advice!=null && !advice.Contains("ALREADY formally met"),"A denied action fabricated mutual contact.");
            var message=SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto{
                ActionType="send_diplomatic_telegram",Parameters=new(){{"recipientEmpireIndex","2"}}},v);
            Assert(message?.Contains("UnmetEmpire")==true,"A one-way contact was offered a direct message.");
            peer.IsFullyKnown=null;
            Assert(DiplomaticViewerRules.Meeting(peer)==false,"Legacy one-way contact was upgraded.");
            peer.DiplomaticState="Peace";
            Assert(EnginePanelInspector.ContactLabel(peer)=="Met","Recorded peace dropped from legacy contact UI.");
            peer.DiplomaticState="";
            Assert(EnginePanelInspector.ContactLabel(peer)=="Unknown","A row alone implied a meeting.");
        });

        Run("DiplomacyIdentity17. Partial contact through a vassal cannot reveal badges, a private letter or partner links",()=>
        {
            var v=World(false,"VassalToExternal");
            var peer=v.Diplomacy.MajorRelations.Single();
            peer.IsFullyKnown=false;
            peer.OtherIsAlive=true;
            peer.Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2,RelationState="VassalToExternal",
                EffectiveState="PartialyKnown",ExternalSubState="PartialyKnown",CrisisStatus="None"};
            Assert(!DiplomaticViewerRules.HasPrivateDiplomacyRows(v) && DiplomaticViewerRules.Meeting(peer)==false,
                "Safe one-way state suppressed.");
            v.IncomingTelegrams=[new(){SenderEmpireIndex=2,RecipientEmpireIndex=1,Subject="private"}];
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v),"Unconfirmed recipient got a message.");
            v.IncomingTelegrams.Clear();
            peer.PublicReputation=new(){Viewer=1,Owner=2,Turn=v.Meta.Turn,DisplayState="Peace"};
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v),"A forged status exposed partner reputation.");
            peer.PublicReputation=null;
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=3});
            peer.Conflict.EffectiveState="Peace";
            peer.Conflict.KnownPartnerLiege=3;
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v) && EnginePanelInspector.ConflictLine(v,peer,false)=="",
                "An unmet partner's political links were disclosed.");
            string source=V065Code("src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs");
            Assert(source.Contains("summary.IsFullyKnown()") && source.Contains("VassalToExternalSubState=embassy.CurrentStateDetails.VassalToExternalSubState"),
                "Native contact status lost its external substate.");
        });

        Run("DiplomacyIdentity17. Introducing yourself needs a confirmed change from one-way to full contact",()=>
        {
            var before=World(false,"PartialyKnown");
            var after=World(false);
            after.Meta.SandboxFrame++;
            var a=before.Diplomacy.MajorRelations.Single();
            var b=after.Diplomacy.MajorRelations.Single();
            a.IsFullyKnown=b.IsFullyKnown=false;
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,
                new(){ActionType="diplomatic_action",Parameters=new(){{"action","IntroduceYourself"},{"otherEmpireIndex","2"}}},
                new(){OrderResponse="Valid",OrderType="OrderDiplomaticAction",Succeeded=true},before,after)
                .Outcome==OrderOutcomeKind.Applied;
            Assert(!Applied(),"A changed label alone confirmed a meeting.");
            b.IsFullyKnown=true;
            Assert(Applied(),"Confirmed mutual contact did not verify.");
            a.IsFullyKnown=null;
            a.DiplomaticState="";
            Assert(!Applied(),"An unknown prior state counted as a known one-way contact.");
        });

        Run("DiplomacyIdentity17. A missing update cannot announce peace or a second declaration",()=>
        {
            var v=World(true,"War");
            var ctx=new ToolSessionContext(v.Meta.Turn,1,new ArenaMatchConfig(),null!,
                new ManualRepository(Path.Combine(TestProjectRoot,"manuals")),null!);
            ctx.SeedMidTurnAlertBaseline(v);
            string gap=ctx.BuildSimultaneousMidTurnAlertIfChanged(World(null));
            string back=ctx.BuildSimultaneousMidTurnAlertIfChanged(World(true,"War"));
            string peace=ctx.BuildSimultaneousMidTurnAlertIfChanged(World(false));
            Assert(!gap.Contains("no longer at war") && !back.Contains("WAR ALERT") && peace.Contains("no longer at war"),
                "Unknown war state fabricated a transition or swallowed a later confirmed change.");
        });

        Run("DiplomacyIdentity17. A declaration receipt requires an observed prior non-war state",()=>
        {
            var before=World(null);
            var after=World(true,"War");
            after.Meta.SandboxFrame++;
            var peer=after.Diplomacy.MajorRelations[0];
            peer.WarStartingTurn=after.Meta.Turn;
            peer.WarInitiatorEmpireIndex=1;
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,
                new(){ActionType="diplomatic_action",Parameters=new(){{"action","DeclareFormalWar"},{"otherEmpireIndex","2"}}},
                new(){OrderResponse="Valid",OrderType="OrderDiplomaticAction",Succeeded=true},before,after)
                .Outcome==OrderOutcomeKind.Applied;
            Assert(!Applied(),"Unobserved prior status gave a positive declaration receipt.");
            before.Diplomacy.MajorRelations[0].IsAtWar=false;
            Assert(Applied(),"Known change did not verify.");
        });

        Run("DiplomacyIdentity17. Opening fingerprints distinguish age, life, war and meeting status",()=>
        {
            var views=Enumerable.Range(0,4).ToDictionary(i=>i,FieldView);
            views[1]=World(null);
            var condition=new ScenarioPlan {SeatCount=4,SourceTitle="Diplomacy",SourceTurn=127,TargetTurn=127,
                Require=[new(){Seat=1,AtPeaceWith=[2]}]};
            var peer=views[1].Diplomacy.MajorRelations.Single();
            var hashes=new HashSet<string>{ScenarioPlan.Fingerprint(views)};
            Assert(condition.Check(views).Any(),"Missing effective state passed the opening peace requirement.");
            peer.OtherEraIndex=0;hashes.Add(ScenarioPlan.Fingerprint(views));
            peer.OtherIsAlive=true;hashes.Add(ScenarioPlan.Fingerprint(views));
            peer.IsAtWar=false;hashes.Add(ScenarioPlan.Fingerprint(views));
            peer.IsFullyKnown=true;hashes.Add(ScenarioPlan.Fingerprint(views));
            Assert(hashes.Count==5 && !condition.Check(views).Any(),"A diplomatic reading was not signed or peace was lost.");
        });
    }
}
