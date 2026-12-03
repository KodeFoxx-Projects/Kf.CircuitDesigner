using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Domain.Tracks;

namespace Kf.CircuitDesigner.Services.Simulation;

public readonly record struct LapCornerVariation(
    double LateralAimMeters,
    double BrakingShiftMeters,
    double CornerSpeedScale);

/// <summary>
/// Deterministic, smooth per-lap/per-corner human variability &amp; honest stint tyre condition model.
/// - Predictable drivers (Variability == 0) produce exact zero jitter for clean A/B circuit benchmarking.
/// - Human drivers sample low-frequency corner offsets once per corner per lap and cosine-blend smoothly (zero twitch).
/// - Tyre condition stays strictly inside [0.88, 1.00] — never inflating physical tyre friction mu.
/// </summary>
public static class DriverTraitEvaluator
{
    public static LapCornerVariation EvaluateCornerVariation(
        DriverProfile driver,
        CompiledTrack track,
        double sMeters,
        int lapNumber,
        int carSlot,
        int sessionSeed)
    {
        if (driver.Variability <= 1e-4)
            return new LapCornerVariation(0.0, 0.0, 1.0);

        var totalL = Math.Max(60.0, track.LengthMeters);
        var bucketCount = Math.Max(4, track.CornerLabels.Count > 0 ? track.CornerLabels.Count : (int)Math.Round(totalL / 180.0));
        var bucketLen = totalL / bucketCount;

        var wrappedS = ((sMeters % totalL) + totalL) % totalL;
        var pos = wrappedS / bucketLen;
        var idx0 = ((int)Math.Floor(pos)) % bucketCount;
        var idx1 = (idx0 + 1) % bucketCount;
        var frac = pos - Math.Floor(pos);
        // Smooth C¹ cosine blend between adjacent corner buckets so steering & braking never twitch!
        var blend = 0.5 - 0.5 * Math.Cos(frac * Math.PI);

        var v0 = SampleBucket(sessionSeed, carSlot, lapNumber, idx0, driver.Variability);
        var v1 = SampleBucket(sessionSeed, carSlot, lapNumber, idx1, driver.Variability);

        var latAim = v0.LateralAimMeters + (v1.LateralAimMeters - v0.LateralAimMeters) * blend;
        var brkShift = v0.BrakingShiftMeters + (v1.BrakingShiftMeters - v0.BrakingShiftMeters) * blend;
        var spdScale = v0.CornerSpeedScale + (v1.CornerSpeedScale - v0.CornerSpeedScale) * blend;

        return new LapCornerVariation(latAim, brkShift, spdScale);
    }

    /// <summary>
    /// Computes honest physical tyre grip condition in [0.88, 1.00] across Recon / Long Run / Quali Push / Race stints.
    /// Never exceeds 1.00!
    /// </summary>
    public static double ComputeTyreCondition(
        DriverProfile driver,
        HotlapProgramMode programMode,
        bool isRaceMode,
        int completedLaps)
    {
        // Benchmark predictable driver stays at clean constant 1.00 for reproducible A/B testing
        if (!isRaceMode && driver.Variability <= 1e-4 && programMode == HotlapProgramMode.QualifyingPush)
            return 1.00;

        var wearRateFactor = 1.28 - driver.TyreManagement; // 0.28 for Tyre Whisperer, 0.40 for Rookie

        if (isRaceMode)
        {
            if (completedLaps == 0) return 0.965; // Warmup opening lap
            var wear = Math.Max(0, completedLaps - 1) * 0.0085 * wearRateFactor;
            return Math.Clamp(1.00 - wear, 0.89, 1.00);
        }

        return programMode switch
        {
            // Sighting lap starts cool & cautious, warms cleanly on lap 2+
            HotlapProgramMode.Reconnaissance => completedLaps == 0 ? 0.945 : 0.985,
            // Long Run: Lap 1 warmup (95.5%), Lap 2-3 peak window (100%), then realistic stint wear
            HotlapProgramMode.LongRun => completedLaps switch
            {
                0 => 0.955,
                1 or 2 => 1.000,
                _ => Math.Clamp(1.000 - (completedLaps - 2) * 0.011 * wearRateFactor, 0.88, 1.00)
            },
            // Qualifying Push: warm tyres peak on laps 1-3, light thermal drop after
            _ => completedLaps <= 2
                ? 1.000
                : Math.Clamp(1.000 - (completedLaps - 2) * 0.007 * wearRateFactor, 0.92, 1.00)
        };
    }

    private static LapCornerVariation SampleBucket(int seed, int carSlot, int lap, int bucket, double variability)
    {
        var rLat = HashToSignedUnit(seed, carSlot, lap, bucket, 11);
        var rBrk = HashToSignedUnit(seed, carSlot, lap, bucket, 29);
        var rSpd = HashToSignedUnit(seed, carSlot, lap, bucket, 47);

        // Smooth bounded lateral aim (+/- 0.36 m max at high variability)
        var lat = rLat * 0.36 * variability;
        // Asymmetric safe braking shift: slightly more likely early (+4.5 m) than dangerously late (-2.2 m)
        var brk = rBrk >= 0 ? rBrk * 4.5 * variability : rBrk * 2.2 * variability;
        // Subtle corner pace rhythm (+/- 2.2% max, never exceeding +0.8%)
        var spd = 1.0 + (rSpd >= 0 ? rSpd * 0.008 : rSpd * 0.028) * variability;

        return new LapCornerVariation(lat, brk, spd);
    }

    private static double HashToSignedUnit(int a, int b, int c, int d, int salt)
    {
        unchecked
        {
            uint h = 2166136261u;
            h = (h ^ (uint)a) * 16777619u;
            h = (h ^ (uint)b) * 16777619u;
            h = (h ^ (uint)c) * 16777619u;
            h = (h ^ (uint)d) * 16777619u;
            h = (h ^ (uint)salt) * 16777619u;
            h ^= h >> 13;
            h *= 1274126177u;
            h ^= h >> 16;
            return (h / (double)uint.MaxValue) * 2.0 - 1.0;
        }
    }
}
