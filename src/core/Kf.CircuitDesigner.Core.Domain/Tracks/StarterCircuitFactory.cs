using Kf.CircuitDesigner.Core.Shared.Math;

namespace Kf.CircuitDesigner.Core.Domain.Tracks;

/// <summary>
/// Clean, real-scale starter circuits authored in world metres for immediate editing and testing.
/// </summary>
public static class StarterCircuitFactory
{
    public static readonly Guid ClubGrandPrixId = Guid.Parse("11111111-1111-4111-8111-111111111101");
    public static readonly Guid ApexHairpinId = Guid.Parse("11111111-1111-4111-8111-111111111102");
    public static readonly Guid ChicaneParkId = Guid.Parse("11111111-1111-4111-8111-111111111103");
    public static readonly Guid BankedSpeedwayId = Guid.Parse("11111111-1111-4111-8111-111111111104");
    public static readonly Guid KartArenaId = Guid.Parse("11111111-1111-4111-8111-111111111105");

    public static IReadOnlyList<TrackDraft> CreateAll() =>
    [
        CreateClubGrandPrix(),
        CreateApexHairpinSprint(),
        CreateChicaneTechnicalPark(),
        CreateBankedSpeedway(),
        CreateKartTechnicalArena()
    ];

    public static TrackDraft CreateBlankLoop(string name = "Untitled Circuit") => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Description = "Fresh 6-node closed loop ready for sculpting.",
        AuthoringDirection = TravelDirection.Counterclockwise,
        DrivingDirection = TravelDirection.Counterclockwise,
        DefaultRoadWidthMeters = 12.0,
        BankingMode = BankingMode.Physical,
        Nodes =
        [
            Node(0, -120),
            Node(220, -110),
            Node(240, 110),
            Node(0, 130),
            Node(-240, 110),
            Node(-220, -110)
        ]
    };

    public static TrackDraft CreateClubGrandPrix() => new()
    {
        Id = ClubGrandPrixId,
        Name = "Club Grand Prix",
        Description = "Flowing GP layout with a fast main straight, heavy-braking hairpin, sweeping esses, and a technical final sector.",
        AuthoringDirection = TravelDirection.Counterclockwise,
        DrivingDirection = TravelDirection.Clockwise,
        DefaultRoadWidthMeters = 13.0,
        BankingMode = BankingMode.Physical,
        Nodes =
        [
            // Node 0 centered on main straight so Start/Finish, gantry & 10+ pit boxes align cleanly
            Node(-70, -210, width: 14.0),
            Node(190, -210, width: 14.0),
            Node(420, -155, width: 13.5, crossfall: -2.5),
            Node(455, 20, width: 13.0, crossfall: -3.0),
            Node(270, 145, width: 12.5, crossfall: -2.0),
            Node(135, 45, width: 12.5, crossfall: 1.5),
            Node(-25, 195, width: 13.0, crossfall: -2.0),
            Node(-240, 225, width: 13.0, crossfall: -2.5),
            Node(-410, 105, width: 12.5, crossfall: -1.5),
            Node(-330, -35, width: 12.5, crossfall: 1.5),
            Node(-430, -150, width: 13.5, crossfall: -2.0),
            Node(-310, -210, width: 14.0)
        ]
    };

    public static TrackDraft CreateApexHairpinSprint() => new()
    {
        Id = ApexHairpinId,
        Name = "Apex Hairpin Sprint",
        Description = "Long acceleration straight feeding a classic late-apex hairpin and rapid direction changes.",
        AuthoringDirection = TravelDirection.Counterclockwise,
        DrivingDirection = TravelDirection.Counterclockwise,
        DefaultRoadWidthMeters = 12.0,
        BankingMode = BankingMode.Physical,
        Nodes =
        [
            Node(-40, -150, width: 13.0),
            Node(250, -150, width: 13.0),
            Node(375, -75, width: 12.5, crossfall: -2.0),
            Node(345, 35, width: 12.5, crossfall: -2.5),
            Node(120, 25, width: 12.0, crossfall: 1.5),
            Node(40, 145, width: 12.0, crossfall: -1.5),
            Node(-170, 185, width: 12.0, crossfall: -2.0),
            Node(-360, 110, width: 12.0, crossfall: -1.5),
            Node(-395, -55, width: 12.5, crossfall: -2.0),
            Node(-320, -150, width: 13.0)
        ]
    };

    public static TrackDraft CreateChicaneTechnicalPark() => new()
    {
        Id = ChicaneParkId,
        Name = "Chicane Technical Park",
        Description = "Rhythmic S-bends, double-apex sweeper, and compact braking zones built to test racing-line compromises.",
        AuthoringDirection = TravelDirection.Counterclockwise,
        DrivingDirection = TravelDirection.Clockwise,
        DefaultRoadWidthMeters = 11.5,
        BankingMode = BankingMode.Physical,
        Nodes =
        [
            Node(-75, -185, width: 12.0),
            Node(145, -185, width: 12.0),
            Node(325, -105, width: 11.5, crossfall: -2.0),
            Node(295, 55, width: 11.5, crossfall: -2.0),
            Node(165, 130, width: 11.5, crossfall: -1.5),
            Node(65, 45, width: 11.5, crossfall: 1.5),
            Node(-45, 140, width: 11.5, crossfall: -1.5),
            Node(-185, 195, width: 11.5, crossfall: -2.5),
            Node(-345, 105, width: 11.5, crossfall: -2.0),
            Node(-290, -25, width: 11.5, crossfall: 1.5),
            Node(-360, -125, width: 12.0, crossfall: -1.5),
            Node(-275, -185, width: 12.0)
        ]
    };

    public static TrackDraft CreateBankedSpeedway() => new()
    {
        Id = BankedSpeedwayId,
        Name = "High-Banked Speedway",
        Description = "Symmetric high-speed oval with 12° physical banking on both turns for validating signed camber and periodic seam continuity.",
        AuthoringDirection = TravelDirection.Counterclockwise,
        DrivingDirection = TravelDirection.Counterclockwise,
        DefaultRoadWidthMeters = 15.0,
        BankingMode = BankingMode.Physical,
        Nodes =
        [
            Node(0, -135, width: 15.0, crossfall: 0.0),
            Node(210, -135, width: 15.0, crossfall: 0.0),
            Node(365, -75, width: 15.0, crossfall: -12.0),
            Node(365, 75, width: 15.0, crossfall: -12.0),
            Node(210, 135, width: 15.0, crossfall: 0.0),
            Node(-210, 135, width: 15.0, crossfall: 0.0),
            Node(-365, 75, width: 15.0, crossfall: -12.0),
            Node(-365, -75, width: 15.0, crossfall: -12.0),
            Node(-210, -135, width: 15.0, crossfall: 0.0)
        ]
    };

    public static TrackDraft CreateKartTechnicalArena() => new()
    {
        Id = KartArenaId,
        Name = "Kart Technical Arena",
        Description = "CIK-FIA scale 1.3 km competition kart circuit with tight hairpins, rhythmic switchbacks, and narrow 8.5 m corridors.",
        AuthoringDirection = TravelDirection.Counterclockwise,
        DrivingDirection = TravelDirection.Clockwise,
        DefaultRoadWidthMeters = 8.5,
        BankingMode = BankingMode.Physical,
        Nodes =
        [
            Node(0, -110, width: 9.0),
            Node(135, -110, width: 9.0),
            Node(210, -55, width: 8.5, crossfall: -1.5),
            Node(185, 55, width: 8.5, crossfall: -2.0),
            Node(80, 95, width: 8.5, crossfall: -1.5),
            Node(35, 15, width: 8.5, crossfall: 1.5),
            Node(-55, 85, width: 8.5, crossfall: -1.5),
            Node(-170, 95, width: 8.5, crossfall: -2.0),
            Node(-215, 10, width: 8.5, crossfall: -1.5),
            Node(-145, -110, width: 9.0)
        ]
    };

    private static TrackControlNode Node(double x, double y, double? width = null, double crossfall = 0.0) => new()
    {
        Id = Guid.NewGuid(),
        PositionMeters = new Vec2(x, y),
        RoadWidthMeters = width,
        CrossfallDegrees = crossfall,
        SymmetricHandles = true
    };
}
