using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void UpgradeIntentControls(Action<bool,string> verify)
    {
        const string first="LandUnit_Era4_Common_Musketeers",second="LandUnit_Era4_Common_Halberdiers";
        var p=PJ(new{entityGuid="3625",unitGuids="5031,3629",upgradeNames=first+","+second});
        var q=PJ(new{op="upgrade",armyId="3625",units="5031, 3629",upgradeNames=" "+first+" , "+second});
        void Check(bool ok,string key)=>verify(ok,"200.explicit-upgrade."+key);
        Check(UpgradeIntent(q,p),"selected");
        Check(UpgradeIntent(PJ(new{op="upgrade",armyId="3625",units="5031,3629"}),p),"inferred");
        Check(UpgradeIntent(PJ(new{op="upgrade",armyId="3625",units="5031",upgradeNames=first}),
            PJ(new{entityGuid="3625",unitGuids="5031",upgradeNames=first})),"single");
        Check(UpgradeIntent(PJ(new{op="upgrade",armyId="3625",units="5031,3629",upgradeNames=first+","+first}),
            PJ(new{entityGuid="3625",unitGuids="5031,3629",upgradeNames=first+","+first})),"same-target-two-units");
        int n=0;
        void Different(bool args,string key,JsonNode? value){
            var node=JsonNode.Parse((args?q:p).GetRawText())!;node[key]=value;
            var changed=JsonSerializer.SerializeToElement(node);
            Check(!UpgradeIntent(args?changed:q,args?p:changed),"other-"+(++n));
        }
        foreach(bool onModel in new[]{true,false}){
            foreach(string input in new[]{"",second+","+first,first,second,first+",",","+second,
                first+",,"+second,first+","+first,first+","+second+","+second,first.ToLowerInvariant()+","+second,
                first+"2,"+second,first+";, "+second})
                Different(onModel,"upgradeNames",input);
            Different(onModel,"upgradeNames",null);
            Different(onModel,"upgradeNames",123);
            Different(onModel,"upgradeNames",new JsonArray(first,second));
            Different(onModel,"extra","foo");
            Different(onModel,onModel?"armyId":"entityGuid","3525");
            foreach(string s in new[]{"5031","5031,5031","3629,5031","3625,3629","0,3629","5031,3629,"})
                Different(onModel,onModel?"units":"unitGuids",s);
        }
        Different(true,"op","disband");
        string more=q.GetRawText().Insert(1,"\"upgradeNames\":\""+second+"\",");
        Check(!UpgradeIntent(Parse(more),p),"duplicate-field");
    }
}
