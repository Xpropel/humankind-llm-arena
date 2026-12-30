using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static class PlayerRouteInput
{
    internal static readonly string[] Keys={
        "maxTurns","forcedPenultimateTile","acceptFriendlyAtDestination","acceptHostileAtDestination",
        "oneStepBeforeDestinationMustBeStoppable","lastTransitionShouldNotEmbarkOrDisembark","acceptDirectTransition"
    };

    internal static bool Parse(IDictionary<string,string> args,out RouteOptions? options,out string? error)
    {
        try
        {
            bool? Read(string key) => args.ContainsKey(key) ? StrictInput.Flag(args,key) : null;
            options=new RouteOptions
            {
                MaxTurns=StrictInput.Positive(args,"maxTurns"),
                ForcedPenultimateTile=args.ContainsKey("forcedPenultimateTile") ? StrictInput.NonNegative(args,"forcedPenultimateTile") : null,
                AcceptFriendlyAtDestination=Read("acceptFriendlyAtDestination"),
                AcceptHostileAtDestination=Read("acceptHostileAtDestination"),
                OneStepBeforeDestinationMustBeStoppable=Read("oneStepBeforeDestinationMustBeStoppable"),
                LastTransitionShouldNotEmbarkOrDisembark=Read("lastTransitionShouldNotEmbarkOrDisembark"),
                AcceptDirectTransition=Read("acceptDirectTransition")
            };
            error=null;
            return true;
        }
        catch (PlayerInputError e)
        {
            options=null;
            error="ERROR [InvalidPathOptions] "+e.Message;
            return false;
        }
    }

    internal static string? Copy(IDictionary<string,string> args,IDictionary<string,string> p)
    {
        if (!Parse(args,out _,out var error))return error;
        foreach (var key in Keys)if (args.TryGetValue(key,out string? raw))p[key]=raw;
        return null;
    }
}
