using System.Text.Json;
internal sealed partial class Trial
{
    void ReadbackScopeTests(Action<bool,string> check)
    {
        var snapshot=simulationMatchScope.ToArray();
        try{
            foreach(string clock in new[]{"AsOf","AfterCapture","SamplingOverlap","NoSource"})
            foreach(bool on in new[]{true,false}){
                simulationMatchScope.Clear();
                bool published=on && clock=="AsOf";
                Check[] rows=[
                    new("SimulationClock",17,1,9,172,"Viewer","Match","",""),
                    new("SimulationClock",17,1,9,172,"Frame",on?"Match":"OffClock","",""),
                    new("SimulationProject",17,1,9,172,"Readback","Match","",""),
                    new("SimulationStars",17,1,9,172,"Award","Match","",""),
                    new("SimulationStars",17,2,9,172,"WrongViewer","Match","",""),
                    new("SimulationStars",17,1,9,173,"Future","Match","",""),
                    new("SimulationStars",16,1,9,172,"Prior","Match","",""),
                    new("SimulationStars",17,1,9,172,"Wrong","Mismatch","",""),
                    new("NativeStars",17,1,9,172,"Player","Match","","")];
                var obs=SampleQuality(17,1,172,clock,rows);
                RecordReadbackMatches(obs,rows);
                var summary=JsonSerializer.SerializeToElement(ReadbackMatchSummary()).EnumerateArray().ToArray();
                int Count(string kind)=>summary.Where(e=>e.GetProperty("Kind").GetString()==kind).Sum(e=>e.GetProperty("Matches").GetInt32());
                string suffix="179."+clock+"."+on+".";
                check(obs.SimulationAligned==on && obs.SimulationDifferences==1,suffix+"observed");
                check(summary.Length==3 && summary.All(e=>e.GetProperty("AsOfAndPublished").GetBoolean()==published),suffix+"source");
                check(Count("Clock")== (on?2:1),suffix+"clock");
                check(Count("Channel")==1 && Count("Comparison")==1,suffix+"isolation");
            }
        }finally{
            simulationMatchScope.Clear();foreach(var row in snapshot)simulationMatchScope.Add(row.Key,row.Value);
        }
    }
}
