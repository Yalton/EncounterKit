#nullable enable
using System;
using System.Collections.Generic;

namespace EncounterKit;

/// <summary>
/// Turns a difficulty step into a spending plan: a points budget, split into timed chunks,
/// each filled with archetypes chosen by weight and diversity.
/// </summary>
/// <remarks>
/// Pure and node-free. It spawns nothing and knows nothing about enemies — it decides what
/// should appear and when, and hands you a list of ids.
/// <para>
/// Budgeting rather than counting is what makes an encounter system scale. "Twelve enemies"
/// stops meaning anything once enemy types differ by an order of magnitude in threat; "600
/// points" keeps meaning the same thing forever, and lets one expensive elite substitute for a
/// crowd without a special case.
/// </para>
/// </remarks>
public static class EncounterPlanner
{
    // The first use of any kit type prints the liveness marker.
    static EncounterPlanner() => KitLive.Announce();

    /// <summary>
    /// Points an encounter is worth at <paramref name="step"/>.
    /// </summary>
    /// <remarks>
    /// Pseudo-exponential: each step adds a fixed amount, and every
    /// <see cref="BudgetCurve.GrowthInterval"/> steps that amount compounds. The result feels
    /// linear early — where a player is learning and a difficulty spike is just confusing — and
    /// accelerates later, without the runaway of a pure exponential.
    /// </remarks>
    public static int Budget(int step, BudgetCurve curve)
    {
        if (step <= 1) return curve.BasePoints;

        var total = (float)curve.BasePoints;
        var growth = 1f;
        var interval = Math.Max(1, curve.GrowthInterval);

        for (var s = 2; s <= step; s++)
        {
            if ((s - 1) % interval == 0) growth *= curve.GrowthMultiplier;
            total += curve.PointsPerStep * growth;
        }

        return (int)MathF.Round(total);
    }

    /// <summary>How long an encounter at this step should last.</summary>
    public static float Duration(int step, ChunkPlan plan) =>
        plan.BaseDurationSeconds + Math.Max(0, step - 1) * plan.DurationPerStepSeconds;

    /// <summary>
    /// Splits a budget into timed chunks whose sizes rise and fall.
    /// </summary>
    /// <remarks>
    /// Chunk budgets follow a sine so pressure comes in waves rather than a flat drip — the
    /// lulls are what make the peaks read as peaks. Any rounding remainder goes to the last
    /// chunk, so the parts always sum to the whole.
    /// </remarks>
    public static IReadOnlyList<(int Index, float AtSeconds, int Budget)> PlanChunks(
        int totalBudget, int step, ChunkPlan plan)
    {
        var perChunk = Math.Max(1, plan.PointsPerChunk);
        var count = Math.Clamp(
            (int)MathF.Round(totalBudget / (float)perChunk),
            Math.Max(1, plan.MinChunks),
            Math.Max(Math.Max(1, plan.MinChunks), plan.MaxChunks));

        var duration = Duration(step, plan);
        var chunks = new List<(int, float, int)>(count);

        // Weight each chunk by 1 + amplitude * sin(...), then normalise so the weights spend
        // exactly the budget regardless of where the curve happens to land.
        var weights = new float[count];
        var weightTotal = 0f;
        for (var i = 0; i < count; i++)
        {
            var phase = count == 1 ? 0f : i / (float)(count - 1);
            var wave = MathF.Sin(phase * plan.SineFrequency * MathF.Tau + plan.SinePhaseOffset);
            weights[i] = MathF.Max(0.05f, 1f + plan.SineAmplitude * wave);
            weightTotal += weights[i];
        }

        var assigned = 0;
        for (var i = 0; i < count; i++)
        {
            var at = count == 1 ? 0f : i / (float)count * duration;
            var budget = i == count - 1
                ? totalBudget - assigned                       // remainder to the last chunk
                : (int)MathF.Round(totalBudget * (weights[i] / weightTotal));
            budget = Math.Max(0, budget);
            assigned += budget;
            chunks.Add((i, at, budget));
        }

        return chunks;
    }

