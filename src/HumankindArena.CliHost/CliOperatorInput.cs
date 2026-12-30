using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

internal static partial class Program
{
    private static Dictionary<string,string> NamedArguments(string[] args,params string[] switches)
    {
        var values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        for (int i=0;i<args.Length;i++)
        {
            string key=args[i].ToLowerInvariant();
            if (!key.StartsWith("--",StringComparison.Ordinal) || values.ContainsKey(key))
                throw new ArgumentException("Expected a unique option.");
            if (switches.Contains(key))values.Add(key,key);
            else
            {
                if (++i>=args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--",StringComparison.Ordinal))
                    throw new ArgumentException("Missing value for "+key);
                values.Add(key,args[i]);
            }
        }
        return values;
    }

    private static async Task<GameOverviewDto> CurrentGame(HttpClient http)
    {
        string raw=await http.GetStringAsync("/api/v1/game/overview?fresh=true");
        var game=JsonSerializer.Deserialize<GameOverviewDto>(raw,JsonReadOptions);
        if (game?.IsInGame!=true || string.IsNullOrWhiteSpace(game.LoadId) || string.IsNullOrWhiteSpace(game.GameId) || game.Turn<0)
            throw new InvalidOperationException("No current game.");
        return game;
    }

    private static async Task<int> PostSessionCommand(HttpClient http,string name,object request)
    {
        using var resp=await http.PostAsync("/api/v1/session/"+name,
            new StringContent(JsonSerializer.Serialize(request),Encoding.UTF8,"application/json"));
        var raw=await resp.Content.ReadAsStringAsync();
        Console.WriteLine(raw);
        return resp.IsSuccessStatusCode && JsonSerializer.Deserialize<SessionActionResponseDto>(raw,JsonReadOptions)?.Accepted==true ? 0 : 1;
    }
}
