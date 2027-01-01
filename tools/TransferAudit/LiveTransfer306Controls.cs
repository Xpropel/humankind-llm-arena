using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    void LiveTransfer306Controls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        static J Data(object value)=>JsonSerializer.SerializeToElement(value);
        void C(bool pass,string id)=>check(pass,"LiveTransfer306."+id);

        // 1. PreviewOrderBoundary: [Player view ...] header + Separated PanelAlert + LiveClockedArmyNotice.
        {
            string args="{\"armyId\":\"10575\",\"maxTurns\":1,\"targetArmyId\":\"9741\"}";
            string core=WithheldArmyNotice("\r\n");
            string headed="[Player view T108 E2 F6947]\n"+core;
            var toolHeaded=Data(new{
                Turn=108,EmpireIndex=2,Round=5,ProviderCallSequence=91,ToolName="battle_preview",ToolCallId="bp_h1",
                Succeeded=false,ErrorCode="BattlePreviewUnavailable",OrderRows=0,VerifiedActions=0,
                PendingVerification=false,IsEndTurnGate=false,ArgumentsJson=args,
                Delivery=new{Schema=1,BodyChars=headed.Length,BodySha256=Digest(headed),
                    InputFrame=6947,ReturnedFrame=6947,InputObservation=12,ReturnedObservation=12,
                    InputCapturedAtUtc="2026-06-01T10:00:00Z",ReturnedCapturedAtUtc="2026-06-01T10:00:00Z"}});
            C(BoundPreviewOrder(toolHeaded,headed)==ArmyWarningOnly,"PreviewHeader.Positive");
            C(BoundPreviewOrder(toolHeaded,headed.Replace("F6947","F6948"))=="Unbound","PreviewHeader.WrongFrameRejected");

            string follow="\nThis exact read has failed 2 times in this player session. Check the named input or refresh the relevant panel before repeating it. No order was sent by this read.";
            string withTail=core+follow;
            var toolSep=Data(new{
                Turn=108,EmpireIndex=2,Round=5,ProviderCallSequence=92,ToolName="battle_preview",ToolCallId="bp_s1",
                Succeeded=false,ErrorCode="BattlePreviewUnavailable",OrderRows=0,VerifiedActions=0,
                PendingVerification=false,IsEndTurnGate=false,ArgumentsJson=args,
                StateDiffSummary=core.Split('\n')[0].TrimEnd('\r'),
                Delivery=new{Schema=1,BodyChars=withTail.Length,BodySha256=Digest(withTail),
                    InputFrame=6947,ReturnedFrame=6947,InputObservation=12,ReturnedObservation=12,
                    InputCapturedAtUtc="2026-06-01T10:00:00Z",ReturnedCapturedAtUtc="2026-06-01T10:00:00Z",
                    PanelAlert=new{Schema=2,HeaderChars=0,ToolDigest=ToolDigest("bp_s1","battle_preview",args),
                        Answer=new{Chars=core.Length,Sha256=Digest(core)},
                        Following=new{Chars=follow.Length,Sha256=Digest(follow)}}}});
            C(BoundPreviewOrder(toolSep,withTail)==ArmyWarningOnly,"PreviewPanelAlert.Positive");
            C(BoundPreviewOrder(edit(toolSep,n=>n["Delivery"]!.AsObject().Remove("PanelAlert")),withTail)=="Unbound",
                "PreviewPanelAlert.MissingProofRejected");

            string clockWire=headed+"\n\n[T108 E2 turn response 6/80] 75 response(s) left including this one. Tactical instructions from frames before T108 E2 F6947 have expired. Check current controls before acting.";
            var srcCall=Data(new{CallSequence=91,Turn=108,EmpireIndex=2,Round=5,
                ReturnedToolDigests=new[]{ToolDigest("bp_h1","battle_preview",args)}});
            var rows=new[]{
                Data(new{role="user",content="turn prompt"}),
                Data(new{role="assistant",tool_calls=new[]{new{id="bp_h1",type="function",function=new{name="battle_preview",arguments=args}}}}),
                Data(new{role="tool",tool_call_id="bp_h1",name="battle_preview",content=clockWire})
            };
            C(LiveClockedArmyNotice(srcCall,80,[toolHeaded],rows,headed),"PreviewLiveClock.Positive");
            C(!LiveClockedArmyNotice(srcCall,80,[toolHeaded],
                [rows[0],rows[1],Data(new{role="tool",tool_call_id="bp_h1",name="battle_preview",content=clockWire+" extra"})],headed),
                "PreviewLiveClock.TamperedClockRejected");
        }

        // 2. HistoricalPanel: bare clock, DiplomaticProposal decisions, WakeUp concurrent & null DV after mutation with rejected trailing peer.
        {
            string anchorBody="ERROR [Invalid] Order OrderFlyTo returned Invalid.";
            var stamp=Data(new{Schema=1,BodyChars=anchorBody.Length,BodySha256=Digest(anchorBody),
                InputFrame=3963,ReturnedFrame=3963,InputObservation=840,ReturnedObservation=842,
                InputCapturedAtUtc="2026-06-01T10:00:01Z",ReturnedCapturedAtUtc="2026-06-01T10:00:02Z"});
            string bare=anchorBody+"\n\n[T105 E0 turn response 7/80] 74 response(s) left including this one.";
            C(SharedHistoryClock(stamp,bare,105,0,7,3963,"Interactive"),"HistoryClock.BareInteractivePositive");
            string diplo=anchorBody+"\n[Dynamic Palette Update — Unmounted Action Tool(s): `attach_outpost`]\n\n[T103 E2 turn response 7/80] 74 response(s) left including this one. Tactical instructions from frames before T103 E2 F3963 have expired. Check current controls before acting. Your observed decisions at frame 3963: DiplomaticProposal 1:Treaty:Proposed.";
            C(SharedHistoryClock(stamp,diplo,103,2,7,3963,"Interactive"),"HistoryClock.DiploAndPalettePositive");
            C(!SharedHistoryClock(stamp,diplo.Replace("DiplomaticProposal 1:Treaty:Proposed","FreeForm Text"),103,2,7,3963,"Interactive"),
                "HistoryClock.FreeFormDecisionRejected");

            string startCore="[Player view T105 E0 F3954]\n[Panel page 1/1]\n## Nuclear Readiness Preview\nRead only.";
            string supHead="[Superseded T105 E0 F3954. Historical observation only. Use the current controls at F3963, or refresh before acting.]";
            string wire0=supHead+startCore["[Player view T105 E0 F3954]".Length..];
            string mutCore="SUCCESS: Buyout confirmed.";
            string wire2=anchorBody+"\n\n[T105 E0 turn response 7/80] 74 response(s) left including this one. Tactical instructions from frames before T105 E0 F3963 have expired. Check current controls before acting.";
            J MkTool(string id,string name,string args,string core,bool ok,string err,int inF,int retF,int inO,int retO,int ord,int ver)=>Data(new{
                ProviderCallSequence=200,Turn=105,EmpireIndex=0,Round=6,ToolName=name,ToolCallId=id,
                Succeeded=ok,ErrorCode=err,OrderRows=ord,VerifiedActions=ver,ArgumentsJson=args,
                Delivery=new{Schema=1,BodyChars=core.Length,BodySha256=Digest(core),
                    InputFrame=inF,ReturnedFrame=retF,InputObservation=inO,ReturnedObservation=retO,
                    InputCapturedAtUtc="2026-06-01T10:00:01Z",ReturnedCapturedAtUtc="2026-06-01T10:00:02Z"}});
            var sent=new[]{
                MkTool("t0","view_panel","{\"tab\":\"military\"}",startCore,true,"",3954,3954,835,835,0,0),
                MkTool("t1","city_buyout","{\"cityId\":\"1\"}",mutCore,true,"",3954,3963,835,840,1,1),
                MkTool("t2","air_command","{\"op\":\"fly_to\"}",anchorBody,false,"Invalid",3963,3963,840,842,1,0)
            };
            var first=Data(new{CallSequence=200,PhaseKind="Interactive",
                ReturnedToolDigests=sent.Select(k=>ToolDigest(k.S("ToolCallId"),k.S("ToolName"),k.S("ArgumentsJson"))).ToArray()});
            var nextNullDv=Data(new{CallSequence=205,PhaseKind="Interactive",DecisionView=(object?)null});
            var resumed=Data(new{InputFrame=3966,ReturnedFrame=3966,InputObservation=845,ReturnedObservation=845,
                InputCapturedAtUtc="2026-06-01T10:00:05Z"});
            var req=Data(new{messages=new object[]{
                new{role="assistant"},
                new{role="tool",tool_call_id="t0",content=wire0},
                new{role="tool",tool_call_id="t1",content=mutCore},
                new{role="tool",tool_call_id="t2",content=wire2}
            }});
            C(CompanionPanelCore(sent[0],wire0,sent,resumed,first,nextNullDv,req,3966,out var rest,out bool waited) && !waited && rest==startCore,
                "CompanionNullDvRejectedPeer.Positive");
            C(!CompanionPanelCore(sent[0],wire0,[sent[0],sent[2]],resumed,
                Data(new{CallSequence=200,PhaseKind="Interactive",
                    ReturnedToolDigests=new[]{ToolDigest("t0","view_panel","{\"tab\":\"military\"}"),ToolDigest("t2","air_command","{\"op\":\"fly_to\"}")}}),
                nextNullDv,Data(new{messages=new object[]{new{role="assistant"},new{role="tool",tool_call_id="t0",content=wire0},new{role="tool",tool_call_id="t2",content=wire2}}}),
                3966,out _,out _),
                "CompanionNullDvRejectedPeer.WithoutMutationRejected");
        }

        // 3. BattleNotice: 3-line Confirmation alert (newly created between before and after) for SUCCESS and ERROR.
        {
            J BView(int frame,bool hasBattle,int defSeat=0,string state="Confirmation")=>Data(new{
                Meta=new{GameId="g-306",LoadId="l-306",EmpireIndex=0,Turn=108,WorldWidth=153,WorldHeight=86,SandboxFrame=frame},
                Military=new{ActiveBattles=hasBattle ? new object[]{new{
                    BattleGuid=13515,BattleState=state,CurrentRound=0,BattleTileIndex=50*153+92,
                    AttackerEmpireIndex=2,DefenderEmpireIndex=defSeat,IsFinished=false,
                    ViewerTurn=new{OwnContenderVerified=true,EmpireIndex=0,BattleState=state}}} : Array.Empty<object>()}});
            const string cell="`battleId=\"13515\"` @ (92,50)";
            const string roles="State=`Confirmation`, Attacker=E2 (Japanese) vs Defender=E0 (You)";
            const string reply="SUCCESS: Army 10228 started ransacking at tile 8331. Completion has not been observed.";
            const string errReply="ERROR [PlayerPathUnavailable] A complete player route could not be confirmed.";
            string msg=Notice+cell+" ("+roles+") => Call `battle_command`\n"+Detail+cell+" | "+roles+", Round=`unknown/6`, YourConfirmReady=`False`\n"+SimNotice+"\n\n"+reply;
            string errMsg=Notice+cell+" ("+roles+") => Call `battle_command`\n"+Detail+cell+" | "+roles+", Round=`unknown/6`, YourConfirmReady=`False`\n"+SimNotice+"\n\n"+errReply;
            var b0=BView(6981,false);var b1=BView(6984,true);
            C(ActionBody(msg,b0,b1,0)==reply,"SimConfirmationAlert.SuccessPositive");
            C(ActionBody(errMsg,b0,b1,0,allowErrorPrefix:true)==errReply && ActionBody(errMsg,b0,b1,0,allowErrorPrefix:false)=="",
                "SimConfirmationAlert.ErrorPrefixGated");
            C(ActionBody(msg,b0,BView(6984,true,defSeat:1),0)=="" && ActionBody(msg,b0,BView(6984,false),0)=="",
                "SimConfirmationAlert.MismatchRejected");
        }

        // 4. DeniedMapReplay & LossAlert: mixed-MP, all-zero-MP, reinforcement edge, [Actor]+[Origin context], and loss alert.
        {
            var afterView=Data(new{
                Military=new{OwnArmies=new[]{
                    new{ArmyGuid=10306,CombatStrengthExact=120m},
                    new{ArmyGuid=10307,CombatStrengthExact=80m}
                }},
                Economy=new{UnitCollectionUpkeepExact=-350.0m}
            });
            string goodAlert="- **[LIVE SIMULTANEOUS-TURN OWN ARMY LOST ALERT]**: Army `10490` @ (64,70) [Str=`177`, Units=`3`] no longer listed in your current army roster. Cause and unit survival are unconfirmed. Live `OwnArmies=2` (`TotalStrength=200`, `UnitUpkeep=-350.0/t`). All HUD panels and map tools now reflect your live surviving roster.";
            C(AuthenticatedDeniedLossAlert(afterView,"10306",goodAlert),"DeniedLossAlert.Positive");
            C(!AuthenticatedDeniedLossAlert(afterView,"10306",goodAlert.Replace("TotalStrength=200","TotalStrength=201")),"DeniedLossAlert.WrongStrengthRejected");
            C(!AuthenticatedDeniedLossAlert(afterView,"10306",goodAlert.Replace("10490","10306")),"DeniedLossAlert.ActorSelfRejected");
            C(!AuthenticatedDeniedLossAlert(afterView,"10306",goodAlert.Replace("-350.0/t","-351.0/t")),"DeniedLossAlert.WrongUpkeepRejected");
        }

        // 5. StoppedMovement: LiveVisible fortified destination observation vs fogged/tampered.
        {
            J MakeStop(bool done,string destVis="LiveVisible",bool fortified=true)=>Data(new{
                Meta=new{GameId="g-306",LoadId="l-306",WorldWidth=76,WorldHeight=43,BridgeVersion="0.6.20",
                    Turn=106,EmpireIndex=2,SandboxFrame=done?4805:4782,SeatObservationSequence=done?120:119,
                    CapturedAtUtc=done?"2026-06-01T10:00:02Z":"2026-06-01T10:00:01Z"},
                UnavailableSections=Array.Empty<string>(),
                Military=new{
                    ActiveBattles=Array.Empty<object>(),
                    OwnArmies=new[]{new{ArmyGuid=10487,OwnerEmpireIndex=2,TileIndex=done?31*76+54:25*76+51,Column=done?54:51,Row=done?31:25,
                        GoToDestinationTileIndex=(int?)null,GoToDestinationTurn=(int?)null,CanMoveOnWater=true,SpawnType="Land",
                        OwnCondition=new{OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=false,CanFurtherGoToAction=false},
                        IsAutoExplore=false,IsLocked=false,MovementSpeed=8,UnitsTotalCount=1,
                        Units=new[]{new{UnitGuid=9901,MovementRatioExact=done?0.125m:1m,MovementRatio=done?0.125m:1m}}}}},
                Settlements=new[]{new{Districts=new[]{new{TileIndex=37*76+51,Column=51,Row=37,DefinitionName="Extension_Base_CityCenter",IsFortified=fortified}}}},
                Diplomacy=new{MajorRelations=Array.Empty<object>()},
                Map=new{HexTilesIncluded=true,ExploredTileCount=3,
                    ExploredTerritories=new[]{new{TerritoryIndex=10,OwnerEmpireIndex=2}},
                    ExploredHexTiles=new object[]{
                        new{TileIndex=25*76+51,Column=51,Row=25,VisibilityState="LiveVisible",TerritoryIndex=10,DistrictName=(string?)null,IsWater=false,NodeFlags="Stoppable"},
                        new{TileIndex=31*76+54,Column=54,Row=31,VisibilityState="LiveVisible",TerritoryIndex=10,DistrictName=(string?)null,IsWater=false,NodeFlags="Stoppable"},
                        new{TileIndex=37*76+51,Column=51,Row=37,VisibilityState=destVis,TerritoryIndex=10,DistrictName="Extension_Base_CityCenter",IsWater=false,NodeFlags="Stoppable"}
                    }}});
            int target=37*76+51;
            var tripVis=ShortTrip(MakeStop(false),MakeStop(true),2,"10487",target)!;
            string visBody="SUCCESS: Army `10487` moved from `(51,25)` to `(54,31)` and stopped short of `(51,37)` "+
                "(movement spent; see visible destination observations below). Inspect `map_hex(armyId=\"10487\")` before issuing the next order. "+
                "| Visible destination observations for (51,37): [Destination] visible district: Extension_Base_CityCenter; native IsFortified=True "+
                "Observed MP F4782 8/8 -> F4805 1/8. No active GoTo route. Map change across these observations (all sources) | NewlyRevealedHexes=`+0`.";
            C(tripVis!=null && StoppedText(tripVis,visBody)=="Complete","StoppedVisibleDest.Positive");
            C(tripVis!=null && StoppedText(tripVis,visBody.Replace("IsFortified=True","IsFortified=False"))=="Different","StoppedVisibleDest.TamperedFortifiedRejected");
            var tripFog=ShortTrip(MakeStop(false,"ExploredFogged"),MakeStop(true,"ExploredFogged"),2,"10487",target)!;
            C(tripFog!=null && tripFog.DestBlockerNote=="" && StoppedText(tripFog,visBody)=="Different","StoppedVisibleDest.FoggedRejected");
        }
    }
}
