using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace ArenaMode.Server.Services;

/// <summary>
/// How strong a cartridge is, for every place that ranks cartridges: the Gun Game pool
/// (<see cref="LadderGenerator"/>) and the tiers of the Arena shops.
///
/// Ranked on what a round DOES, not on its penetration. Buckshot throws eight pellets and reads as
/// "penetration 2"; sorting on penetration alone put the best close-range round in the game at the bottom of
/// every shotgun's list. A missing number counts as 0, and a missing pellet count, 0 included, as one.
/// </summary>
/// <param name="Penetration">The round's penetration power.</param>
/// <param name="Damage">Damage per pellet.</param>
/// <param name="Shots">Pellets per shot, at least 1.</param>
/// <param name="Value">The score: penetration * 2 + damage * shots * 0.25. Higher is stronger; it compares
/// rounds of one calibre.</param>
internal readonly record struct ArenaAmmoScore(int Penetration, double Damage, double Shots, double Value)
{
    /// <summary>The score of a cartridge template's properties.</summary>
    internal static ArenaAmmoScore Of(TemplateItemProperties properties)
    {
        var penetration = properties.PenetrationPower ?? 0;
        var damage = properties.Damage ?? 0;
        var shots = Math.Max(1d, properties.ProjectileCount ?? 1);
        return new ArenaAmmoScore(penetration, damage, shots, penetration * 2d + damage * shots * 0.25d);
    }
}
