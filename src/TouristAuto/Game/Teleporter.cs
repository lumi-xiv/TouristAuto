using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace TouristAuto.Game;

/// <summary>Native teleport and attunement checks (main aetherytes and aethernet shards).</summary>
public static unsafe class Teleporter
{
    public static bool IsAttuned(uint aetheryteId)
    {
        var ui = UIState.Instance();
        return ui != null && ui->IsAetheryteUnlocked(aetheryteId);
    }

    public static bool Teleport(uint aetheryteId)
    {
        var telepo = Telepo.Instance();
        return telepo != null && telepo->Teleport(aetheryteId, 0);
    }
}
