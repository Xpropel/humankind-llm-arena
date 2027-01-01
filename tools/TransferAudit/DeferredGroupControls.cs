using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // Entirely in memory. No replacement of source checks, receipts, clocks or scores.
    static void DeferredGroupControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,Trial seed,
        J parameters,J nextPage,SimulationWitness nextSample)
    {
        OpeningRosterControls(check);
        void Case(bool value,string name)=>check(value,"transit.deferred-group."+name);
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        J Group(object? armyIds,object? origins=null,string outcome="Applied",int seat=1,int turn=8)=>
            D(new{Turn=turn,EmpireIndex=seat,Round=5,ActionId="fixture-later",ActionType="further_actions",
                OrderType="OrderFurtherActions",Outcome=outcome,Parameters=new{armyIds,origins=origins??"11,12"}});
        J Direct(string key)=>D(new{Turn=8,EmpireIndex=1,Outcome="Applied",ActionType="move_army",
            Parameters=new Dictionary<string,string>{{key,"44"}}});
        bool? Read(params J[] rows)=>DeferredIntervention(rows,8,1,"44");
        var yes=Group("7,44");
        var other=Group("7,444");
        var uncertain=Group("7,,44");
        Case(Read(yes)==true && Read(Group("44,955"))==true && Read(Group("44","11"))==true,"csv");
        Case(Read(other)==false && Read(Group("144,440"))==false && Read()==false,"not-a-substring");
        Case(Read(Group(new[]{"44","87"}))==true && Read(Group(new[]{1,44}))==true &&
            Read(Group(new[]{1,144},new[]{0,14}))==false,"json-membership");
        Case(DeferredIntervention([Group(new[]{9007199254740993UL,ulong.MaxValue})],8,1,
            "18446744073709551615")==true && DeferredIntervention([Group(new[]{9007199254740993UL,ulong.MaxValue})],
            8,1,"9007199254740992")==false,"exact-u64");
        Case(Read(Group("7,44",outcome:"PendingOrUnverified"))==true &&
            Read(Group("7,44",outcome:"Rejected"),Group("7,44",outcome:"NotGameOrder"),
                Group("7,44",outcome:"TurnControl"))==false,"disposition");
        Case(Read(Group("7,44",seat:0),Group("7,44",turn:7),Group("7,44",turn:9),
            Group(null,seat:2),Group(null,turn:9))==false,"other-seats-and-turns");
        Case(Read(uncertain,other)==null && Read(uncertain,yes)==true && Read(yes,uncertain)==true,"no-reset");
        foreach(string key in new[]{"armyGuid","attackerArmyGuid","sourceArmyGuid","targetArmyGuid"})
            Case(Read(uncertain,Direct(key))==true,"old-scalar-"+key);
        int malformed=0;
        foreach(var raw in new object?[]{null,""," ","-1,44","04,44","7, 44","7,,44",",44","44,","44,44",
            "7,7","0,44","7,44.0","44.0,71","7,1e4","[7,44]","7,18446744073709551616",44,true,
            new{Item=44},Array.Empty<int>(),new[]{44,44},new[]{"7","7"},new object[]{44,"7"},
            new object?[]{44,null},new[]{new[]{44}},new[]{"7,44"}})
            Case(Read(Group(raw))==null,"malformed-"+(++malformed));
        Case(Read(Parse(yes.GetRawText().Replace("\"7,44\"","[7,44.0]",StringComparison.Ordinal)))==null &&
            Read(Parse(yes.GetRawText().Replace("\"7,44\"","[7,44e0]",StringComparison.Ordinal)))==null,
            "no-number-coercion");
        Case(Read(edit(yes,n=>n["Parameters"]!.AsObject().Remove("armyIds")))==null &&
            Read(edit(yes,n=>n["Parameters"]=null))==null &&
            Read(edit(yes,n=>n["OrderType"]="Other"))==null && Read(edit(yes,n=>n["ActionType"]="other"))==null,
            "incomplete-binding");
        Case(Read(Group("7,444","11"))==null && Read(Group("7,444","11,-2"))==null &&
            Read(edit(other,n=>n["Parameters"]!.AsObject().Remove("origins")))==null,"partial-other-list");
        Case(Read(Parse(yes.GetRawText().Replace("\"armyIds\":","\"armyIds\":\"7,9\",\"armyIds\":",
            StringComparison.Ordinal)))==null,"duplicate-json-key");

        var (source,proof)=seed.directTargets.Single();
        var order=edit(seed.orders.Single(),n=>n["Parameters"]=JsonNode.Parse(parameters.GetRawText()));
        var index=D(new{Turn=8,Seat=1,ActionId="m",SandboxFrame=25,Stage="post_settle"});
        var manifest=D(new{Status="Completed",GameId="g",LastLoadId="l",LastRecordedTurn=8});
        var opening=edit(nextPage,n=>n["Meta"]!["Turn"]=9);
        string hash=Digest(opening.GetRawText());
        var next=nextSample with{Turn=9,Snapshot=edit(nextSample.Snapshot,n=>n["Turn"]=9)};
        Trial Fixture(J[] commands,bool page,bool sample)
        {
            var t=new Trial(new TransitControl(commands,seed.tools),[],[index],manifest)
                {referenceToken="synthetic",referenceDigest=Digest("synthetic")};
            t.outcomes.Add(source);t.directTargets.Add((source,proof));
            t.transitProofs[proof]=seed.transitProofs[proof];t.transitProviders.UnionWith([41,46]);
            t.directByView[proof.Post!]=seed.directByView[proof.Post!];
            if(page)t.NoteArmyOpening(opening,9,1,40,hash);
            if(sample){t.directByView[hash]=next;t.revisions[(9,40)]=[next.Snapshot];}
            return t;
        }
        J Run(string name,J[] commands,bool? blocked,bool page=true,bool sample=true)
        {
            var t=Fixture(commands,page,sample);
            var deferred=D(t.DeferredMoves());
            var row=deferred.List("Rows").Single();
            var envelope=D(t.TransitSummary(deferred));
            var item=envelope.List("Rows").Single();
            K exact=blocked==true?K.True:blocked==false?K.False:K.Null;
            string label=!page?"NoNextOpening":blocked==true?"InterveningOrder":
                blocked==null?"UnboundContinuationGroup":"AtRequestedTile";
            bool journey=page && sample && blocked==false;
            bool terminal=!page && sample && blocked==false;
            Case(row.P("Intervening").ValueKind==exact && row.S("Status")==label &&
                item.S("LaterObservation")==label && row.S("Immediate")=="InTransit" &&
                row.B("SpecificReceipt") && item.S("PreviousTerminalVerdict")=="InTransit",name+"-labels");
            Case(row.P("NextTile").Known()==page && (!page || row.I("NextTile")==18 && row.P("SameRoute").ValueKind==K.False) &&
                row.P("SameSimulationPosition").Known()==(page && sample) &&
                (!page || !sample || row.B("SameSimulationPosition")),name+"-observations");
            Case(row.P("OpeningJourney").Known()==journey && (!journey || row.At("OpeningJourney.State").Value()=="Match") &&
                item.S("NextOpening")==(journey?"OnSelectedTile":"") && !row.P("Reissue").Known() &&
                row.P("OperatorFollowup").Known()==terminal && item.P("OperatorOnly").Known()==terminal,
                name+"-no-new-link");
            Case(t.checks.Count==0 && ReferenceEquals(t.outcomes.Single(),source) && !ConfirmedTarget((source,proof)) &&
                envelope.B("DiagnosticOnly") && envelope.I("Active")==1 && envelope.I("Eligible")==1 &&
                item.B("ConfirmedNewOrChangedWithNextReceipt") && !item.B("CleanFramePair") &&
                !deferred.GetRawText().Contains("fixture-later") && !envelope.GetRawText().Contains("fixture-later") &&
                !deferred.GetRawText().Contains("931741908537259") && !envelope.GetRawText().Contains("931741908537259"),
                name+"-isolation");
            return deferred;
        }
        var clean=Run("before-only",[yes,order],false);
        Case(clean.GetRawText()==Run("not-selected",[order,other],false).GetRawText(),"other-unchanged");
        Case(clean.GetRawText()==Run("scope-only",[order,Group(null,seat:2),Group("44,7",turn:9)],false).GetRawText(),
            "same-id-another-scope");
        Run("after",[order,Group("44,931741908537259")],true);
        Run("same-round",[order,edit(yes,n=>n["Round"]=4)],true);
        Run("later-phase",[order,edit(yes,n=>{n["Round"]=1;n["SubPhaseIndex"]=3;})],true);
        Run("earlier-direct",[order,Direct("sourceArmyGuid"),uncertain],true);
        Run("pending",[order,Group(new[]{7,44},outcome:"PendingOrUnverified")],true);
        Run("ambiguous",[order,uncertain],null);
        Run("confirmed-without-native",[order,yes],true,true,false);
        Run("unknown-without-native",[order,uncertain],null,true,false);
        var operatorOnly=Run("terminal",[order],false,false);
        Run("terminal-intervened",[order,yes],true,false);
        Run("terminal-unknown",[order,uncertain],null,false);
        Run("no-later-reading",[order,uncertain],null,false,false);
        Run("no-later-after-selection",[order,yes],true,false,false);

        // Defensive summary checks. Even a contradictory nested reading cannot clear a missing gate.
        var probe=Fixture([order],true,true);
        foreach(string status in new[]{"RouteStillActive","ElsewhereOrRouteChanged"}){
            var changed=edit(clean,n=>n["Rows"]![0]!["Status"]=status);
            var blocked=edit(changed,n=>n["Rows"]![0]!["Intervening"]=null);
            var no=D(probe.TransitSummary(blocked)).List("Rows").Single();
            Case(no.S("LaterObservation")=="UnboundContinuationGroup" && no.S("NextOpening")=="",
                "summary-label-"+status);
        }
        foreach(string mode in new[]{"null","absent","text","numeric","blocked"}){
            J Alter(J doc)=>edit(doc,n=>{
                var r=n["Rows"]![0]!.AsObject();
                switch(mode){
                    case "absent":r.Remove("Intervening");break;
                    case "text":r["Intervening"]="false";break;
                    case "numeric":r["Intervening"]=0;break;
                    case "blocked":r["Intervening"]=true;break;
                    default:r["Intervening"]=null;break;
                }
            });
            var mapped=D(probe.TransitSummary(Alter(clean))).List("Rows").Single();
            var end=D(probe.TransitSummary(Alter(operatorOnly))).List("Rows").Single();
            Case(mapped.S("LaterObservation")==(mode=="blocked"?"InterveningOrder":"UnboundContinuationGroup") &&
                mapped.S("NextOpening")=="" && !end.P("OperatorOnly").Known() &&
                end.S("LaterObservation")=="NoNextOpening","summary-"+mode);
        }
    }

    static void OpeningRosterControls(Action<bool,string> check)
    {
        void Case(bool value,string name)=>check(value,"transit.opening-roster."+name);
        var trial=new Trial(new TransitControl([],[]));
        const string text="""
            {"Meta":{"WorldWidth":7,"WorldHeight":4},"Map":{"ExploredHexTiles":[{"TileIndex":8}]},
             "Military":{"OwnArmies":[
                {"ArmyGuid":18446744073709551615,"OwnerEmpireIndex":1,"TileIndex":8,"Column":1,"Row":1,
                 "GoToDestinationTileIndex":12,"OwnCondition":{"HasGoToAction":true},
                 "Units":[{"UnitGuid":"82","Name":"Probe\u0031","MovementRatioExact":0.5000,"Value":2e-5}]},
                {"ArmyGuid":"18","OwnCondition":{"HasGoToAction":false},"GoToDestinationTileIndex":null},
                {"ArmyGuid":"18","OwnCondition":{"HasGoToAction":null}}]}}
            """;
        // Parse returns a cloned root, as in the verified opening reader.
        var view=Parse(text);
        var original=view.P("Military").List("OwnArmies").ToArray();
        string hash=Digest(text).ToLowerInvariant();
        trial.NoteArmyOpening(view,3,1,11,hash);
        var opening=trial.armyOpenings[(3,1)];
        var rows=opening.Published;
        // JsonElement equality checks backing document and index, not JSON contents.
        Case(rows.Length==3 && rows.Zip(original).All(p=>!p.First.Equals(p.Second)),"detached");
        Case(rows.Select(x=>x.GetRawText()).SequenceEqual(original.Select(x=>x.GetRawText())),"exact-row-text");
        Case(opening.Frame==11 && opening.Width==7 && opening.Height==4 && opening.ViewHash==hash,"source-identity");
        Case(opening.Rows.SequenceEqual(original.Select(ArmyMark)) &&
            opening.Rows[0]==new ArmyEnd("18446744073709551615",1,8,1,1,12,true),"exact-marks");
        Case(opening.Rows.Count(x=>x.Id=="18")==2 && opening.Rows[1].Moving==false &&
            opening.Rows[2].Moving==null,"duplicates-and-unknown");
        foreach(string page in new[]{"{}", """{"Military":{"OwnArmies":null}}""", """{"Military":{"OwnArmies":{}}}"""})
            trial.NoteArmyOpening(Parse(page),4,1,15,hash);
        Case(!trial.armyOpenings.ContainsKey((4,1)),"absent-or-invalid");
        trial.NoteArmyOpening(Parse("""{"Military":{"OwnArmies":[]}}"""),4,1,15,hash);
        var empty=trial.armyOpenings[(4,1)];
        Case(empty.Published.Length==0 && empty.Rows.Length==0 && trial.armyOpenings.Count==2,"empty");
    }
}
