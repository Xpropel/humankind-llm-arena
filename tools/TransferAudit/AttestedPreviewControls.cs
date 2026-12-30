using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void AttestedPreviewControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        ArmyRequestNoticeControls(check,edit);
        int index=0;
        void Verify(bool ok)=>check(ok,"251.preview-origin."+(++index));
        const string stamp="2026-12-27T11:07:50.0000000Z",header="[Player view T11 E1 F23]\n";
        const string notice="- Current observations updated\n  - Current seat\n\n";
        const string routed="## Battle Preview (READ-ONLY, no order dispatched): Army \u0060"+"33\u0060 @(1,2) -> Army \u0060"+"44\u0060 @(2,5)\n"+
            "- Direct attack order = UNVERIFIED. No order sent.\n- Origin tile=318 PathResultStatus=Success frame=28\n"+
            "[DirectEngagementPreview] Status=NotChecked at the army's current position. No order sent.\n"+
            "[ApproachRoutePreview] Status=Confirmed maxTurns=2 — EntireRouteVisible preserved; no fog path revealed. "+
            "Matchup=Confirmed at approach tile 318. Pathfinding did not validate a movement attack order.\n"+
            "[BattleCreationEligibility] Visible=true@F28 | Previewable=true | DirectOrderValid=unverified@F28 | GoToOrderValid=unverified | PublicReason=none";
        const string denied="ERROR [BattlePreviewUnavailable]: no approach.\n"+
            "- UnavailableReason=\u0060ApproachUnavailable\u0060. No combat verdict was returned. NO order was dispatched.\n"+
            "[ApproachRoutePreview] Status=Unavailable\nGoToOrderValid=unknown";
        object Seal(string s)=>new{Chars=s.Length,Sha256=Digest(s)};
        J Proof(string heading,string prefix,string text,bool success,bool attested){
            const string args="{\"armyId\":\"33\",\"maxTurns\":2}";
            string full=heading+prefix+text;
            var j=JsonSerializer.SerializeToElement(new{ToolName="battle_preview",ToolCallId="b1",Turn=11,EmpireIndex=1,Round=4,
                ProviderCallSequence=15,OrderRows=0,VerifiedActions=0,PendingVerification=false,IsEndTurnGate=false,
                Succeeded=success,ErrorCode=success?"":"BattlePreviewUnavailable",
                StateDiffSummary=FirstAlertLine(prefix+text),ArgumentsJson=args,
                Delivery=new{Schema=1,InputFrame=23,ReturnedFrame=23,InputObservation=123,ReturnedObservation=123,
                    InputCapturedAtUtc=stamp,ReturnedCapturedAtUtc=stamp,BodyChars=full.Length,BodySha256=Digest(full),
                    PanelAlert=new{Schema=1,ToolDigest=ToolDigest("b1","battle_preview",args),HeaderChars=heading.Length,
                        Leading=Seal(prefix),Answer=Seal(text)}}});
            return attested?j:edit(j,x=>x["Delivery"]!.AsObject().Remove("PanelAlert"));
        }
        foreach(bool success in new[]{true,false})foreach(string head in new[]{"",header})foreach(string prefix in new[]{"",notice}){
            string reply=success?routed:denied;
            string text=head+prefix+reply;
            var good=Proof(head,prefix,reply,success,prefix!="");
            string expected=success?"Separated":"Withheld";
            Verify(BoundPreviewOrder(good,text)==expected);
            foreach(string k in new[]{"InputObservation","ReturnedObservation","InputCapturedAtUtc","ReturnedCapturedAtUtc",
                "InputFrame","ReturnedFrame","BodySha256","BodyChars","Schema"})
                Verify(BoundPreviewOrder(edit(good,x=>x["Delivery"]!.AsObject().Remove(k)),text)=="Unbound");
            foreach(string k in new[]{"InputObservation","ReturnedObservation","InputFrame","ReturnedFrame"})
                Verify(BoundPreviewOrder(edit(good,x=>x["Delivery"]![k]=27),text)=="Unbound");
            foreach(string k in new[]{"InputCapturedAtUtc","ReturnedCapturedAtUtc"})
                Verify(BoundPreviewOrder(edit(good,x=>x["Delivery"]![k]="2026-12-27T12:00:00Z"),text)=="Unbound");
            Verify(BoundPreviewOrder(edit(good,x=>x.AsObject().Remove("Succeeded")),text)=="Unbound");
            Verify(BoundPreviewOrder(edit(good,x=>x["Succeeded"]="false"),text)=="Unbound");
            Verify(BoundPreviewOrder(good,text+" extra")=="Unbound");
            if(prefix.Length>0){
                Verify(BoundPreviewOrder(edit(good,x=>x["Delivery"]!.AsObject().Remove("PanelAlert")),text)=="Unbound");
                Verify(BoundPreviewOrder(edit(good,x=>x["Delivery"]!["PanelAlert"]!["ToolDigest"]=Digest("other")),text)=="Unbound");
                Verify(BoundPreviewOrder(edit(good,x=>x["StateDiffSummary"]="other"),text)=="Unbound");
            }
            foreach(string forged in new[]{header+header,"[Panel input T11 E1 F23]\n",header.Replace("T11","T12"),
                header.Replace("E1","E2"),header.Replace("F23","F24")}){
                var row=Proof(forged,prefix,reply,success,prefix.Length>0);
                Verify(BoundPreviewOrder(row,forged+prefix+reply)=="Unbound");
            }
            foreach(string altered in new[]{"- Unseparated\r\n\r\n"+reply,"- Unseparated\n \n"+reply,"- Unseparated\n"+reply,
                reply+"\nThis exact read has failed 1 times in this player session.",reply+"\n[Rechecked. Same displayed values as response 2, F3.]"})
                Verify(BoundPreviewOrder(Proof(head,"",altered,success,false),head+altered)=="Unbound");
        }
        // Recompute the outer digest after every edit. These checks exercise
        // the content of the refusal rather than a failed envelope hash.
        const string unavailable="ERROR [BattlePreviewUnavailable]: Cannot confirm this route in the current player view.\r\n"+
            "- UnavailableReason=\u0060ApproachUnavailable\u0060. No combat verdict was returned.\r\n"+
            "- READ-ONLY: NO order was dispatched and no attack semantics were changed.\r\n";
        const string oldRetry="- Next steps: verify the target with \u0060map_hex\u0060/\u0060view_panel(tab=\"military\")\u0060 and retry.";
        const string newRetry="- Next steps: The current view establishes neither a route nor a blocker. Check the army position and target visibility.";
        const string center="\nThe city selector targets the city center. A direct preview requires adjacency to that center. "+
            "Changing route options cannot change the army's current position. Wait for a change in position or visibility before repeating this preview.";
        const string own="\nThe requested approach has no visible result. Neither a path nor a blocker is established. "+
            "An AttackArmy menu check does not validate a route. For an occupied destination, review the tool card option for allowing a foreign army at the endpoint. "+
            "A direct preview requires adjacency. Omitting route fields here would still leave the army out of reach. "+
            "Keep the target visible and refresh the army position before another attempt.";
        const string blocks="\r\n[DirectEngagementPreview] Status=NotAdjacent — Attacker is not adjacent to the target tile for a direct preview without movement. No order sent.\r\n"+
            "[ApproachRoutePreview] Status=Unavailable — EntireRouteVisible preserved; no fog path revealed.\n"+
            "[BattleCreationEligibility] Visible=unknown@F? | Previewable=unknown | DirectOrderValid=unknown@F? | GoToOrderValid=unknown | PublicReason=ApproachUnavailable";
        bool Held(string content,bool city){
            string json=city?"{\"armyId\":\"33\",\"targetCityId\":\"77\",\"maxTurns\":2}":"{\"armyId\":\"33\",\"targetArmyId\":\"88\",\"maxTurns\":2}";
            string heading=content.StartsWith(header,StringComparison.Ordinal)?header:"";
            var row=edit(Proof(heading,"",content[heading.Length..],false,false),x=>x["ArgumentsJson"]=json);
            return BoundPreviewOrder(row,content)=="Withheld";
        }
        foreach(var (steps,city) in new[]{(oldRetry,true),(oldRetry+own,false),(newRetry,true),(newRetry+own,false),(newRetry+center,true)}){
            string s=unavailable+steps+blocks;
            Verify(Held(s,city));
            foreach(string bad in new[]{s.Replace("=unknown | PublicReason","=unknownX | PublicReason"),
                s.Replace("Status=Unavailable","Status=UnavailableExtra"),s.Replace("Status=NotAdjacent","Status=Confirmed"),
                s.Replace("Previewable=unknown","Previewable=true"),s.Replace("DirectOrderValid=unknown","DirectOrderValid=true"),
                s.Replace("PublicReason=ApproachUnavailable","PublicReason=none"),s+"\nDirectOrderValid=true",s+"\nOrdersSent=1"})
                Verify(!Held(bad,city));
        }
        Verify(!Held(unavailable+newRetry+center+blocks,false));
        const string marker="\nInput T11 E1 F23 | Own army 33 at (1,2). Route remains unconfirmed.";
        string fullCity=unavailable+newRetry+center+marker+blocks;
        Verify(Held(fullCity,true));
        Verify(Held(header+fullCity,true));
        Verify(!Held(fullCity,false));
        foreach(string wrong in new[]{marker+marker,marker+" ",marker.Replace("11","12"),marker.Replace("E1","E0"),
            marker.Replace("F23","F24"),marker.Replace("33","34"),marker.Replace("33","033"),
            marker.Replace("(1","(-1"),marker.Replace(",2",",02"),marker.Replace(",2",",2000000"),
            marker.Replace("(1","( 1"),marker.Replace("unconfirmed","confirmed"),marker+" PublicReason=Success",
            marker.Replace("Own army","Target army"),marker.Replace("F23","F023")})
            Verify(!Held(fullCity.Replace(marker,wrong),true));
        Verify(!Held(unavailable+newRetry+marker+blocks,true));
        Verify(!Held(unavailable+newRetry+marker+center+blocks,true));
        Verify(!Held(fullCity.Replace("NotAdjacent","Unavailable"),true));
        Verify(!Held(fullCity.Replace("GoToOrderValid=unknown","GoToOrderValid=true"),true));
        var visible=new byte[]{0,2};
        var seen=JsonSerializer.SerializeToElement(new{Turn=11,Frame=23,Tiles=16,Seats=new[]{new{
            Seat=1,ExploredMask=visible,VisibleMask=visible,OwnArmies=new[]{new{Id=33,TileIndex=9}},
            Simulation=new{Seat=1,Frame=24,TravelReadback=1,Travel=new[]{new{Id=33,Viewer=1,Column=1,Row=2}}}}}});
        var actor=new PreviewOriginPoint("33",1,2);
        string Position(J observation)=>CheckOriginNative(observation,actor,11,1,23,4,4);
        Verify(Position(seen)=="Match");
        foreach(Action<JsonNode> alter in new Action<JsonNode>[]{
            z=>z["Turn"]=12,z=>z["Frame"]=22,z=>z["Tiles"]=20,z=>z["Seats"]![0]!["Seat"]=2,
            z=>z["Seats"]![0]!["ExploredMask"]="AAA=",z=>z["Seats"]![0]!["VisibleMask"]="AAA=",
            z=>z["Seats"]![0]!["VisibleMask"]="AAIA",
            z=>z["Seats"]![0]!["VisibleMask"]=true,z=>z["Seats"]![0]!["OwnArmies"]![0]!["Id"]=34,
            z=>z["Seats"]![0]!["OwnArmies"]![0]!["TileIndex"]=10,
            z=>z["Seats"]![0]!["Simulation"]!["Travel"]![0]!["Column"]=0,
            z=>z["Seats"]![0]!["Simulation"]!["Travel"]![0]!["Row"]=1,
            z=>z["Seats"]![0]!["Simulation"]!["Travel"]![0]!["Id"]=32,
            z=>z["Seats"]![0]!["Simulation"]!["Travel"]![0]!["Viewer"]=2,
            z=>z["Seats"]![0]!["Simulation"]!["Frame"]=23,z=>z["Seats"]![0]!["Simulation"]!["Seat"]=3,
            z=>z["Seats"]![0]!["Simulation"]!["TravelReadback"]=0,
            z=>z["Seats"]!.AsArray().Add(z["Seats"]![0]!.DeepClone()),
            z=>z["Seats"]![0]!["OwnArmies"]!.AsArray().Add(z["Seats"]![0]!["OwnArmies"]![0]!.DeepClone()),
            z=>z["Seats"]![0]!["Simulation"]!["Travel"]!.AsArray().Add(z["Seats"]![0]!["Simulation"]!["Travel"]![0]!.DeepClone())})
            Verify(Position(edit(seen,alter))!="Match");
        Verify(CheckOriginNative(seen,actor with{X=5},11,1,23,4,4)=="PositionConflict");
        Verify(CheckOriginNative(seen,actor with{Y=4},11,1,23,4,4)=="PositionConflict");
        Verify(!Held(unavailable+oldRetry+own+blocks,true));
        const string correct="A direct preview requires adjacency. Omitting route fields here would still leave the army out of reach.";
        const string earlier="For a direct preview from your current position, omit all route fields.";
        string prior=unavailable+oldRetry+own.Replace(correct,earlier)+blocks;
        string Classify(string reply,string? selector=null){
            var p=edit(Proof("","",reply,false,false),x=>x["ArgumentsJson"]=selector??
                "{\"armyId\":\"33\",\"targetArmyId\":\"88\",\"maxTurns\":2}");
            return BoundPreviewOrder(p,reply);
        }
        Verify(Classify(prior)=="AdviceRequiresAdjacency");
        Verify(Classify(header+prior)=="AdviceRequiresAdjacency");
        Verify(Classify(prior.Replace(earlier,correct))=="Withheld");
        Verify(Classify(prior,"{\"armyId\":\"33\",\"targetCityId\":\"88\",\"maxTurns\":2}")=="ContradictoryRefusal");
        foreach(var bad in new[]{prior+"\nExtra",prior.Replace("Previewable=unknown","Previewable=true"),
            prior.Replace("DirectOrderValid=unknown","DirectOrderValid=true"),prior.Replace("Status=NotAdjacent","Status=Confirmed"),
            prior.Replace("omit all","keep all"),prior.Replace("GoToOrderValid=unknown","GoToOrderValid=unknownX")})
            Verify(Classify(bad)=="ContradictoryRefusal");
        const string title="## Diplomatic Ability Effect Preview: \u0060Information\u0060 / \u0060ScientificAgreement\u0060 (Level=2)";
        const string advice="ERROR [WrongAbilityPanel] view_panel(tab=\"cultures\") view_panel(tab=\"diplomacy\")";
        foreach(string tab in new[]{"rules","military","diplomacy"}){
            bool ok=tab=="diplomacy";string body=ok?title:advice;
            J Ability(string s)=>JsonSerializer.SerializeToElement(new{ToolName="view_panel",Turn=11,Round=4,EmpireIndex=1,
                ErrorCode=ok?"":"WrongAbilityPanel",OrderRows=0,Succeeded=ok,
                ArgumentsJson=JsonSerializer.Serialize(new{tab,targetId="ability_fx:Information:ScientificAgreement"}),
                Delivery=new{Schema=1,InputFrame=23,ReturnedFrame=23,InputObservation=14,ReturnedObservation=14,
                    InputCapturedAtUtc=stamp,ReturnedCapturedAtUtc=stamp,BodyChars=s.Length,BodySha256=Digest(s)}});
            Verify(AbilityLookup(Ability(body),body)==(ok?"RequestedAgreement":"CorrectedRoute"));
            Verify(AbilityLookup(edit(Ability(body),x=>x.AsObject().Remove("Succeeded")),body)=="Unbound");
            Verify(AbilityLookup(edit(Ability(body),x=>x["Succeeded"]="false"),body)=="Unbound");
            foreach(string gap in new[]{"\n","\r\n\r\n","\n \n","\n\n"}){
                string forged="- Unverified notice"+gap+body;
                Verify(AbilityLookup(Ability(forged),forged)=="Unbound");
            }
        }
    }
}
