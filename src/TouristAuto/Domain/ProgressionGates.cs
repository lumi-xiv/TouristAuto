using System;
using System.Collections.Generic;
using System.Linq;

namespace TouristAuto.Domain;

public enum GateKind
{
    /// <summary>Available from the start (ARR #1 to #20, or no gate known).</summary>
    None,

    /// <summary>ARR #21 to #80: the first 20 vistas must be logged, then talk to Millith Ironheart.</summary>
    ArrFirstTwenty,

    /// <summary>Unlocked by completing a quest.</summary>
    Quest,
}

/// <summary>Vistas <see cref="First"/>..<see cref="Last"/> (0-based indices, inclusive) need <see cref="QuestId"/> (full Quest row id).</summary>
public sealed record QuestGate(int First, int Last, uint QuestId, string QuestName);

public readonly record struct VistaGate(GateKind Kind, QuestGate? Quest = null)
{
    public uint QuestId => Quest?.QuestId ?? 0;
}

/// <summary>Which progression unlocks each vista. Quest ranges come from game data (AdventureExPhase).</summary>
public sealed class ProgressionGates
{
    public const int ArrFirstGroupCount = 20;
    public const int ArrVistaCount = 80;

    private readonly QuestGate[] _gates;

    public ProgressionGates(IEnumerable<QuestGate> gates)
    {
        _gates = gates.OrderBy(g => g.First).ToArray();

        for (var i = 0; i < _gates.Length; i++)
        {
            if (_gates[i].First > _gates[i].Last)
            {
                throw new ArgumentException($"Gate for quest {_gates[i].QuestId} has an empty range.");
            }

            if (i > 0 && _gates[i].First <= _gates[i - 1].Last)
            {
                throw new ArgumentException($"Gates for quests {_gates[i - 1].QuestId} and {_gates[i].QuestId} overlap.");
            }
        }
    }

    public IReadOnlyList<QuestGate> QuestGates => _gates;

    public VistaGate For(int index)
    {
        if (index < ArrFirstGroupCount)
        {
            return new VistaGate(GateKind.None);
        }

        if (index < ArrVistaCount)
        {
            return new VistaGate(GateKind.ArrFirstTwenty);
        }

        foreach (var gate in _gates)
        {
            if (index >= gate.First && index <= gate.Last)
            {
                return new VistaGate(GateKind.Quest, gate);
            }
        }

        return new VistaGate(GateKind.None);
    }
}
