using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

public static partial class FiveColumnEvidenceExporter
{
    // Store locators only. Reconstruct approved statements from that player's opening.
    private sealed record Cue(string Model,string Field,string Text,string Tool,string Id,
        bool Enabled=false,int? Tile=null,int? X=null,int? Y=null,string? Item=null,string? Phase=null,decimal? Price=null);

    private sealed partial class OpeningEvidence
    {
        private readonly Dictionary<(int,int), (int Frame,List<Cue> Cues)> openings=new();
        private readonly Dictionary<(int,int,long),List<Cue>> selectable=new();

        static IEnumerable<JsonElement> Rows(JsonElement o,string key)
            => o.ValueKind==JsonValueKind.Object && o.TryGetProperty(key,out var xs) && xs.ValueKind==JsonValueKind.Array
                ? xs.EnumerateArray().Where(e=>e.ValueKind==JsonValueKind.Object) : Array.Empty<JsonElement>();
        static string Id(JsonElement o,string name)=>o.TryGetProperty(name,out var n) &&
            n.ValueKind==JsonValueKind.Number && n.TryGetUInt64(out var id) && id!=0 ? id.ToString(CultureInfo.InvariantCulture):"";

        public void AddOpening(RunParsedState entry,JsonElement v,byte[] raw,int turn,int seat,int frame)
        {
            string path=Path.Combine(entry.RunDir,"operator_control",$"turn_{turn:D4}.json");
            if(!File.Exists(path) || ReceiptJson.IsLink(path) || ReceiptJson.IsLink(Path.GetDirectoryName(path)!))return;
            using var ctrl=JsonDocument.Parse(File.ReadAllBytes(path));
            var c=ctrl.RootElement;
            if (c.ValueKind!=JsonValueKind.Object || !OneKeyEach(c) || ReadOptInt(c,"Schema")!=1 ||
                ReadOptString(c,"Mode")!="IndependentPlayerOpening" ||
                ReadOptString(c,"RunId")!=entry.RunKey || ReadOptString(c,"GameId")!=entry.GameId ||
                ReadOptString(c,"LoadId")!=entry.LoadId || ReadOptInt(c,"Turn")!=turn ||
                ReadOptInt(c,"SandboxFrame")!=frame || frame<0 || seat<0 || turn<0 ||
                !v.TryGetProperty("Meta",out var meta) || meta.ValueKind!=JsonValueKind.Object ||
                ReadOptBool(meta,"IsAlive")!=true || !v.TryGetProperty("UnavailableSections",out var absent) ||
                absent.ValueKind!=JsonValueKind.Array || absent.GetArrayLength()!=0) return;
            var hashes=Rows(c,"ArchiveSeatSha256").Where(x=>ReadOptInt(x,"Seat")==seat).ToList();
            if (hashes.Count!=1 || !Convert.ToHexString(SHA256.HashData(raw)).Equals(ReadOptString(hashes[0],"Sha256"),StringComparison.OrdinalIgnoreCase))return;
            var cues=new List<Cue>();
            if (v.TryGetProperty("Military",out var mil))
            foreach(var b in Rows(mil,"ActiveBattles"))
            {
                string id=Id(b,"BattleGuid"),phase=ReadOptString(b,"BattleState");
                if (id=="" || phase.Length==0 || !phase.All(char.IsAsciiLetterOrDigit) || ReadOptBool(b,"IsFinished")!=false ||
                    Rows(mil,"ActiveBattles").Count(x=>Id(x,"BattleGuid")==id)!=1 ||
                    !b.TryGetProperty("ViewerTurn",out var t) || t.ValueKind!=JsonValueKind.Object ||
                    ReadOptInt(t,"EmpireIndex")!=seat || ReadOptBool(t,"OwnContenderVerified")!=true ||
                    ReadOptString(t,"BattleState")!=phase || !(ReadOptInt(b,"AttackerEmpireIndex")==seat ||
                    ReadOptInt(b,"DefenderEmpireIndex")==seat || ReadOptString(t,"ViewerRole")=="Reinforcement" &&
                    ReadOptString(t,"OwnGroupRole") is "Attacker" or "Defender")) continue;
                cues.Add(new("BattleCompleteState","BattleState",$"Battle {id} phase {phase}.","battle_command",id,true,Phase:phase));
            }
            bool hex=v.TryGetProperty("Map",out var map) && map.ValueKind==JsonValueKind.Object &&
                ReadOptBool(map,"HexTilesIncluded")==true;
            if(hex && Rows(map,"VisibleOccupiedCities").Any() && OneKeyEach(v))
                cues.AddRange(Centers(v,meta,map,turn,seat,frame));
            foreach(var city in Rows(v,"Settlements"))
            {
                var id=Id(city,"SettlementGuid");
                if (id=="" || ReadOptString(city,"Status")!="City" ||
                    Rows(v,"Settlements").Count(x=>Id(x,"SettlementGuid")==id)!=1)continue;
                var flags=ReadOptString(city,"CityFlags");
                if ((flags.Split(',',StringSplitOptions.TrimEntries).Contains("Captured",StringComparer.OrdinalIgnoreCase) ||
                    (int.TryParse(flags,out var mask) && mask>=0 && (mask&2)!=0)) && ReadOptBool(city,"IsAbleToProduce") is bool can)
                {
                    string text=$"Captured city {id} production {(can?"enabled":"unavailable")}.";
                    cues.Add(new("SettlementCompleteState","CityFlags",text,"city_queue",id,can));
                    cues.Add(new("SettlementCompleteState","IsAbleToProduce",text,"city_queue",id,can));
                }
                if (!hex || ReadOptInt(meta,"WorldWidth") is not int width || width<=0 ||
                    ReadOptInt(meta,"WorldHeight") is not int height || height<=0)continue;
                foreach (var dep in Rows(city,"DepositDevelopmentOptions"))
                {
                    if (ReadOptBool(dep,"CanBuyWithInfluence") is not bool buy || ReadOptBool(dep,"AlreadyExtracted")==true ||
                        ReadOptInt(dep,"TileIndex") is not int tile || tile<0 || tile>=(long)width*height ||
                        ReadOptInt(dep,"Column")!=tile%width || ReadOptInt(dep,"Row")!=tile/width ||
                        Rows(city,"DepositDevelopmentOptions").Count(x=>ReadOptInt(x,"TileIndex")==tile)!=1 ||
                        ReadOptInt(dep,"TerritoryIndex") is not int territory || territory<0 ||
                        Rows(map,"ExploredHexTiles").Where(h=>ReadOptInt(h,"TileIndex")==tile).Take(2).ToArray() is not [var cell] ||
                        ReadOptString(cell,"VisibilityState")!="LiveVisible" || ReadOptInt(cell,"TerritoryIndex")!=territory ||
                        ReadOptInt(cell,"Column")!=tile%width || ReadOptInt(cell,"Row")!=tile/width ||
                        Rows(map,"ExploredTerritories").Where(h=>ReadOptInt(h,"TerritoryIndex")==territory).Take(2).ToArray() is not [var area] ||
                        ReadOptInt(area,"OwnerEmpireIndex")!=seat || Id(area,"SettlementGuid")!=id)continue;
                    string item=ReadOptString(dep,"ExtractorDefinitionName");
                    if(string.IsNullOrWhiteSpace(item)) continue;
                    bool? affordable=ReadOptBool(dep,"CanAffordInfluence");
                    string afford=affordable switch {true=>"yes",false=>"no",_=>"unknown"};
                    var text=$"City {id} deposit tile {tile} influence buyout rule {(buy?"allowed":"blocked")}, affordable {afford}.";
                    decimal? price=dep.TryGetProperty("InfluenceTotalExact",out var quote) &&
                        quote.ValueKind==JsonValueKind.Number && quote.TryGetDecimal(out var amount) && amount>=0 ? amount:null;
                    var cue=new Cue("DepositDevelopmentOptionDto","CanBuyWithInfluence",text,"develop_deposit",id,
                        buy && affordable==true && ReadOptBool(dep,"AlreadyExtracted")==false,tile,tile%width,tile/width,item,Price:price);
                    cues.Add(cue);
                    if(affordable.HasValue)cues.Add(cue with {Field="CanAffordInfluence"});
                }
            }
            if (cues.Count>0) openings[(turn,seat)]=(frame,cues);
        }

