namespace Kf.CircuitDesigner.Core.Domain.Simulation;

/// <summary>
/// Immutable driver skill &amp; variability profile (built-in or user-created in SQLite).
/// All skill parameters are strictly bounded in [0.85, 1.00] — never inflating physical tyre grip above 1.0.
/// </summary>
public sealed record DriverProfile
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Code { get; init; }
    public required string ArchetypeLabel { get; init; }
    public required bool IsBuiltIn { get; init; }

    /// <summary>0.85 (early conservative braker) to 1.00 (razor threshold late braker).</summary>
    public required double BrakingSkill { get; init; }

    /// <summary>0.85 to 1.00 mid-corner apex speed &amp; line precision.</summary>
    public required double CorneringSkill { get; init; }

    /// <summary>0.85 to 1.00 throttle application &amp; traction control smoothness on corner exit.</summary>
    public required double ExitSkill { get; init; }

    /// <summary>0.85 to 1.00 stint tyre preservation &amp; thermal discipline.</summary>
    public required double TyreManagement { get; init; }

    /// <summary>0.00 (exact predictable benchmark) to 0.70 (lively human corner-to-corner variance).</summary>
    public required double Variability { get; init; }

    /// <summary>0.30 (cautious) to 1.00 (opportunistic overtaking in Race Mode).</summary>
    public required double Aggression { get; init; }

    public DriverProfile Normalized() => this with
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Custom Driver" : Name.Trim(),
        Code = NormalizeCode(Code, Name),
        ArchetypeLabel = string.IsNullOrWhiteSpace(ArchetypeLabel) ? "CUSTOM" : ArchetypeLabel.Trim().ToUpperInvariant(),
        BrakingSkill = Math.Clamp(BrakingSkill, 0.85, 1.00),
        CorneringSkill = Math.Clamp(CorneringSkill, 0.85, 1.00),
        ExitSkill = Math.Clamp(ExitSkill, 0.85, 1.00),
        TyreManagement = Math.Clamp(TyreManagement, 0.85, 1.00),
        Variability = Math.Clamp(Variability, 0.00, 0.70),
        Aggression = Math.Clamp(Aggression, 0.30, 1.00)
    };

    private static string NormalizeCode(string code, string fallbackName)
    {
        var raw = new string((string.IsNullOrWhiteSpace(code) ? fallbackName : code)
            .Where(char.IsLetterOrDigit)
            .ToArray())
            .ToUpperInvariant();
        if (raw.Length >= 3) return raw[..3];
        if (raw.Length > 0) return raw.PadRight(3, 'X');
        return "DRV";
    }
}

public static class DriverProfileCatalog
{
    public const string PredictableId = "driver-predictable";
    public const string LateBrakerId = "driver-late-braker";
    public const string CornerCarverId = "driver-corner-carver";
    public const string ExitSpecialistId = "driver-exit-specialist";
    public const string TyreWhispererId = "driver-tyre-whisperer";
    public const string ClubRacerId = "driver-club-racer";
    public const string BoldRookieId = "driver-bold-rookie";

    public static IReadOnlyList<DriverProfile> BuiltIn { get; } =
    [
        new DriverProfile
        {
            Id = PredictableId,
            Name = "Predictable (Benchmark)",
            Code = "TST",
            ArchetypeLabel = "EXACT BENCHMARK",
            IsBuiltIn = true,
            BrakingSkill = 0.98,
            CorneringSkill = 0.98,
            ExitSkill = 0.98,
            TyreManagement = 1.00,
            Variability = 0.00,
            Aggression = 0.65
        },
        new DriverProfile
        {
            Id = LateBrakerId,
            Name = "M. Apex",
            Code = "APX",
            ArchetypeLabel = "LATE BRAKER",
            IsBuiltIn = true,
            BrakingSkill = 1.00,
            CorneringSkill = 0.97,
            ExitSkill = 0.95,
            TyreManagement = 0.92,
            Variability = 0.22,
            Aggression = 0.92
        },
        new DriverProfile
        {
            Id = CornerCarverId,
            Name = "S. Flow",
            Code = "FLW",
            ArchetypeLabel = "CORNER CARVER",
            IsBuiltIn = true,
            BrakingSkill = 0.95,
            CorneringSkill = 1.00,
            ExitSkill = 0.97,
            TyreManagement = 0.98,
            Variability = 0.18,
            Aggression = 0.72
        },
        new DriverProfile
        {
            Id = ExitSpecialistId,
            Name = "L. Drive",
            Code = "DRV",
            ArchetypeLabel = "EXIT SPECIALIST",
            IsBuiltIn = true,
            BrakingSkill = 0.95,
            CorneringSkill = 0.96,
            ExitSkill = 1.00,
            TyreManagement = 0.95,
            Variability = 0.22,
            Aggression = 0.84
        },
        new DriverProfile
        {
            Id = TyreWhispererId,
            Name = "E. Stint",
            Code = "STN",
            ArchetypeLabel = "TYRE WHISPERER",
            IsBuiltIn = true,
            BrakingSkill = 0.94,
            CorneringSkill = 0.97,
            ExitSkill = 0.97,
            TyreManagement = 1.00,
            Variability = 0.16,
            Aggression = 0.62
        },
        new DriverProfile
        {
            Id = ClubRacerId,
            Name = "C. Club",
            Code = "CLB",
            ArchetypeLabel = "CLUB RACER",
            IsBuiltIn = true,
            BrakingSkill = 0.92,
            CorneringSkill = 0.94,
            ExitSkill = 0.93,
            TyreManagement = 0.92,
            Variability = 0.42,
            Aggression = 0.70
        },
        new DriverProfile
        {
            Id = BoldRookieId,
            Name = "R. Rook",
            Code = "ROK",
            ArchetypeLabel = "BOLD ROOKIE",
            IsBuiltIn = true,
            BrakingSkill = 0.93,
            CorneringSkill = 0.92,
            ExitSkill = 0.91,
            TyreManagement = 0.88,
            Variability = 0.60,
            Aggression = 0.88
        }
    ];

    public static DriverProfile DefaultPredictable => BuiltIn[0];

    public static DriverProfile Resolve(string? id, IEnumerable<DriverProfile>? customProfiles = null)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            var matchBuiltIn = BuiltIn.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
            if (matchBuiltIn is not null) return matchBuiltIn;

            if (customProfiles is not null)
            {
                var matchCustom = customProfiles.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
                if (matchCustom is not null) return matchCustom;
            }
        }
        return DefaultPredictable;
    }
}
