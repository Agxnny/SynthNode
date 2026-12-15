namespace SynthNode.Core.Strategy;

public enum FocusAvailability
{
    /// <summary>Implemented and usable in this game now.</summary>
    Available,
    /// <summary>Implemented in part; the detail says which part is automated.</summary>
    Partial,
    /// <summary>Implemented, but the game or the player's configuration does not allow it now.</summary>
    Unavailable,
    /// <summary>Part of the strategic vocabulary for a future module; nothing is automated.</summary>
    NotImplemented,
}

public sealed record FocusDefinition(
    FocusId Id,
    string Name,
    string Description,
    bool Implemented,
    string? GameSystem,
    string Note);

public sealed record FocusStatus(FocusId Id, string Name, string Description, FocusAvailability Availability, string Detail)
{
    /// <summary>The player may choose it as a primary or secondary focus.</summary>
    public bool Selectable => Availability is FocusAvailability.Available or FocusAvailability.Partial;
}

/// <summary>
/// The fixed focus vocabulary and its availability rules. Availability reflects what this version
/// implements and what the connected game allows; a focus is never reported as operational because
/// it exists in the vocabulary.
/// </summary>
public static class FocusCatalog
{
    public static readonly IReadOnlyList<FocusDefinition> All =
    [
        new(FocusId.AutomaticProgression, "Automatic progression", "SynthNode picks money, experience or balanced progression from game conditions.", true, null, ""),
        new(FocusId.BalancedProgression, "Balanced progression", "Split hacking capacity between money and hacking experience.", true, null, ""),
        new(FocusId.MoneyGeneration, "Money generation", "Use hacking capacity for the most productive money targets.", true, null, ""),
        new(FocusId.HackingExperience, "Hacking experience", "Use hacking capacity mainly for experience-efficient operations.", true, null, ""),
        new(FocusId.InfrastructureExpansion, "Infrastructure expansion", "Grow execution capacity.", true, null,
            "Root access on reachable servers is automated. Buying servers and upgrading home are not implemented; money is prioritised so you can buy them."),
        new(FocusId.ProgramAcquisition, "Program acquisition", "Obtain port openers and other programs.", false, null,
            "Program purchase and creation are not automated. Use an 'Acquire program' objective to track one you buy or create in game."),
        new(FocusId.PlayerDevelopment, "Player development", "Train skills and stats.", false, null, "Training and work automation are not implemented."),
        new(FocusId.FactionReputation, "Faction reputation", "Earn reputation with factions.", false, null, "Faction automation is not implemented."),
        new(FocusId.AugmentationAcquisition, "Augmentation acquisition", "Buy and install augmentations.", false, null, "Augmentation purchasing and installation are not implemented."),
        new(FocusId.HacknetDevelopment, "Hacknet development", "Invest in Hacknet nodes or servers.", false, null, "Hacknet automation is not implemented."),
        new(FocusId.StockMarket, "Stock market development", "Trade on the stock market.", false, null, "Stock trading is not implemented."),
        new(FocusId.GangDevelopment, "Gang development", "Manage a gang.", false, "game.gang", "Gang automation is not implemented."),
        new(FocusId.SleeveDevelopment, "Sleeve development", "Manage sleeves.", false, "game.sleeves", "Sleeve automation is not implemented."),
        new(FocusId.BladeburnerProgression, "Bladeburner progression", "Progress in Bladeburner.", false, "game.bladeburner", "Bladeburner automation is not implemented."),
        new(FocusId.CorporationDevelopment, "Corporation development", "Run a corporation.", false, "game.corporation", "Corporation automation is not implemented."),
        new(FocusId.StanekDevelopment, "Stanek development", "Charge Stanek's Gift.", false, "game.stanek", "Stanek optimisation is not implemented."),
        new(FocusId.IpvgoProgression, "IPvGO progression", "Play IPvGO.", false, null, "IPvGO automation is not implemented."),
        new(FocusId.DarknetProgression, "Darknet progression", "Progress through the darknet.", false, null, "Darknet automation is not implemented."),
        new(FocusId.BitNodeCompletion, "BitNode completion", "Complete the current BitNode.", false, null, "Comprehensive BitNode completion is not automated."),
        new(FocusId.CustomObjectives, "Custom objectives", "Follow your objective queue.", true, null, "Works through the objective queue in order."),
    ];

    public static FocusDefinition Get(FocusId id) => All.First(f => f.Id == id);
    public static string Name(FocusId id) => Get(id).Name;

    /// <summary>The hacking emphasis a focus asks for. Only implemented focuses map to one.</summary>
    public static double? MoneyShare(FocusId id) => id switch
    {
        FocusId.MoneyGeneration => HackingProfile.MoneyOnly,
        FocusId.InfrastructureExpansion => HackingProfile.MoneyOnly,
        FocusId.BalancedProgression => HackingProfile.BalancedShare,
        FocusId.HackingExperience => HackingProfile.ExperienceShare,
        _ => null,
    };

    /// <summary>
    /// Evaluate every focus against the module reports and the capability registry.
    /// </summary>
    public static IReadOnlyList<FocusStatus> Evaluate(IReadOnlyList<ModuleReport> modules, IReadOnlyList<CapabilityView> capabilities)
    {
        var hacking = modules.FirstOrDefault(m => m.Id == ModuleIds.Hacking);
        var root = modules.FirstOrDefault(m => m.Id == ModuleIds.Root);
        var hackingUsable = hacking is not null && hacking.CanContribute;
        var hackingWhy = hacking is null ? "the hacking module is unavailable" : hacking.CanContribute ? "" : hacking.Summary;
        var list = new List<FocusStatus>();
        foreach (var f in All)
        {
            FocusAvailability a;
            string detail;
            if (!f.Implemented)
            {
                a = FocusAvailability.NotImplemented;
                detail = f.Note;
                if (f.GameSystem is not null && capabilities.FirstOrDefault(c => c.Id == f.GameSystem) is { } cap)
                    detail += cap.Status switch
                    {
                        CapabilityStatus.MissingPrerequisite => $" In this game it is also locked ({cap.Detail}).",
                        CapabilityStatus.Disabled => " The game has unlocked it.",
                        _ => "",
                    };
            }
            else if (f.Id == FocusId.CustomObjectives)
            {
                a = FocusAvailability.Available;
                detail = f.Note;
            }
            else if (!hackingUsable)
            {
                a = FocusAvailability.Unavailable;
                detail = $"Needs the basic hacking module: {hackingWhy}.";
            }
            else if (f.Id == FocusId.InfrastructureExpansion)
            {
                a = FocusAvailability.Partial;
                detail = f.Note + (root is { CanContribute: false } ? $" Root management: {root.Summary}." : "");
            }
            else
            {
                a = FocusAvailability.Available;
                detail = f.Description;
            }
            list.Add(new FocusStatus(f.Id, f.Name, f.Description, a, detail));
        }
        return list;
    }
}
