# EncounterKit (Godot C# addon)

An adaptive encounter director for Godot 4 / C#: a points budget that scales with
difficulty, split into timed chunks whose pressure rises and falls, filled by
weighted selection that resists repetition — all scaled by a heat meter that reads
how well the player is actually doing.

Dependency-free, and Godot-free in fact — nothing here has `using Godot`.

## Files

| File | Role |
|------|------|
| `EncounterTypes.cs` | `ArchetypeDef`, `EncounterChunk`, `BudgetCurve`, `ChunkPlan`. |
| `EncounterPlanner.cs` | Budget curve, chunk planning, weighted filling. |
| `HeatMeter.cs` | `HeatSettings`, `HeatMeter` — the adaptive difficulty meter. |
| `ArchetypeDiversity.cs` | Repeat penalties within and across encounters. |
| `KitLive.cs` | Prints the `[EncounterKit] live` marker once per process. |

No `Log.cs`: the only output is the one-time liveness marker.

## The idea

**Budget, don't count.** "Twelve enemies" stops meaning anything once enemy types
differ by an order of magnitude in threat. "600 points" keeps meaning the same
thing forever, and lets one expensive elite substitute for a crowd with no special
case.

**Adapt to the player in front of you, not to a curve.** Heat builds from kills
and clean play, drains over time, and drops hard when the player is hit. It scales
the next encounter and can buy reinforcements mid-fight.

## Install

```bash
git submodule add git@repo.billbert.co:artifactory/EncounterKit.git addons/EncounterKit
```

Submodule only: do not copy or edit the kit's files. If you already committed the
folder inline, `git rm -r --cached addons/EncounterKit` first; `git submodule add`
refuses a path that is already in the index.

## Wiring

No autoload and no setup step. Plan each wave from your roster and spawn what
the plan says; keep one `HeatMeter` for the run:

```csharp
using Godot;
using EncounterKit;

public partial class WaveDirector : Node
{
    private static readonly ArchetypeDef[] Roster =
    {
        new("grunt", Cost: 10, Weight: 10),
        new("brute", Cost: 50, Weight: 10, MinDifficulty: 3),
    };
    private readonly HeatMeter _heat = new();   // first kit object prints "[EncounterKit] live"
    private readonly RandomNumberGenerator _rng = new();
    private int _wave;

    public void StartNextWave()
    {
        _wave++;
        foreach (var chunk in EncounterPlanner.Plan(_wave, Roster, _rng.RandiRange,
                                                    multiplier: _heat.Multiplier()))
            GD.Print($"at {chunk.AtSeconds}s spawn {string.Join(", ", chunk.Picks)}");
    }

    public override void _Process(double delta) => _heat.Tick(delta);
}
```

Running the game prints `[EncounterKit] live` once, when the first kit object is
created or `EncounterPlanner` is first used. The kit has no Godot dependency, so
it writes the marker with `System.Console.WriteLine`, which lands on the same
stdout as `GD.Print`.

## API

```csharp
using EncounterKit;

var roster = new[]
{
    new ArchetypeDef("grunt", Cost: 10, Weight: 10),
    new ArchetypeDef("brute", Cost: 50, Weight: 10, MinDifficulty: 3),
    new ArchetypeDef("elite", Cost: 200, Weight: 5,  MinDifficulty: 5),
};

var heat = new HeatMeter();
var diversity = new ArchetypeDiversity();

// Per encounter.
var chunks = EncounterPlanner.Plan(
    step: waveNumber, roster, rng.RandiRange,
    BudgetCurve.Default, ChunkPlan.Default, diversity,
    multiplier: heat.Multiplier(cleanEncounterBonus: 0.1f));

foreach (var chunk in chunks)
    ScheduleSpawn(chunk.AtSeconds, chunk.Picks);

// While it runs.
heat.Tick(delta, undamagedSinceLastHit: SecondsSinceHit > 3f);
OnKill      += () => heat.Reward(3f);
OnHeadshot  += () => heat.Reward(5f);
OnPlayerHit += () => heat.TakeDamage();

// At the end.
heat.EndEncounter();
diversity.EndEncounter();
```

## Design notes

**The budget curve is pseudo-exponential, not exponential.** Each step adds a
fixed amount, and every N steps that amount compounds. Early steps feel linear —
where a player is still learning and a spike is just confusing — and later ones
accelerate, without the runaway a pure exponential gives by step 20.

