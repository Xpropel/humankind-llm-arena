using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ReportControls(Action<bool,string> verify)
    {
        const string operation="ack_battle_aftermath";
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        var chosen=new BattleDismissal(2,94,"5553",410,2,"None");
        var pin=new {Viewer=2, Turn=94,OwnParticipationVerified=true,ReportId="local",Phase="None",Action=operation,ResultBattleGuid=5553};
        J View(bool post=false,int seat=2,string status="",int rounds=2,int changed=0,bool omit=false,string action=operation){
            object notes=new[]{new {ViewerEmpireIndex=seat,ObservedAtTurn=94,NotificationId=410+changed,Category="BattleAftermath",
                Channel="Warfare",DataType="BattleAftermathNotificationData",FirstSeenTurn=94,
                Status=status!=""?status:post?"Dismissed":"None",Fields=new{OwnGroupRole="Defender",BattleGUID="5553",NumberOfRounds=rounds.ToString()}}};
            return Data(new{Meta=new{EmpireIndex=seat,Turn=94},Military=omit?new object():new{ReportAcknowledgements=post?
                Array.Empty<object>():[pin with {Action=action}]},EventsAndNotifications=new{RecentNotifications=notes,
                NotificationsTruncated=false,NotificationCount=1,UnreadableNotificationCount=0}});
        }
        BattleDismissal? Read(J x,J y)=>PlayerDismissal(x,y,"local",2,94);
        var old=View();var now=View(true);
        verify(Read(old,now)==chosen,"21.notice.selected");
        verify(Read(View(action:"other"),now)==null && Read(old,View(true,omit:true))==null,"21.notice.button");
        verify(Read(old,View(true,seat:0))==null && Read(old,View(true,changed:1))==null,"21.notice.viewer");
        verify(Read(old,View(true,rounds:1))==null && Read(old,View(true,status:"Read"))==null &&
            Read(View(status:"Read"),now)==null,"21.notice.same-result");
        object Row(string state,int seat=2,int battle=5553,int rounds=2,int notice=410,bool member=true,bool obsolete=false)=>
            new{Viewer=seat,Battle=battle,Rounds=rounds,Notice=notice,Contender=member,State=state,Obsolete=obsolete};
        J Frame(params object[] items)=>Data(new{Seat=2,PersonalReadback=1,Aftermath=items});
        var a=Frame(Row("None"));var b=Frame(Row("Dismissed"));
        bool Match(J pre,J post)=>DismissalObserved(chosen,pre,post).State=="Match";
        verify(Match(a,b) && !Match(b,a) && !Match(a,a),"21.notice.transition");
        verify(!Match(a,Frame(Row("Dismissed",seat:0))) && !Match(a,Frame(Row("Dismissed",member:false))),"21.notice.self");
        verify(!Match(a,Frame(Row("Dismissed",battle:5064))) && !Match(a,Frame(Row("Dismissed",rounds:3))),"21.notice.battle");
        verify(!Match(a,Frame(Row("Dismissed",notice:406))) && !Match(a,Frame(Row("Dismissed",obsolete:true))),"21.notice.identity");
        verify(!Match(a,Frame(Row("Dismissed"),Row("Dismissed",notice:41))) && !Match(a,Frame()),"21.notice.unique");
        verify(DismissalObserved(chosen,a,Data(new {Seat=2})).State=="Unavailable","21.notice.legacy");
    }
}