    /// <summary>
    /// Fills one chunk by repeatedly picking an affordable archetype until the budget cannot
    /// buy anything else.
    /// </summary>
    /// <param name="budget">Points to spend.</param>
    /// <param name="archetypes">Everything that could appear.</param>
    /// <param name="step">Difficulty step, checked against each archetype's eligibility.</param>
    /// <param name="diversity">Applies repeat penalties, and records what was picked. Optional.</param>
    /// <param name="randRange">Inclusive-both-ends roll, as in <c>rng.RandiRange</c>.</param>
    /// <param name="picks">Chosen ids, in order.</param>
    /// <returns>Points actually spent, which may be under budget when nothing affordable remains.</returns>
    public static int FillChunk(
        int budget,
        IReadOnlyList<ArchetypeDef> archetypes,
        int step,
        ArchetypeDiversity? diversity,
        Func<int, int, int> randRange,
        out IReadOnlyList<string> picks)
    {
        if (archetypes is null) throw new ArgumentNullException(nameof(archetypes));
        if (randRange is null) throw new ArgumentNullException(nameof(randRange));

        var chosen = new List<string>();
        var spent = 0;
        var remaining = budget;

        // Bounded so a zero-cost archetype cannot spin here forever.
        var guard = 0;
        while (remaining > 0 && guard++ < 4096)
        {
            var affordable = new List<ArchetypeDef>();
            var weights = new List<float>();
            var weightTotal = 0f;

            for (var i = 0; i < archetypes.Count; i++)
            {
                var archetype = archetypes[i];
                if (archetype.Cost <= 0 || archetype.Cost > remaining) continue;
                if (archetype.Weight <= 0 || !archetype.EligibleAt(step)) continue;

                var weight = archetype.Weight * (diversity?.MultiplierFor(archetype.Id) ?? 1f);
                if (weight <= 0f) continue;

                affordable.Add(archetype);
                weights.Add(weight);
                weightTotal += weight;
            }

            if (affordable.Count == 0) break;

            // Roll over a scaled integer range so the float weights the diversity penalty
            // produces still resolve proportionally.
            var roll = randRange(1, Math.Max(1, (int)MathF.Round(weightTotal * 100f)));
            var accumulated = 0f;
            var index = affordable.Count - 1;
            for (var i = 0; i < weights.Count; i++)
            {
                accumulated += weights[i] * 100f;
                if (roll <= accumulated) { index = i; break; }
            }

            var picked = affordable[index];
            chosen.Add(picked.Id);
            diversity?.Record(picked.Id);
            spent += picked.Cost;
            remaining -= picked.Cost;
        }

        picks = chosen;
        return spent;
    }

    /// <summary>
    /// Plans a whole encounter: budget, chunks, and each chunk's contents.
    /// </summary>
    /// <param name="step">Difficulty step.</param>
    /// <param name="archetypes">Everything that could appear.</param>
    /// <param name="randRange">Inclusive-both-ends roll.</param>
    /// <param name="curve">Budget curve.</param>
    /// <param name="plan">Chunk shaping.</param>
    /// <param name="diversity">Optional repeat penalties.</param>
    /// <param name="multiplier">
    /// Scales the budget — pass <see cref="HeatMeter.Multiplier"/> to make the encounter respond
    /// to how the player is doing.
    /// </param>
    public static IReadOnlyList<EncounterChunk> Plan(
        int step,
        IReadOnlyList<ArchetypeDef> archetypes,
        Func<int, int, int> randRange,
        BudgetCurve curve = default,
        ChunkPlan plan = default,
        ArchetypeDiversity? diversity = null,
        float multiplier = 1f)
    {
        if (curve.Equals(default(BudgetCurve))) curve = BudgetCurve.Default;
        if (plan.Equals(default(ChunkPlan))) plan = ChunkPlan.Default;

        var total = (int)MathF.Round(Budget(step, curve) * MathF.Max(0f, multiplier));
        var slices = PlanChunks(total, step, plan);

        var result = new List<EncounterChunk>(slices.Count);
        foreach (var (index, at, chunkBudget) in slices)
        {
            var spent = FillChunk(chunkBudget, archetypes, step, diversity, randRange, out var picks);
            result.Add(new EncounterChunk(index, at, chunkBudget, spent, picks));
        }
        return result;
    }
}
