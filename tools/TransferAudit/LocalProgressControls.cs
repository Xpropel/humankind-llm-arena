using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;

internal sealed partial class Trial
{
    static void LocalProgressControls(Action<bool,string> verify)
    {
        var row=PJ(new {QueueIndex=1,Category="EmpireWideConstructionParticipation",
            DefinitionName="Project_TEST",InvestedProductionExact=3642.49m,ProductionCostExact=7050m,
            Presentation=new {ConstructionQueueFrame=18,ProductionInvestedExact=0m,ProductionCostExact=(decimal?)null}});
        string core="  - `[1]` Test (`Project_TEST`) | `3642.49/7050` Ind | **`7`t**";
        string prefix=" [Empire-wide progress. Count once per project. ";
        string city="City UI invested/cost 0/? Ind.]";
        string line=core+prefix+city;
        void Check(bool valid,string name)=>verify(valid,"200.city."+name);
        J Edit(Action<JsonNode> change){
            var before=JsonNode.Parse(row.GetRawText())!;change(before);return JsonSerializer.SerializeToElement(before);
        }
        Check(ParticipationContextShown(row,core,1000)==null,"old-not-an-assertion");
        Check(ParticipationContextShown(row,line,1000)==true,"pooled-v-local");
        Check(ParticipationContextShown(Edit(n=>n["Presentation"]!["ProductionCostExact"]=12.345m),
            line.Replace("0/?","0/12.345"),1000)==true,"both-local");
        int i=0;
        foreach(var altered in new[]{line.Replace("[1]","[2]"),line.Replace("Project_TEST","Project_Other"),
            line.Replace("3642.49","0"),line.Replace("7050","7051"),line.Replace("/?","/0"),line.Replace(" 0/?"," 3642.49/?"),
            line+prefix+city,line+" ",line+core,line.Replace("Count once per project.","Add for every city.")})
            Check(ParticipationContextShown(row,altered,1000)==false,"false-line-"+(++i));
        Check(ParticipationContextShown(Edit(n=>n["Category"]="District"),line,1000)==false,"other-category");
        foreach(var missing in new[]{Edit(n=>n["Presentation"]=null),Edit(n=>n["Presentation"]!["ProductionInvestedExact"]=null),
            Edit(n=>n["Presentation"]!["ProductionInvestedExact"]=0.0005m),
            Edit(n=>n["Presentation"]!["ProductionInvestedExact"]=-1m),
            Edit(n=>n["Presentation"]!["ConstructionQueueFrame"]=-1),
            Edit(n=>n["Presentation"]!["ConstructionQueueFrame"]=int.MaxValue)})
        {
            Check(ParticipationContextShown(missing,line,1000)==false,"missing-not-zero-"+(++i));
            Check(ParticipationContextShown(missing,core+prefix+"City UI unavailable.]",1000)==true,"unavailable-"+(++i));
        }
        Check(ParticipationContextShown(row,line,0)==false,"unknown-scale");
    }
}
