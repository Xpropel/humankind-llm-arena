using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;
internal sealed partial class Trial
{
    static (string Setting,string Cached,string Awake) ReadSwitches(J actor,J owner,J projection,int viewer)
    {
        const string missing="Unavailable";
        var flags=actor.P("Flags");var id=actor.P("Id").Value();
        if(viewer<0 || !PositiveId(id) || owner.I("OwnerEmpireIndex")!=viewer || owner.P("ArmyGuid").Value()!=id)
            return ("Unbound","Unbound","Unbound");
        string Compare(J input,J read)=>
            input.ValueKind is not (JsonValueKind.False or JsonValueKind.True)?missing:
            read.ValueKind is not (JsonValueKind.False or JsonValueKind.True)?"Missing":
            input.GetBoolean()==read.GetBoolean()?"Match":"Mismatch";
        string a=flags.S("Awake"),b=owner.At("OwnCondition.AwakeState").Value();
        string awake=string.IsNullOrWhiteSpace(a)?missing:string.IsNullOrWhiteSpace(b)?"Missing":a==b?"Match":"Mismatch";
        var pub=projection.List("OwnArmies").Where(x=>x.P("Id").Value()==id).Take(2).ToArray();
        string cached=projection.I("Seat")==viewer && pub is [var one]?
            Compare(one.P("AutoExplore"),owner.P("IsAutoExplore")):"Unbound";
        return (Compare(flags.P("AutoExplore"),owner.P("IsAutoExplore")),cached,awake);
    }
    static void SwitchControls(Action<bool,string> verify)
    {
        J Build(object data)=>JsonSerializer.SerializeToElement(data);
        var unit=new{ArmyGuid=693,OwnerEmpireIndex=2,IsAutoExplore=true,OwnCondition=new{AwakeState="Awake"}};
        var direct=new{Id=693,Flags=new{AutoExplore=true,Awake="Awake"}};
        var group=new{Id=693,AutoExplore=true};
        var snapshot=new{Seat=2,OwnArmies=new[]{group}};
        var a=Build(unit);var b=Build(direct);var c=Build(snapshot);
        verify(ReadSwitches(b,a,c,2)==("Match","Match","Match"),"65.settings-read");
        verify(ReadSwitches(b,Build(unit with{OwnerEmpireIndex=1}),c,2)==("Unbound","Unbound","Unbound"),"65.foreign");
        verify(ReadSwitches(b,Build(unit with{IsAutoExplore=false}),c,2)==("Mismatch","Mismatch","Match"),"65.player-off");
        verify(ReadSwitches(b,a,Build(snapshot with{OwnArmies=new[]{group with{AutoExplore=false}}}),2)==("Match","Mismatch","Match"),"65.old-projection");
        verify(ReadSwitches(Build(direct with{Flags=direct.Flags with{Awake="Sleep"}}),a,c,2)==("Match","Match","Mismatch"),"65.asleep");
        verify(ReadSwitches(b,a,Build(snapshot with{OwnArmies=new[]{group,group}}),2)==("Match","Unbound","Match"),"65.duplicate");
        verify(ReadSwitches(Build(new{Id=693}),a,c,2)==("Unavailable","Match","Unavailable"),"65.earlier-simulator");
        verify(ReadSwitches(b,Build(new{ArmyGuid=693,OwnerEmpireIndex=2,IsAutoExplore="true"}),c,2)==("Missing","Missing","Missing"),"65.text-instead-of-bool");
    }
}