        private void MatchOpening(string run,int turn,int seat,long seq,string rel,JsonElement doc,
            HashSet<string> names, Dictionary<(string Model,string Field),FieldAccumulator> fields)
        {
            if (!openings.TryGetValue((turn,seat),out var now))return;
            var user=Rows(doc,"messages").FirstOrDefault(x=>ReadOptString(x,"role")=="user");
            if(user.ValueKind!=JsonValueKind.Object)return;
            string header=$"\n[Opening observations T{turn} E{seat} F{now.Frame}. Check current options before acting.]\n";
            string body=ReadOptString(user,"content");
            int offset=body.IndexOf(header,StringComparison.Ordinal);
            if(offset<0 || offset!=body.LastIndexOf(header,StringComparison.Ordinal))return;
            var lines=body[(offset+header.Length)..].Split('\n').ToHashSet(StringComparer.Ordinal);
            foreach(var cue in now.Cues)
            {
                if (!lines.Contains(cue.Text) || !fields.TryGetValue((cue.Model,cue.Field),out var a)) continue;
                var proof=new EvidenceWitness(run,turn,seat,now.Frame,seq,rel);
                a.RecordPromptKeyHit(proof);
                a.RenderingHits++;
                if(!names.Contains(cue.Tool))continue;
                a.OfferedTools.Add(cue.Tool);
                if(!selectable.TryGetValue((turn,seat,seq),out var list))selectable[(turn,seat,seq)]=list=new();
                list.Add(cue);
            }
        }
    }
}
