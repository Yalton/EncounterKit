#nullable enable
using System.Collections.Generic;

namespace EncounterKit;

/// <summary>
/// One thing the planner may spend budget on — an enemy type, a squad template, a hazard.
/// </summary>
/// <param name="Id">Caller-defined id. The planner never interprets it.</param>
/// <param name="Cost">Points this costs from the budget. Must be positive to be spendable.</param>
/// <param name="Weight">Selection weight before diversity is applied. Zero excludes it.</param>
/// <param name="MinDifficulty">Earliest difficulty step this may appear at.</param>
/// <param name="MaxDifficulty">Latest, or -1 for no upper bound.</param>
public readonly record struct ArchetypeDef(
    string Id,
    int Cost,
    int Weight = 10,
    int MinDifficulty = 0,
    int MaxDifficulty = -1)
{
    public bool EligibleAt(int difficulty) =>
        difficulty >= MinDifficulty && (MaxDifficulty < 0 || difficulty <= MaxDifficulty);
}

/// <summary>
/// One slice of an encounter: what to spawn, when, and what it cost.
/// </summary>
/// <param name="Index">Position in the encounter, from 0.</param>
/// <param name="AtSeconds">When this chunk should spawn, relative to the encounter start.</param>
/// <param name="Budget">Points allotted to this chunk.</param>
/// <param name="Spent">Points actually spent. Below <paramref name="Budget"/> when nothing
/// affordable was left.</param>
/// <param name="Picks">Archetype ids to spawn, in the order they were chosen.</param>
public sealed record EncounterChunk(
    int Index, float AtSeconds, int Budget, int Spent, IReadOnlyList<string> Picks);

/// <summary>
/// The budget curve: how many points an encounter is worth at a given difficulty step.
/// </summary>
/// <param name="BasePoints">Points at step 1.</param>
/// <param name="PointsPerStep">Added per step, before growth.</param>
/// <param name="GrowthInterval">
/// Every N steps the per-step gain is multiplied by <paramref name="GrowthMultiplier"/>.
/// </param>
/// <param name="GrowthMultiplier">Compounding applied at each interval.</param>
public readonly record struct BudgetCurve(
    int BasePoints = 80,
    float PointsPerStep = 60f,
    int GrowthInterval = 5,
    float GrowthMultiplier = 1.35f)
{
    /// <summary>Spelled-out defaults. A record struct's parameterless constructor zeroes every
    /// field rather than applying the values above, which would make every budget zero.</summary>
    public static BudgetCurve Default => new(80, 60f, 5, 1.35f);
}

/// <summary>How an encounter's budget is split into chunks and spread over time.</summary>
/// <param name="PointsPerChunk">Target points per chunk; decides how many there are.</param>
/// <param name="MinChunks">Fewest chunks, however small the budget.</param>
/// <param name="MaxChunks">Most chunks, however large.</param>
/// <param name="BaseDurationSeconds">Encounter length at step 1.</param>
/// <param name="DurationPerStepSeconds">Added length per difficulty step.</param>
/// <param name="SineAmplitude">
/// How far chunk budgets swing above and below flat, 0 to 1. Zero spreads them evenly.
/// </param>
/// <param name="SineFrequency">Peaks across one encounter. Two or three reads as waves of pressure.</param>
/// <param name="SinePhaseOffset">
/// Starting phase in radians. Roughly −π/2 starts in a lull, which gives the player a moment
/// to breathe before the first peak.
/// </param>
public readonly record struct ChunkPlan(
    int PointsPerChunk = 200,
    int MinChunks = 4,
    int MaxChunks = 12,
    float BaseDurationSeconds = 60f,
    float DurationPerStepSeconds = 2f,
    float SineAmplitude = 0.5f,
    float SineFrequency = 2.5f,
    float SinePhaseOffset = -1.5708f)
{
    public static ChunkPlan Default => new(200, 4, 12, 60f, 2f, 0.5f, 2.5f, -1.5708f);
}
