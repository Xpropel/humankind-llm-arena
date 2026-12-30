using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The TurnToolHandler can prepend a live alert before an authenticated
    // tool body. Only detach a complete alert for the same participant and
    // the same stable battle. Text in the alert cannot satisfy a reply check.
    const string Notice="- **[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]**: **[HARD LOCK | Active Battle]** ";
    const string Detail="  - Telemetry: ";
    static string ActionBody(string body,J before,J after,int viewer)
    {
        var text=body.Replace("\r\n","\n");
        if(!text.StartsWith(Notice,StringComparison.Ordinal))return text;
        var lines=text.Split('\n');
        if(lines.Length<4 || lines[2]!="" || !lines[1].StartsWith(Detail,StringComparison.Ordinal) ||
            !lines[3].StartsWith("SUCCESS: ",StringComparison.Ordinal) ||
            text.Split("SUCCESS: ",StringSplitOptions.None).Length!=2 ||
            text.Split(Notice,StringSplitOptions.None).Length!=2 || text.Split(Detail,StringSplitOptions.None).Length!=2)return "";
        string id=Match(lines[0],"battleId=\\\"([1-9]\\d*)\\\"");
        if(!PositiveId(id) || viewer<0)return "";
        foreach(var view in new[]{before,after}){
            var meta=view.P("Meta");
            if(meta.I("EmpireIndex")!=viewer || meta.S("LoadId")=="" || meta.S("GameId")=="" ||
                meta.S("LoadId")!=before.P("Meta").S("LoadId") || meta.S("GameId")!=before.P("Meta").S("GameId") ||
                meta.I("Turn")!=before.P("Meta").I("Turn") || meta.I("Turn")<=0)return "";
            var match=view.P("Military").List("ActiveBattles").Where(q=>q.P("BattleGuid").Value()==id).ToArray();
            if(match is not [var battle] || battle.P("IsFinished").ValueKind!=JsonValueKind.False ||
                !battle.At("ViewerTurn.OwnContenderVerified").Known() || !battle.P("ViewerTurn").B("OwnContenderVerified") ||
                battle.P("ViewerTurn").I("EmpireIndex")!=viewer || battle.At("ViewerTurn.BattleState").Value()!=battle.S("BattleState"))return "";
            int width=meta.I("WorldWidth"),tile=battle.I("BattleTileIndex");
            int left=battle.I("AttackerEmpireIndex"),right=battle.I("DefenderEmpireIndex"),round=battle.I("CurrentRound");
            if(width<1 || tile<0 || tile>=(long)width*meta.I("WorldHeight") || left<0 || right<0 || left==right ||
                left!=viewer && right!=viewer || battle.S("BattleState")!="ContenderRound" || round<0)return "";
            string location=$"`battleId=\"{id}\"` @ ({tile%width},{tile/width})";
            string state=$"State=`{battle.S("BattleState")}`, Attacker=E{left} ";
            if(!lines[0].StartsWith(Notice+location+" ("+state,StringComparison.Ordinal) ||
                !lines[1].StartsWith(Detail+location+" | "+state,StringComparison.Ordinal) ||
                !lines[1].Contains($"Round=`{round}/",StringComparison.Ordinal) ||
                !lines.Take(2).All(s=>s.Contains($" vs Defender=E{right} ",StringComparison.Ordinal) &&
                    s.Contains(left==viewer?$"Attacker=E{viewer} (You) vs":$"Defender=E{viewer} (You)",StringComparison.Ordinal)))return "";
        }
        if(before.P("Meta").I("SandboxFrame")<0 || after.P("Meta").I("SandboxFrame")<=before.P("Meta").I("SandboxFrame"))return "";
        return string.Join('\n',lines.Skip(3));
    }

    static void NoticeControls(Action<bool,string> check)
    {
        J View(int frame,int round=8,int peer=0,bool verified=true)=>JsonSerializer.SerializeToElement(new{
            Meta=new{GameId="match",LoadId="game",EmpireIndex=2,Turn=94,WorldWidth=76,WorldHeight=45,SandboxFrame=frame},
            Military=new{ActiveBattles=new[]{new{BattleGuid=5064,BattleState="ContenderRound",CurrentRound=round,
                BattleTileIndex=1544,AttackerEmpireIndex=2,DefenderEmpireIndex=peer,IsFinished=false,
                ViewerTurn=new{OwnContenderVerified=verified,EmpireIndex=2,BattleState="ContenderRound"}}}}});
        const string cell="`battleId=\"5064\"` @ (24,20)";
        const string roles="State=`ContenderRound`, Attacker=E2 (You) vs Defender=E0 (target)";
        const string line="SUCCESS: Diplomatic action `StallForTime` with Empire #1.";
        const string original=Notice+cell+" ("+roles+")\n"+Detail+cell+" | "+roles+", Round=`8/12`, VisibleUnits=[]\n\n"+line;
        string Read(string s)=>ActionBody(s,View(307),View(310),2);
        check(Read(original)==line && Read(original.Replace("\n","\r\n"))==line && Read(line)==line,"12.separate-battle-and-diplomacy");
        check(Read(original.Replace("5064","5046"))=="" && Read(original.Replace("24,20","20,24"))=="" &&
            Read(original.Replace("E2","E1"))=="" && Read(original.Replace("8/12","7/12"))=="","12.alert-identity-and-clock");
        check(Read(original.Replace(Detail,"other"))=="" && Read(original.Replace("\n\n","\n"))=="" &&
            Read(original.Replace("[]",line))=="" && Read(original+"\n"+line)=="" &&
            !Read(original.Replace("[]","Demand#D999")).Contains("Demand#D999"),"12.alert-cannot-fill-receipt");
        check(ActionBody(original,View(307),View(310,7),2)=="" && ActionBody(original,View(307),View(310,peer:1),2)=="" &&
            ActionBody(original,View(307),View(310,verified:false),2)=="" && ActionBody(original,View(310),View(307),2)=="",
            "12.changed-battle-interval");
    }
}
