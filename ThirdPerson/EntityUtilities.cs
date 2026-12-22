using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace ThirdPerson;

public static class EntityUtilities
{
    public static bool IsInfrontOfPlayer(this CCSPlayerController player1, CCSPlayerController player2)
    {
        if (!player1.IsValid || !player2.IsValid || !player1.PlayerPawn.IsValid || !player2.PlayerPawn.IsValid)
            return false;

        var player1Pawn = player1.PlayerPawn.Value;
        var player2Pawn = player2.PlayerPawn.Value;
        if (player1Pawn == null || player2Pawn == null || player1Pawn.AbsOrigin == null || player2Pawn.AbsOrigin == null)
            return false;

        var yawAngleRadians = (float)(player1Pawn.EyeAngles.Y * Math.PI / 180.0);

        Vector player1Direction = new(
            MathF.Cos(yawAngleRadians),
            MathF.Sin(yawAngleRadians),
            0
        );

        Vector player1ToPlayer2 = player2Pawn.AbsOrigin - player1Pawn.AbsOrigin;
        float dotProduct = player1ToPlayer2.Dot(player1Direction);

        return dotProduct < 0;
    }

    public static float Dot(this Vector vector1, Vector vector2)
    {
        return vector1.X * vector2.X + vector1.Y * vector2.Y + vector1.Z * vector2.Z;
    }
}
