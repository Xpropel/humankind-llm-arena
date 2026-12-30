using System.Text.Json;
using System.Text.Json.Serialization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// The mailbox actor, turn and channel are identities. An omitted integer must
// not become seat zero, and an omitted target must not become a broadcast.
public sealed class TelegramWire : JsonConverter<DiplomaticTelegramDto>
{
    private static readonly JsonSerializerOptions Plain=new(){PropertyNameCaseInsensitive=true};

    public static void Fields(JsonElement value,params string[] required)
    {
        if(value.ValueKind!=JsonValueKind.Object)throw new JsonException("Expected telegram record.");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var prop in value.EnumerateObject())
            if(!names.Add(prop.Name))throw new JsonException("Repeated telegram field.");
        if(required.Any(x=>!names.Contains(x)))throw new JsonException("Missing telegram identity.");
    }

    public override DiplomaticTelegramDto Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
    {
        using var doc=JsonDocument.ParseValue(ref reader);
        var root=doc.RootElement;
        Fields(root,"TelegramId","Turn","SenderEmpireIndex","RecipientEmpireIndex","IsPublicBroadcast","Message");
        return root.Deserialize<DiplomaticTelegramDto>(Plain)??throw new JsonException("Incomplete telegram.");
    }

    public override void Write(Utf8JsonWriter writer,DiplomaticTelegramDto value,JsonSerializerOptions options)=>
        JsonSerializer.Serialize(writer,value,Plain);

    private static readonly JsonSerializerOptions FeedOptions=new()
        {PropertyNameCaseInsensitive=true,Converters={new TelegramWire()}};

    public static TelegramFeedDto ReadFeed(string raw)
    {
        try
        {
            using var doc=JsonDocument.Parse(raw);
            Fields(doc.RootElement,"GameId","LoadId","SinceTurn","Turn","ViewerEmpireIndex","Audience",
                "NumberOfMajorEmpires","TotalCount","Telegrams");
            return doc.RootElement.Deserialize<TelegramFeedDto>(FeedOptions)??throw new InvalidDataException("No telegram feed.");
        }
        catch(JsonException){throw new InvalidDataException("Malformed observer telegram envelope.");}
    }

    private static void RequireFeed(TelegramFeedDto? feed,string game,string load,int turn,int since,int count,int? viewer)
    {
        if (feed==null || feed.Audience!=(viewer.HasValue?"Mailbox":"Observer") || feed.ViewerEmpireIndex!=viewer ||
            viewer<0 || viewer>=count || feed.Telegrams==null || feed.TotalCount!=feed.Telegrams.Count ||
            feed.SinceTurn!=since || since<0 || since>turn || string.IsNullOrWhiteSpace(game) ||
            string.IsNullOrWhiteSpace(load) || feed.GameId!=game || feed.LoadId!=load ||
            feed.Turn is not int issued || issued<turn || (long)issued>turn+1L ||
            feed.NumberOfMajorEmpires!=count || count<=0)
            throw new InvalidDataException("Unbound telegram feed.");
        long? id=null;
        int floor=since;
        foreach(var row in feed.Telegrams)
        {
            Validate(row,count,floor,turn,viewer,viewer.HasValue?load:null);
            if (id.HasValue && (row.TelegramId<=id || !viewer.HasValue && row.TelegramId-id.Value!=1))
                throw new InvalidDataException("Invalid telegram sequence.");
            id=row.TelegramId;
            floor=row.Turn;
        }
    }

    public static void RequireMailbox(TelegramFeedDto feed,string game,string load,int turn,int since,int count,int seat)=>
        RequireFeed(feed,game,load,turn,since,count,seat);

    public static void RequireObserver(TelegramFeedDto feed,string game,string load,int turn,int since,int count)=>
        RequireFeed(feed,game,load,turn,since,count,null);

    public static void RequireMessage(DiplomaticTelegramDto? row,int roster,int from,int through)=>
        Validate(row,roster,from,through,null,null);

    private static void Validate(DiplomaticTelegramDto? row,int roster,int from,int through,int? viewer,string? load)
    {
        if(row==null || row.MailboxEmpireIndex!=viewer || row.MailboxLoadId!=load ||
            row.TelegramId<=0 || row.Turn<from || row.Turn>through || row.CreatedAtUtc==default ||
            row.SenderEmpireIndex<0 || row.SenderEmpireIndex>=roster ||
            row.RecipientEmpireIndex< -1 || row.RecipientEmpireIndex>=roster ||
            row.SenderEmpireIndex==row.RecipientEmpireIndex ||
            viewer.HasValue && !row.IsPublicBroadcast && row.SenderEmpireIndex!=viewer && row.RecipientEmpireIndex!=viewer ||
            row.IsPublicBroadcast!=(row.RecipientEmpireIndex==-1) || string.IsNullOrWhiteSpace(row.Message))
            throw new InvalidDataException("Unbound telegram.");
    }
}
