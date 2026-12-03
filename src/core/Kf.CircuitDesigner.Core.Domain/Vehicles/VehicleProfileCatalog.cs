namespace Kf.CircuitDesigner.Core.Domain.Vehicles;

/// <summary>
/// Built-in calibrated motorsport vehicle classes (SI units) driving both the Garage UI and physics/solver engines.
/// </summary>
public static class VehicleProfileCatalog
{
    public static IReadOnlyList<VehicleProfileDescriptor> All { get; } =
    [
        new(
            Profile: new VehicleProfile
            {
                Id = "openwheel-formula",
                Name = "Apex Formula",
                AssetId = "starter.car-openwheel",
                MassKg = 798,
                WheelbaseMeters = 3.60,
                FrontAxleDistanceMeters = 1.65,
                RearAxleDistanceMeters = 1.95,
                CgHeightMeters = 0.28,
                YawInertiaKgM2 = 1250,
                BodyWidthMeters = 2.00,
                BodyLengthMeters = 5.10,
                PeakDryMu = 1.75,
                DragAreaCdA = 1.05,
                DownforceAreaClA = 3.80,
                MaxEnginePowerWatts = 720_000,
                MaxDriveForceNewtons = 16_500,
                MaxBrakeForceNewtons = 34_000,
                BrakeBiasFront = 0.57,
                IdleRpm = 4200,
                RedlineRpm = 13_500,
                GearRatios = [3.10, 2.35, 1.85, 1.50, 1.25, 1.06, 0.92, 0.81],
                FinalDriveRatio = 3.60,
                WheelRadiusMeters = 0.36
            },
            CategoryLabel: "OPEN-WHEEL",
            RaceNumber: "01",
            ColorStartHex: "#C8102E",
            ColorEndHex: "#5A0614",
            SpriteRelativePath: "assets/packs/starter-v1/png/car-openwheel.png"),

        new(
            Profile: new VehicleProfile
            {
                Id = "gt3-endurance",
                Name = "Valkyrie GT3",
                AssetId = "starter.car-gt",
                MassKg = 1285,
                WheelbaseMeters = 2.75,
                FrontAxleDistanceMeters = 1.32,
                RearAxleDistanceMeters = 1.43,
                CgHeightMeters = 0.42,
                YawInertiaKgM2 = 2150,
                BodyWidthMeters = 1.95,
                BodyLengthMeters = 4.65,
                PeakDryMu = 1.45,
                DragAreaCdA = 0.82,
                DownforceAreaClA = 1.45,
                MaxEnginePowerWatts = 425_000,
                MaxDriveForceNewtons = 12_800,
                MaxBrakeForceNewtons = 24_500,
                BrakeBiasFront = 0.60,
                IdleRpm = 1200,
                RedlineRpm = 8400,
                GearRatios = [3.05, 2.25, 1.72, 1.36, 1.12, 0.94],
                FinalDriveRatio = 3.45,
                WheelRadiusMeters = 0.34
            },
            CategoryLabel: "GT ENDURANCE",
            RaceNumber: "27",
            ColorStartHex: "#155EEF",
            ColorEndHex: "#092766",
            SpriteRelativePath: "assets/packs/starter-v1/png/car-gt.png"),

        new(
            Profile: new VehicleProfile
            {
                Id = "touring-tcr",
                Name = "Corsa TCR",
                AssetId = "starter.car-touring",
                MassKg = 1265,
                WheelbaseMeters = 2.66,
                FrontAxleDistanceMeters = 1.12,
                RearAxleDistanceMeters = 1.54,
                CgHeightMeters = 0.48,
                YawInertiaKgM2 = 2050,
                BodyWidthMeters = 1.80,
                BodyLengthMeters = 4.45,
                PeakDryMu = 1.28,
                DragAreaCdA = 0.78,
                DownforceAreaClA = 0.65,
                MaxEnginePowerWatts = 260_000,
                MaxDriveForceNewtons = 9_600,
                MaxBrakeForceNewtons = 19_000,
                BrakeBiasFront = 0.64,
                IdleRpm = 1000,
                RedlineRpm = 7200,
                GearRatios = [3.25, 2.30, 1.72, 1.35, 1.09, 0.90],
                FinalDriveRatio = 3.70,
                WheelRadiusMeters = 0.32
            },
            CategoryLabel: "TOURING CUP",
            RaceNumber: "14",
            ColorStartHex: "#00875A",
            ColorEndHex: "#053B2B",
            SpriteRelativePath: "assets/packs/starter-v1/png/car-touring.png"),

        new(
            Profile: new VehicleProfile
            {
                Id = "kart-kz2",
                Name = "KZ2 Shifter",
                AssetId = "starter.car-kart",
                MassKg = 175,
                WheelbaseMeters = 1.05,
                FrontAxleDistanceMeters = 0.56,
                RearAxleDistanceMeters = 0.49,
                CgHeightMeters = 0.22,
                YawInertiaKgM2 = 42,
                BodyWidthMeters = 1.48,
                BodyLengthMeters = 2.15,
                PeakDryMu = 1.50,
                DragAreaCdA = 0.48,
                DownforceAreaClA = 0.05,
                MaxEnginePowerWatts = 36_000,
                MaxDriveForceNewtons = 2_450,
                MaxBrakeForceNewtons = 3_600,
                BrakeBiasFront = 0.58,
                IdleRpm = 3500,
                RedlineRpm = 14_500,
                GearRatios = [2.60, 1.95, 1.55, 1.28, 1.10, 0.96],
                FinalDriveRatio = 4.20,
                WheelRadiusMeters = 0.14
            },
            CategoryLabel: "COMPETITION KART",
            RaceNumber: "55",
            ColorStartHex: "#E85D04",
            ColorEndHex: "#662400",
            SpriteRelativePath: "assets/packs/starter-v1/png/car-kart.png")
    ];
}

public sealed record VehicleProfileDescriptor(
    VehicleProfile Profile,
    string CategoryLabel,
    string RaceNumber,
    string ColorStartHex,
    string ColorEndHex,
    string SpriteRelativePath);
