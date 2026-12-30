using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    private void CheckTransition(ActionWitness w)
    {
        var(t,e,phase,r,frame,kind,order,p,arg,b,f,body,delivery)=w;
        void Effect(string key,bool ok) => CheckValue("GameEffect",t,e,r,frame,kind+"."+key,"yes",ok?"yes":"no");
        void Reply(string key,string native,string shown)=>CheckValue("FeedbackFacts",t,e,r,frame,kind+"."+key,native,shown,delivery);
        int width=b.P("Meta").I("WorldWidth"),height=b.P("Meta").I("WorldHeight");
        bool Coherent(J entity) => width>0 && height>0 && entity.I("TileIndex")>=0 && entity.I("TileIndex")<(long)width*height &&
            entity.I("Column")==entity.I("TileIndex")%width && entity.I("Row")==entity.I("TileIndex")/width;
        if(kind=="evolve_outpost_to_city"){
            string id=p.P("settlementGuid").Value();
            Effect("Intent",id!="" && id!="0" && arg.P("outpostId").Value()==id);
            var old=b.List("Settlements").Where(s=>s.P("SettlementGuid").Value()==id).ToArray();
            var next=f.List("Settlements").Where(s=>s.P("SettlementGuid").Value()==id).ToArray();
            bool unique=old.Length==1 && next.Length==1;
            Effect("Identity",unique);if(!unique)return;
            J original=old[0],site=next[0];
            Effect("CityProgress",original.S("Status")=="Camp" && site.S("Status") is "Evolving" or "City");
            bool OnMap(J v,J city) {
                var hex=v.P("Map").List("ExploredHexTiles").Where(h=>h.I("TileIndex")==city.I("TileIndex")).ToArray();
                return Coherent(city)&&hex.Length==1&&Coherent(hex[0])&&hex[0].I("TerritoryIndex")==city.I("MainTerritoryIndex")&&
                    hex[0].S("VisibilityState")=="LiveVisible" && city.I("MainTerritoryIndex")>=0;
            }
            Effect("Site",original.I("TileIndex")==site.I("TileIndex") && original.I("MainTerritoryIndex")==site.I("MainTerritoryIndex")&&
                OnMap(b,original)&&OnMap(f,site));
            Reply("Outpost",id,Match(body,@"Outpost (\d+) "));
            if(site.S("Status")=="City"){
                Reply("City",id,Match(body,@"is now cityId=(\d+)"));
                CheckUpgradeFaith(w,site);
                Reply("Territory",site.P("MainTerritoryIndex").Value(),Match(body,@"in territory (\d+)\."));
            }else Reply("Evolution","started",Match(body,@"has (started) evolving"));
            foreach(var label in new[]{"Influence","Money"}){
                int i=0;
                foreach(var v in new[]{b,f}){
                    var value=DecimalOf(Match(body,label+@" ([+\-\d.]+) -> ([+\-\d]+(?:\.\d+)?)",++i));
                    Reply(label+(i==1?"Before":"After"),v.At("Economy."+label+"StockExact").Value(),value.HasValue?Number(value.Value):"");
                }
            }
            return;
        }
        bool split=kind=="split_army";
        string source=p.P(split?"armyGuid":"sourceArmyGuid").Value();
        string dest=p.P("targetArmyGuid").Value();
        static string[] Ids(string s)=>s.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Order().ToArray();
        string[] selected=Ids(p.P("unitGuids").Value());
        bool valid=selected.Length>0 && selected.Distinct().Count()==selected.Length && selected.All(x=>ulong.TryParse(x,out var n)&&n>0);
        string[] Expected(J army)=>army.List("Units").Select(u=>u.P("UnitGuid").Value()).Order().ToArray();
        J[] Armies(J view)=>view.P("Military").List("OwnArmies").ToArray();
        J[] Owners(J v,string army)=>Armies(v).Where(x=>x.P("ArmyGuid").Value()==army).ToArray();
        bool Roster(J v,J a){
            var ids=Expected(a);
            return Coherent(a) && a.I("OwnerEmpireIndex")==e && a.P("OwnCondition").B("OwnRosterVerified") &&
                ids.Length>0 && ids.Length==a.I("UnitsTotalCount") && ids.All(uid=>uid!=""&&uid!="0" &&
                    Armies(v).SelectMany(Expected).Count(x=>x==uid)==1);
        }
        bool argsOk=arg.S("op")== (split?"split":"merge") && source==arg.P("armyId").Value() && valid &&
            selected.SequenceEqual(Ids(arg.P("units").Value()));
        int x=arg.I("x"),y=arg.I("y");
        argsOk&=split? x>=0 && x<width && y>=0 && y<height && p.P("tileIndex").Value()==((long)y*width+x).ToString():
            dest!="" && dest!="0" && dest==arg.P("targetArmyId").Value();
        Effect("Intent",argsOk);
        var src=Owners(b,source);
        bool before=src.Length==1 && Roster(b,src[0]) && !selected.Except(Expected(src[0])).Any();
        Effect("PriorRoster",before);
        if(!before)return;
        var remaining=Expected(src[0]).Except(selected).Order().ToArray();
        src=Owners(f,source);
        Effect("Remaining",remaining.Length==0?src.Length==0:src.Length==1 && Roster(f,src[0]) && Expected(src[0]).SequenceEqual(remaining));
        var candidates=Armies(f).Where(a=>selected.All(n=>Expected(a).Contains(n))).ToArray();
        bool received=candidates.Length==1 && candidates[0].P("ArmyGuid").Value()!=source && Roster(f,candidates[0]);
        Effect("Receiver",received);if(!received)return;
        J target=candidates[0];string recipient=target.P("ArmyGuid").Value();var prior=Owners(b,recipient);
        Effect("Target",recipient!="" && recipient!="0" && Owners(f,recipient).Length==1 &&
            (split?prior.Length==0 && target.I("Column")==x && target.I("Row")==y:
             recipient==dest && prior.Length==1 && Roster(b,prior[0])));
        var want=selected.Concat(prior.SelectMany(Expected)).Order().ToArray();
        if(want.SequenceEqual(Expected(target)))Effect("Transferred",true);
        else if(!split && remaining.Length==0 && target.B("IsNomadic") && !want.Except(Expected(target)).Any())
            CheckValue("GameEffect",t,e,r,frame,kind+".Transferred","","","NomadicGrowthNeedsReview");
        else Effect("Transferred",false);
        Reply("Source",source,Match(body,@"Army (\d+) transferred"));
        Reply("UnitIds",string.Join(",",selected),string.Join(",",Ids(Match(body,@"transferred \[([\d, ]+)\]"))));
        Reply("Recipient",recipient,Match(body,@"to (?:new )?army (\d+) at"));
        Reply("Destination",$"{target.I("Column")},{target.I("Row")}",Match(body,@"army \d+ at \((\d+,\d+)\)"));
        Reply("SourceCount",remaining.Length.ToString(),Match(body,@"Current unit counts (\d+) and"));
        Reply("TargetCount",Expected(target).Length.ToString(),Match(body,@"Current unit counts \d+ and (\d+)"));
    }
}
