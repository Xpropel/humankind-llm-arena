using System;
using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Amplitude.Mercury.Interop.BattleAttackFailureFlags
    // Amplitude.Mercury.Firstpass.dll SHA-256 D144BEED6AC7FCF68F1D654DB25ABC26E24E5BE1BAD80BA7861BF0C2DBF123CD
    // Match the filtered names to every reported bit. Fail closed on new flags.
    public static class BattleRestrictionFlags
    {
        public static bool Match(EngineFlags mask)
        {
            if (mask?.EnumType!="BattleAttackFailureFlags" || mask.Names==null ||
                mask.Names.Length==0 || mask.Names.Length>30 || mask.MaskHex==null ||
                mask.MaskHex.Length<3 || mask.MaskHex.Length>18 || !mask.MaskHex.StartsWith("0x",StringComparison.Ordinal) ||
                !ulong.TryParse(mask.MaskHex.Substring(2),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out var bits) ||
                bits==0)return false;
            ulong seen=0;
            foreach(var name in mask.Names)
            {
                ulong flag;
                switch(name)
                {
                    case "Invalid":flag=0x1UL;break;
                    case "TooFar":flag=0x2UL;break;
                    case "OutOfSight":flag=0x4UL;break;
                    case "CannotAttack":flag=0x8UL;break;
                    case "CannotAttackTargetType":flag=0x10UL;break;
                    case "AlreadyDestroyed":flag=0x20UL;break;
                    case "InvalidPath":flag=0x40UL;break;
                    case "LandSeaIncompatible":flag=0x80UL;break;
                    case "SeaLandIncompatible":flag=0x100UL;break;
                    case "LandSeafaringIncompatible":flag=0x200UL;break;
                    case "AlreadyPlayed":flag=0x400UL;break;
                    case "NoMovePlayability":flag=0x800UL;break;
                    case "NoAttackPlayability":flag=0x1000UL;break;
                    case "OutOfArea":flag=0x2000UL;break;
                    case "EnemyUnitAtDestination":flag=0x4000UL;break;
                    case "CannotSwap":flag=0x8000UL;break;
                    case "NoEnemyTarget":flag=0x10000UL;break;
                    case "NeedToMoveFirst":flag=0x20000UL;break;
                    case "OutOfRangeNoMove":flag=0x40000UL;break;
                    case "CannotTargetYourself":flag=0x80000UL;break;
                    case "OutOfRoundMovement":flag=0x100000UL;break;
                    case "InvalidAttackTransition":flag=0x200000UL;break;
                    case "NoOrderStacking":flag=0x400000UL;break;
                    case "CannotMoveImmobile":flag=0x800000UL;break;
                    case "CannotMeleeAttackHover":flag=0x1000000UL;break;
                    case "OutOfDeploymentArea":flag=0x2000000UL;break;
                    case "IncorrectBattleState":flag=0x4000000UL;break;
                    case "WrongEmpire":flag=0x8000000UL;break;
                    case "NotYourTurnToPlay":flag=0x10000000UL;break;
                    case "BlockedByNeighbour":flag=0x20000000UL;break;
                    default:return false;
                }
                if ((seen&flag)!=0)return false;
                seen|=flag;
            }
            return seen==bits;
        }
    }
}
