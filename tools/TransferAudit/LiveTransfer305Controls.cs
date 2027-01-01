using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    void LiveTransfer305Controls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        static J Data(object value)=>JsonSerializer.SerializeToElement(value);
        void C(bool pass,string id)=>check(pass,"LiveTransfer305."+id);

        // 1. CompanionPanel trailing read-only tail after intermediate mutating peer (+1 observation refresh at same frame).
        {
            string startCore="[Player view T100 E0 F181]\n[Panel page 1/1]\n## Nuclear Readiness Preview | E0 T100 F181\nRead only.";
            string supHead="[Superseded T100 E0 F181. Historical observation only. Use the current controls at F190, or refresh before acting.]";
            string wire0=supHead+startCore["[Player view T100 E0 F181]".Length..];
            string mutCore="SUCCESS Queue edits confirmed.";
            string anchorCore="Read-only refresh after CatalogChanged.\n## Compact Placement Preview";
            string anchorFooter="\n\n[T100 E0 turn response 13/80] 68 response(s) left including this one. Tactical instructions from frames before T100 E0 F190 have expired. Check current controls before acting.";
            string wire2=anchorCore+anchorFooter;

            J MakeTool(string id,string name,string args,string core,int inF,int retF,int inO,int retO,int ord,int ver)=>Data(new{
                ProviderCallSequence=52,Turn=100,EmpireIndex=0,Round=12,ToolName=name,ToolCallId=id,
                Succeeded=true,OrderRows=ord,VerifiedActions=ver,ArgumentsJson=args,
                Delivery=new{Schema=1,BodyChars=core.Length,BodySha256=Digest(core),
                    InputFrame=inF,ReturnedFrame=retF,InputObservation=inO,ReturnedObservation=retO}});
            J[] MakeSent(J mid,J end)=>[
                MakeTool("t0","view_panel","{\"tab\":\"military\",\"targetId\":\"nuclear:10797:90,32\"}",startCore,181,181,65,65,0,0),
                mid,
                end
            ];
            J MakeFirst(J[] s)=>Data(new{CallSequence=52,PhaseKind="Interactive",
                ReturnedToolDigests=s.Select(k=>ToolDigest(k.S("ToolCallId"),k.S("ToolName"),k.S("ArgumentsJson"))).ToArray()});
            var nextCall=Data(new{CallSequence=57,PhaseKind="Interactive"});
            var resumed=Data(new{InputFrame=190,ReturnedFrame=190,InputObservation=72,ReturnedObservation=72});
            J MakeReq(J[] s)=>Data(new{messages=new object[]{
                new{role="assistant"},
                new{role="tool",tool_call_id=s[0].S("ToolCallId"),content=wire0},
                new{role="tool",tool_call_id=s[1].S("ToolCallId"),content=mutCore},
                new{role="tool",tool_call_id=s[2].S("ToolCallId"),content=wire2}
            }});

            var midGood=MakeTool("t1","city_queue","{\"cityId\":\"9381\"}",mutCore,181,190,65,71,1,1);
            var endGood=MakeTool("t2","map_city","{\"cityId\":\"4967\"}",anchorCore,190,190,72,72,0,0);
            var sentGood=MakeSent(midGood,endGood);
            bool okPos=CompanionPanelCore(sentGood[0],wire0,sentGood,resumed,MakeFirst(sentGood),nextCall,MakeReq(sentGood),190,out var restored,out bool waited);
            C(okPos && !waited && restored==startCore,"CompanionTrailingReadOnly.Positive");

            var midNoMut=MakeTool("t1","map_city","{\"cityId\":\"9381\"}",mutCore,181,190,65,71,0,0);
            var sentNoMut=MakeSent(midNoMut,endGood);
            C(!CompanionPanelCore(sentNoMut[0],wire0,sentNoMut,resumed,MakeFirst(sentNoMut),nextCall,MakeReq(sentNoMut),190,out _,out _),
                "CompanionTrailingReadOnly.NoMutationRejected");

            var endObsJump=MakeTool("t2","map_city","{\"cityId\":\"4967\"}",anchorCore,190,190,73,73,0,0);
            var sentObsJump=MakeSent(midGood,endObsJump);
            C(!CompanionPanelCore(sentObsJump[0],wire0,sentObsJump,resumed,MakeFirst(sentObsJump),nextCall,MakeReq(sentObsJump),190,out _,out _),
                "CompanionTrailingReadOnly.ObsGapTwoRejected");

            var endMutTool=MakeTool("t2","city_queue","{\"cityId\":\"4967\"}",anchorCore,190,190,72,72,0,0);
            var sentMutTool=MakeSent(midGood,endMutTool);
            C(!CompanionPanelCore(sentMutTool[0],wire0,sentMutTool,resumed,MakeFirst(sentMutTool),nextCall,MakeReq(sentMutTool),190,out _,out _),
                "CompanionTrailingReadOnly.NonReadOnlyAnchorRejected");

            // Concurrent post-DecisionView advancement (F190 stamped on DecisionView, then another seat advances F190->F229 before next tool runs).
            string dvUtc="2030-01-01T00:01:00.1234567+00:00";
            string dvLocal="2030-01-01T08:01:00.1234567+08:00";
            string laterUtc="2030-01-01T00:02:00.1234567+00:00";
            var endStamped=edit(endGood,n=>{n["Delivery"]!["InputCapturedAtUtc"]=dvUtc;n["Delivery"]!["ReturnedCapturedAtUtc"]=dvUtc;});
            var sentConc=MakeSent(midGood,endStamped);
            var nextConc=Data(new{CallSequence=57,PhaseKind="Interactive",
                DecisionView=new{Schema=1,Turn=100,Seat=0,Frame=190,SeatObservation=72,CapturedAtUtc=dvLocal}});
            var resumedConc=Data(new{InputFrame=229,ReturnedFrame=232,InputObservation=75,ReturnedObservation=76,InputCapturedAtUtc=laterUtc});
            bool okConc=CompanionPanelCore(sentConc[0],wire0,sentConc,resumedConc,MakeFirst(sentConc),nextConc,MakeReq(sentConc),229,out var concRestored,out bool concWaited);
            C(okConc && !concWaited && concRestored==startCore,"CompanionConcurrentDecision.Positive");
            C(!CompanionPanelCore(sentConc[0],wire0,sentConc,resumedConc,MakeFirst(sentConc),
                edit(nextConc,n=>n["DecisionView"]!["SeatObservation"]=71),MakeReq(sentConc),229,out _,out _),
                "CompanionConcurrentDecision.WrongObsRejected");
            C(!CompanionPanelCore(sentConc[0],wire0,sentConc,resumedConc,MakeFirst(sentConc),
                edit(nextConc,n=>n["DecisionView"]!["CapturedAtUtc"]="2030-01-01T08:01:01.1234567+08:00"),MakeReq(sentConc),229,out _,out _),
                "CompanionConcurrentDecision.WrongTimestampRejected");
            C(!CompanionPanelCore(sentConc[0],wire0,sentConc,
                edit(resumedConc,n=>n["InputObservation"]=72),MakeFirst(sentConc),nextConc,MakeReq(sentConc),229,out _,out _),
                "CompanionConcurrentDecision.StaleResumedObsRejected");
        }

        // 2. NativeRoster army+squadron union helper positive & negative controls.
        {
            var armies=Data(new[]{new{ArmyGuid=101,OwnerEmpireIndex=0,TileIndex=10,TerritoryIndex=1}});
            var squadrons=Data(new[]{new{SquadronGuid=10797,OwnerEmpireIndex=0,TileIndex=710,TerritoryIndex=85}});
            bool okMerge=MergeRosterEntries(armies,"ArmyGuid",squadrons,"SquadronGuid",0,out var combined);
            C(okMerge && combined.Length==2 && combined[0].Id=="101" && combined[1].Id=="10797" &&
              combined[1].Row.I("TileIndex")==710 && combined[1].Row.I("TerritoryIndex")==85,"NativeRosterSquadronUnion.Positive");

            var wrongSeat=Data(new[]{new{SquadronGuid=10797,OwnerEmpireIndex=1,TileIndex=710,TerritoryIndex=85}});
            C(!MergeRosterEntries(armies,"ArmyGuid",wrongSeat,"SquadronGuid",0,out _),"NativeRosterSquadronUnion.WrongSeatRejected");

            var duplicateId=Data(new[]{new{SquadronGuid=101,OwnerEmpireIndex=0,TileIndex=710,TerritoryIndex=85}});
            C(!MergeRosterEntries(armies,"ArmyGuid",duplicateId,"SquadronGuid",0,out _),"NativeRosterSquadronUnion.OverlapIdRejected");

            var zeroId=Data(new[]{new{SquadronGuid=0,OwnerEmpireIndex=0,TileIndex=710,TerritoryIndex=85}});
            C(!MergeRosterEntries(armies,"ArmyGuid",zeroId,"SquadronGuid",0,out _),"NativeRosterSquadronUnion.ZeroIdRejected");
        }

        // 3. CompareFacilities with verified CityBesieged SuspendedExtractorIdentity aligns active Extractors while unverified rejects.
        {
            var activeRow=new{Id=2643,Column=0,Row=1,Territory=13,Definition="Extension_Base_Luxury",Ledger="Luxury20",Resource="Resource20",
                Inactive="None",Access=1000,Produced=1000,DepositAmount=1000,LocalProduced=1000};
            var suspRow=new{Id=8921,Column=1,Row=1,Territory=13,Definition="Extension_Base_Luxury",Ledger="Luxury21",Resource="Resource21",
                Inactive="CityBesieged",Listed=false};
            var town=new{Id=2318,Status="City",Column=2,Row=1,Extractors=new[]{activeRow},UnlistedExtractors=(object?)null,
                Updated=20,UnlistedExtractorGuard="ResourceClock",ResourceClockKind="Unset",SuspendedExtractorIdentity=new[]{suspRow}};
            var sim=Data(new{Seat=1,Frame=22,ExtractorReadback=1,SuspendedIdentityReadback=1,UnlistedExtractorReadback=1,Settlements=new[]{town}});

            var activeDist=new{TileIndex=4,Column=0,Row=1,DistrictGuid=2643,ExtractResource=true,DefinitionName=activeRow.Definition,InactiveFlags="None",Status="Active"};
            var suspDist=new{TileIndex=5,Column=1,Row=1,DistrictGuid=8921,ExtractResource=true,DefinitionName=suspRow.Definition,InactiveFlags="CityBesieged",Status="Inactive"};
            var activeOpt=new{TileIndex=4,Column=0,Row=1,TerritoryIndex=13,ResourceName=activeRow.Resource,NormalizedResourceId=activeRow.Ledger,
                ExtractorDefinitionName=activeRow.Definition,AlreadyExtracted=true};
            var suspOpt=new{TileIndex=5,Column=1,Row=1,TerritoryIndex=13,ResourceName=suspRow.Resource,NormalizedResourceId=suspRow.Ledger,
                ExtractorDefinitionName=suspRow.Definition,AlreadyExtracted=true};
            var city=new{SettlementGuid=2318,Column=2,Row=1,TileIndex=6,Status="City",
                Districts=new[]{activeDist,suspDist},DepositDevelopmentOptions=new[]{activeOpt,suspOpt}};
            var hexActive=new{TileIndex=4,Column=0,Row=1,TerritoryIndex=13,ResourceDepositIndex=2,ResourceDepositName=activeRow.Resource,
                VisibleDistrictGuid=2643,VisibilityState="LiveVisible",DistrictName=activeRow.Definition};
            var hexSusp=new{TileIndex=5,Column=1,Row=1,TerritoryIndex=13,ResourceDepositIndex=3,ResourceDepositName=suspRow.Resource,
                VisibleDistrictGuid=8921,VisibilityState="LiveVisible",DistrictName=suspRow.Definition};
            var depSusp=new{TileIndex=5,Column=1,Row=1,TerritoryIndex=13,OwnerEmpireIndex=1,DepositIndex=3,ResourceName=suspRow.Resource,
                HasExtractor=true,ExtractorStateKnown=true,ProvidedAccessCount=1};
            var region=new{TerritoryIndex=13,OwnerEmpireIndex=1,SettlementGuid=2318,ExploredResourceDeposits=new[]{depSusp}};
            var balActive=new{Name=activeRow.Ledger,MapResourceName=activeRow.Resource,ProducedAccessCount=1m,TotalAccessCountExact=1m,IsDiscovered=true,HasAppeared=true};
            var balSusp=new{Name=suspRow.Ledger,MapResourceName=suspRow.Resource,ProducedAccessCount=0m,TotalAccessCountExact=0m,IsDiscovered=true,HasAppeared=true};
            var view=Data(new{
                Meta=new{Turn=100,EmpireIndex=1,IsAlive=true,WorldWidth=4,WorldHeight=4,SandboxFrame=21,SeatObservationSequence=50},
                UnavailableSections=Array.Empty<int>(),
                Economy=new{Resources=new[]{balActive,balSusp}},
                Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{hexActive,hexSusp},ExploredTerritories=new[]{region}},
                Settlements=new[]{city}});

            checks.Clear();
            CompareFacilities(view,sim,100,1,21,1000,true,true,identityChannel:true);
            C(checks.Any(c=>c.Stage=="SuspendedIdentity" && c.Key=="2318.InactiveOnly" && c.Status=="Match") &&
              checks.Any(c=>c.Stage=="SimulationExtractors" && c.Key=="2318.DistrictAndResource" && c.Status=="Match"),
                "SuspendedBesiegedExtractors.Positive");

            checks.Clear();
            CompareFacilities(view,sim,100,1,21,1000,true,true,identityChannel:false);
            C(checks.Any(c=>c.Stage=="SuspendedIdentity" && c.Status=="Unavailable") &&
              checks.Any(c=>c.Stage=="SimulationExtractors" && c.Status=="Mismatch"),
                "SuspendedBesiegedExtractors.NoChannelRejected");

            checks.Clear();
            CompareFacilities(view,edit(sim,n=>n["Settlements"]![0]!["SuspendedExtractorIdentity"]![0]!["Listed"]=true),100,1,21,1000,true,true,identityChannel:true);
            C(checks.Any(c=>c.Stage=="SuspendedIdentity" && c.Status=="Mismatch") &&
              checks.Any(c=>c.Stage=="SimulationExtractors" && c.Status=="Mismatch"),
                "SuspendedBesiegedExtractors.ListedCorruptRejected");

            C(AlignFacility(sim.List("Settlements").Single(),view.List("Settlements").Single(),view.P("Economy"),4,4,1000)=="Mismatch",
                "SuspendedBesiegedExtractors.RawAlignPreserved");
            checks.Clear();
        }

        // 4. CompareRouteClock 0-MP saved multi-turn path alignment positive & negative controls.
        {
            var motion=new{Id=10387,Viewer=3,Column=2,Row=1,Active=true,Destination=15,FinalNodeTurn=8,ActionStart=0,
                Units=new[]{new{Id=10386,Movement=0,Health=1000}}};
            var own=new{ArmyGuid=10387,OwnerEmpireIndex=3,Column=2,Row=1,TileIndex=6,GoToDestinationTileIndex=15,
                GoToDestinationTurn=6,OwnCondition=new{HasGoToAction=true},
                Units=new[]{new{UnitGuid=10386,MovementRatio=0m,MovementRatioExact=0m}}};
            var view=Data(new{Meta=new{EmpireIndex=3,Turn=100,SandboxFrame=21,WorldWidth=4,WorldHeight=4},Military=new{OwnArmies=new[]{own}}});
            var src=Data(new{Seat=3,Simulation=new{Seat=3,Frame=22,RouteTimeReadback=1,TravelReadback=1,Travel=new[]{motion}},
                OwnArmies=new[]{new{Id=10387,TileIndex=6,TargetTile=15,RouteTurn=6}}});

            void RunClock(J v,J s){checks.Clear();CompareRouteClock(v,s,100,3,21,true);}
            RunClock(view,src);
            C(checks.Count==2 && checks.All(c=>c.Status=="Match"),"ZeroMpSavedRoute.Positive");

            RunClock(view,edit(src,n=>n["Simulation"]!["Travel"]![0]!["Units"]![0]!["Movement"]=1000));
            C(checks.Any(c=>c.Key=="10387.Timing" && c.Status=="Mismatch"),"ZeroMpSavedRoute.NonZeroNativeMpRejected");

            RunClock(edit(view,n=>n["Military"]!["OwnArmies"]![0]!["Units"]![0]!["MovementRatioExact"]=0.5m),src);
            C(checks.Any(c=>c.Key=="10387.Timing" && c.Status=="Mismatch"),"ZeroMpSavedRoute.NonZeroPlayerMpRejected");

            var offByTwoView=edit(view,n=>n["Military"]!["OwnArmies"]![0]!["GoToDestinationTurn"]=5);
            var offByTwoSrc=edit(src,n=>n["OwnArmies"]![0]!["RouteTurn"]=5);
            RunClock(offByTwoView,offByTwoSrc);
            C(checks.Any(c=>c.Key=="10387.Timing" && c.Status=="Mismatch"),"ZeroMpSavedRoute.OffByTwoRejected");

            var shortView=edit(view,n=>n["Military"]!["OwnArmies"]![0]!["GoToDestinationTurn"]=0);
            var shortSrc=edit(src,n=>{n["Simulation"]!["Travel"]![0]!["FinalNodeTurn"]=2;n["OwnArmies"]![0]!["RouteTurn"]=0;});
            RunClock(shortView,shortSrc);
            C(checks.Any(c=>c.Key=="10387.Timing" && c.Status=="Mismatch"),"ZeroMpSavedRoute.ShortRouteRejected");
            checks.Clear();
        }
    }
}
