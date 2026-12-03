using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Core.Shared;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Simulation;

/// <summary>
/// Prepares a multi-car Race Mode grid (2–8 cars) spreading distinct DriverProfile archetypes
/// (Late Braker, Corner Carver, Exit Specialist, Tyre Whisperer, Club Racer, Bold Rookie, plus custom SQLite drivers)
/// so each car has authentic strengths in braking, mid-corner speed, or exit traction without constant crashing.
/// </summary>
public sealed class PrepareRaceGrid
{
    public sealed record Command(
        CompiledTrack Track,
        string PresetId,
        int CarCount,
        int TargetLaps,
        bool RollingStart,
        IReadOnlyList<DriverProfile>? CustomDrivers = null) : IRequest<Result<PreparedRaceGrid>>;

    public sealed record PreparedRaceGrid(
        RaceConfiguration Configuration,
        IReadOnlyDictionary<string, VehicleProfile> ProfilesById,
        IReadOnlyDictionary<string, PlannedTrajectory> TrajectoriesByCarId);

    private static readonly (string Primary, string Secondary, DriverStrategy Strategy, double Pace, string BuiltInDriverId)[] GridSlots =
    [
        ("#1E40AF", "#F59E0B", DriverStrategy.Push,     1.000, DriverProfileCatalog.LateBrakerId),
        ("#FF8000", "#111827", DriverStrategy.Push,     0.997, DriverProfileCatalog.CornerCarverId),
        ("#E10600", "#FFFFFF", DriverStrategy.Balanced, 0.994, DriverProfileCatalog.ExitSpecialistId),
        ("#00A19B", "#111827", DriverStrategy.Balanced, 0.992, DriverProfileCatalog.TyreWhispererId),
        ("#FB923C", "#0F172A", DriverStrategy.Balanced, 0.989, DriverProfileCatalog.LateBrakerId),
        ("#38BDF8", "#0F172A", DriverStrategy.Balanced, 0.986, DriverProfileCatalog.CornerCarverId),
        ("#006F62", "#D4F400", DriverStrategy.Balanced, 0.982, DriverProfileCatalog.ClubRacerId),
        ("#DC2626", "#FACC15", DriverStrategy.Safe,     0.978, DriverProfileCatalog.BoldRookieId)
    ];

    public sealed class Handler(IRacingLineSolver solver)
        : IRequestHandler<Command, Result<PreparedRaceGrid>>
    {
        public Task<Result<PreparedRaceGrid>> Handle(Command request, CancellationToken cancellationToken)
        {
            var count = Math.Clamp(request.CarCount, 2, 8);
            var laps = Math.Clamp(request.TargetLaps, 1, 50);

            var profilesById = VehicleProfileCatalog.All.ToDictionary(v => v.Profile.Id, v => v.Profile, StringComparer.OrdinalIgnoreCase);
            var customList = request.CustomDrivers?.Where(d => !d.IsBuiltIn).ToList() ?? [];
            var cars = new List<RaceCarEntry>(count);

            for (var i = 0; i < count; i++)
            {
                var slot = GridSlots[i % GridSlots.Length];
                var profileId = request.PresetId switch
                {
                    "gt3" => "gt3-endurance",
                    "touring" => "touring-tcr",
                    "kart" => "kart-kz2",
                    "mixed" => (i % 4) switch
                    {
                        0 => "openwheel-formula",
                        1 => "gt3-endurance",
                        2 => "touring-tcr",
                        _ => "gt3-endurance"
                    },
                    _ => "openwheel-formula"
                };

                // Feature user-created custom drivers right on the grid alongside diverse built-in archetypes!
                DriverProfile driver;
                if (i < customList.Count)
                {
                    driver = customList[i].Normalized();
                }
                else
                {
                    driver = DriverProfileCatalog.Resolve(slot.BuiltInDriverId);
                    if (i >= 4)
                    {
                        // Give second-half slots distinct codes so all 8 badges are unique on the timing tower
                        var altCodes = new[] { ("PIA", "O. Pace"), ("RUS", "G. Apex"), ("ALO", "F. Flow"), ("SAI", "C. Drive") };
                        var alt = altCodes[(i - 4) % altCodes.Length];
                        driver = driver with { Code = alt.Item1, Name = alt.Item2 };
                    }
                }

                cars.Add(new RaceCarEntry(
                    CarId: $"race-car-{i + 1}",
                    Code: driver.Code,
                    DisplayName: driver.Name,
                    VehicleProfileId: profileId,
                    PrimaryHex: slot.Primary,
                    SecondaryHex: slot.Secondary,
                    Strategy: slot.Strategy,
                    PaceFactor: slot.Pace,
                    GridSlot: i + 1,
                    Driver: driver));
            }

            // Solve optimal racing lines once per unique (VehicleProfileId, Strategy) pair
            var cache = new Dictionary<(string ProfileId, DriverStrategy Strategy), PlannedTrajectory>();
            var trajectoriesByCarId = new Dictionary<string, PlannedTrajectory>();

            foreach (var car in cars)
            {
                var key = (car.VehicleProfileId, car.Strategy);
                if (!cache.TryGetValue(key, out var traj))
                {
                    var solved = solver.Solve(request.Track, profilesById[car.VehicleProfileId], RacingLineObjective.MinimumTime, car.Strategy);
                    if (solved.IsFailure)
                        return Task.FromResult(Result<PreparedRaceGrid>.Failure(solved.ErrorCode ?? "race_solve_failed", solved.ErrorMessage ?? "Failed to solve racing line for race grid."));
                    traj = solved.Value!;
                    cache[key] = traj;
                }
                trajectoriesByCarId[car.CarId] = traj;
            }

            var config = new RaceConfiguration(laps, request.RollingStart, cars);
            return Task.FromResult(Result<PreparedRaceGrid>.Success(new PreparedRaceGrid(config, profilesById, trajectoriesByCarId)));
        }
    }
}
