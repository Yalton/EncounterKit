#nullable enable
using System;

namespace EncounterKit;

/// <summary>Tuning for <see cref="HeatMeter"/>.</summary>
/// <param name="Max">Ceiling. Heat is clamped to it.</param>
/// <param name="DecayPerSecond">Base drain while nothing is happening.</param>
/// <param name="DecayAcceleration">
/// Extra drain per point of current heat, so high heat bleeds off faster than low heat. This
/// is what stops a good player pinning the meter at maximum forever.
/// </param>
/// <param name="DamagePenalty">Heat removed each time the player is hit.</param>
/// <param name="UndamagedGainPerSecond">Heat gained per second while untouched.</param>
/// <param name="MinMultiplier">Multiplier at zero heat.</param>
/// <param name="MaxMultiplier">Ceiling on the multiplier, however high heat gets.</param>
/// <param name="MultiplierPerHeat">Multiplier added per point of heat.</param>
/// <param name="CarryOverFraction">Fraction of heat kept between encounters.</param>
public readonly record struct HeatSettings(
    float Max = 200f,
    float DecayPerSecond = 0.5f,
    float DecayAcceleration = 0.02f,
    float DamagePenalty = 15f,
    float UndamagedGainPerSecond = 0.5f,
    float MinMultiplier = 1f,
    float MaxMultiplier = 2f,
    float MultiplierPerHeat = 0.005f,
    float CarryOverFraction = 0.75f)
{
    /// <summary>Spelled-out defaults — a record struct's parameterless constructor zeroes
    /// every field rather than applying the values above.</summary>
    public static HeatSettings Default => new(200f, 0.5f, 0.02f, 15f, 0.5f, 1f, 2f, 0.005f, 0.75f);
}

/// <summary>
/// A continuous difficulty meter driven by how well the player is doing.
/// </summary>
/// <remarks>
/// Heat builds from performance — kills, headshots, multikills, going untouched — drains over
/// time, and drops hard when the player takes a hit. It then scales the next encounter's
/// budget and can buy mid-encounter reinforcements.
/// <para>
/// The reason it is a meter rather than a score: it is <em>current</em> performance, not
/// cumulative. A player who was doing well ten minutes ago and is struggling now should get an
/// easier encounter, and only something that decays does that. Accelerating decay means the
/// meter also cannot be parked at the top.
/// </para>
/// <para>
/// Pure and node-free. It never reads a health component or subscribes to a kill signal — you
/// tell it what happened.
/// </para>
/// </remarks>
public sealed class HeatMeter
{
    private readonly HeatSettings _settings;
    private bool _tookDamageThisEncounter;

    public HeatMeter(HeatSettings settings = default)
    {
        KitLive.Announce();
        _settings = settings.Equals(default(HeatSettings)) ? HeatSettings.Default : settings;
    }

    public HeatSettings Settings => _settings;

    /// <summary>Current heat, from 0 to <see cref="HeatSettings.Max"/>.</summary>
    public float Heat { get; private set; }

    /// <summary>Heat as a 0-to-1 fraction of the maximum — for a meter in the HUD.</summary>
    public float Fraction => _settings.Max <= 0f ? 0f : Math.Clamp(Heat / _settings.Max, 0f, 1f);

    /// <summary>True if the player has been hit since the current encounter began.</summary>
    public bool TookDamageThisEncounter => _tookDamageThisEncounter;

    /// <summary>Adds heat for something the player did well. Negative amounts are ignored —
    /// use <see cref="TakeDamage"/> for the penalty, so the two paths stay distinguishable.</summary>
    public void Reward(float amount)
    {
        if (amount <= 0f) return;
        Heat = Math.Clamp(Heat + amount, 0f, _settings.Max);
    }

    /// <summary>Applies the damage penalty and records that the encounter is no longer clean.</summary>
    public void TakeDamage()
    {
        _tookDamageThisEncounter = true;
        Heat = Math.Clamp(Heat - _settings.DamagePenalty, 0f, _settings.Max);
    }

    /// <summary>
    /// Advances one frame: decays heat, and rewards going untouched.
    /// </summary>
    /// <param name="delta">Seconds elapsed.</param>
    /// <param name="undamagedSinceLastHit">
    /// True while the player has not been hit recently — drives the untouched bonus. Pass
    /// false whenever you consider them "in trouble".
    /// </param>
    public void Tick(double delta, bool undamagedSinceLastHit = true)
    {
        var seconds = (float)delta;
        if (seconds <= 0f) return;

        if (undamagedSinceLastHit) Heat += _settings.UndamagedGainPerSecond * seconds;

        // Decay accelerates with the current level, so the top of the meter is a place you
        // pass through rather than sit at.
        var decay = (_settings.DecayPerSecond + Heat * _settings.DecayAcceleration) * seconds;
        Heat = Math.Clamp(Heat - decay, 0f, _settings.Max);
    }

    /// <summary>
    /// The budget multiplier this heat is worth, clamped between the configured bounds.
    /// </summary>
    /// <param name="cleanEncounterBonus">
    /// Extra added when the last encounter was completed untouched. Applied before clamping.
    /// </param>
    public float Multiplier(float cleanEncounterBonus = 0f)
    {
        var bonus = Heat * _settings.MultiplierPerHeat;
        if (!_tookDamageThisEncounter) bonus += cleanEncounterBonus;
        return Math.Clamp(_settings.MinMultiplier + bonus, _settings.MinMultiplier, _settings.MaxMultiplier);
    }

    /// <summary>
    /// Extra points heat should buy mid-encounter, above a threshold.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="Multiplier"/> because it answers a different question: the
    /// multiplier sizes the <em>next</em> encounter, this reinforces the one already running
    /// when the player is walking through it.
    /// </remarks>
    public int BonusPoints(float threshold, float pointsPerHeat)
    {
        if (Heat < threshold) return 0;
        return (int)MathF.Round((Heat - threshold) * pointsPerHeat);
    }

    /// <summary>
    /// Ends an encounter: carries a fraction of the heat forward and clears the clean-run flag.
    /// </summary>
    /// <remarks>
    /// Carrying heat over is what makes a strong run feel like momentum rather than a series of
    /// unrelated fights. Carrying <em>all</em> of it would let one good encounter pin the
    /// difficulty for the rest of the session.
    /// </remarks>
    public void EndEncounter()
    {
        Heat = Math.Clamp(Heat * _settings.CarryOverFraction, 0f, _settings.Max);
        _tookDamageThisEncounter = false;
    }

    /// <summary>Clears everything — a death, or a new run.</summary>
    public void Reset()
    {
        Heat = 0f;
        _tookDamageThisEncounter = false;
    }
}