**Chunk budgets follow a sine.** Pressure in waves, not a flat drip; the lulls are
what make the peaks read as peaks. The default phase starts in a lull, which gives
the player a moment before the first crest. Rounding remainder goes to the last
chunk, so the parts always sum to the whole.

**Diversity penalises, it never excludes.** A recently-used archetype has its
weight multiplied down. Excluding it outright would run the composer out of
options at exactly the moment the budget is largest.

**Heat decays, and the decay accelerates.** It is *current* performance, not a
score: a player who was dominating ten minutes ago and is drowning now should get
an easier fight, and only something that decays does that. The acceleration term
means the top of the meter is a place you pass through rather than sit at.

**Going untouched slows the bleed; it does not build heat.** With the default
tuning the untouched bonus exactly equals the base decay rate, so what remains is
the acceleration term — heat still trends to zero. Kills drive the meter; clean
play only lets you keep what you earned. The demo asserts this, because it is easy
to read the two numbers as "heat rises while safe" and they do not.

**Reinforcement is a separate question from sizing.** `Multiplier` sizes the *next*
encounter; `BonusPoints` reinforces the one already running when the player is
walking through it.

> ⚠ `BudgetCurve`, `ChunkPlan` and `HeatSettings` are record structs, so
> `new BudgetCurve()` and `default` **zero every field** rather than applying the
> defaults written on them — a zeroed budget curve produces zero-point encounters.
> Use `BudgetCurve.Default`, `ChunkPlan.Default`, `HeatSettings.Default`. Every
> entry point substitutes the defaults when handed a zeroed struct, and the demo
> asserts it.

## Porting caveats

Coupling-cut of `Astracide/.../WaveManagement/` (6,687 lines, 12 files). This is
the largest reduction in the library.

- **`WaveManager` (2,148 lines) and `SpawnManager` (1,961) were left behind
  entirely.** They own the wave state machine, spawn points, navmesh placement,
  entity instancing, boss and milestone logic, and reference `GameManager`,
  `EntityRegistry`, `BaseEnemy` and the map manager throughout. Spawning is yours;
  this module decides *what and when*.
- **`WaveCompositionBuilder` (973 lines) contributed its selection rule, not its
  code.** It resolves `WaveSquadTemplate` resources, `SquadSlot` role tags,
  `ChampionRoleTag` preferences and `EntityRegistryEntry` lookups. What
  generalised is weighted-by-cost selection under a budget with diversity applied.
- **`WavePerformanceTracker` (359 lines) → `HeatMeter`.** The tuning constants and
  the heat model survive almost exactly. Its `Health`, `PerformanceTracker`,
  `EntityRegistry` and `WaveCompositionBuilder` references do not — you report
  events instead.
- **`WavePointsCalculator` (356 lines) → `EncounterPlanner`.** The stepped-growth
  curve and sinusoidal chunk timing survive; its `RandomNumberGenerator` field and
  `Node` base do not.
- **`SquadDiversityTracker` → `ArchetypeDiversity`,** nearly verbatim. It was
  already pure and already the cleanest file in the system.
- **`ChampionManager`, `MusicManager` and the champion types were left behind.**
  Elite promotion and music state are their own systems.
- **Role tags and squad slots were dropped.** `SquadSlot`'s `RoleTag` /
  `ChampionRoleTag` / min-max counts are a composition grammar worth having, but
  they key off Astracide's role vocabulary. Layer them on top: pick an archetype
  here, expand it into a squad yourself.
- **`RandomNumberGenerator` → `Func<int, int, int>`.** Keeps the module Godot-free
  and lets the demo script exact rolls, which is how all 61 assertions are exact
  rather than statistical.

## Provenance

Extracted from `Astracide/Autoload/GameManager/Scripts/WaveManagement/`,
catalogued as B6 with `GameManager×102` — the highest coupling count in
`CATALOG-GAMEPLAY.md`, and the row I recommended leaving until last on the grounds
that the estimate was more likely low than high. It was: the two largest files are
not extractable at all. What came out is roughly 450 lines from 6,687, and it is
the interesting 450 — the budget curve, the pressure shape, the diversity rule and
the heat model.
