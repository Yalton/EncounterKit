#nullable enable
using System.Collections.Generic;

namespace EncounterKit;

/// <summary>
/// Penalises archetypes that have shown up recently, so an encounter does not become the same
/// squad four times.
/// </summary>
/// <remarks>
/// Two ring buffers: one for the current encounter, one across recent encounters. An archetype
/// in either has its selection weight multiplied down rather than excluded — a repeat should be
/// unlikely, not impossible, or the composer runs out of options at exactly the moment the
/// budget is largest.
/// </remarks>
public sealed class ArchetypeDiversity
{
    /// <summary>Creates one. The first kit object in a process prints the liveness marker.</summary>
    public ArchetypeDiversity() => KitLive.Announce();

    private readonly List<string> _recentInEncounter = new();
    private readonly List<string> _recentAcrossEncounters = new();

    /// <summary>How many recent picks within one encounter to remember.</summary>
    public int InEncounterLookback { get; set; } = 3;

    /// <summary>How many picks to carry across encounter boundaries.</summary>
    public int AcrossEncounterLookback { get; set; } = 3;

    /// <summary>Weight multiplier for an archetype already used this encounter.</summary>
    public float InEncounterPenalty { get; set; } = 0.25f;

    /// <summary>Weight multiplier for one used in a recent previous encounter.</summary>
    public float AcrossEncounterPenalty { get; set; } = 0.6f;

    /// <summary>Records a pick.</summary>
    public void Record(string archetypeId)
    {
        if (string.IsNullOrEmpty(archetypeId)) return;
        _recentInEncounter.Add(archetypeId);
        while (_recentInEncounter.Count > InEncounterLookback) _recentInEncounter.RemoveAt(0);
    }

    /// <summary>
    /// Folds this encounter's picks into the cross-encounter memory and clears the in-encounter
    /// one. Call between encounters.
    /// </summary>
    public void EndEncounter()
    {
        foreach (var id in _recentInEncounter)
        {
            _recentAcrossEncounters.Add(id);
            while (_recentAcrossEncounters.Count > AcrossEncounterLookback)
                _recentAcrossEncounters.RemoveAt(0);
        }
        _recentInEncounter.Clear();
    }

    /// <summary>
    /// A weight multiplier in (0, 1] for a candidate. Both penalties apply if both match, so
    /// something used twice recently is strongly discouraged without ever being barred.
    /// </summary>
    public float MultiplierFor(string archetypeId)
    {
        var multiplier = 1f;
        if (_recentInEncounter.Contains(archetypeId)) multiplier *= InEncounterPenalty;
        if (_recentAcrossEncounters.Contains(archetypeId)) multiplier *= AcrossEncounterPenalty;
        return multiplier;
    }

    public void Reset()
    {
        _recentInEncounter.Clear();
        _recentAcrossEncounters.Clear();
    }
}
