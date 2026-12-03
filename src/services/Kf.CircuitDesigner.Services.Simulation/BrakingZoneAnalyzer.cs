using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Units;

namespace Kf.CircuitDesigner.Services.Simulation;

/// <summary>
/// Extracts factual per-corner braking-zone telemetry (entry/apex/exit speeds, peak braking g,
/// braking distance, and trail-braking duration) strictly from recorded 120 Hz TelemetryPoint samples.
/// Cleanly merges braking zones crossing the Start/Finish (s = 0 / L) seam and scans past the apex
/// until throttle re-application so double-apex chicanes report true corner exit speeds.
/// </summary>
public static class BrakingZoneAnalyzer
{
    private sealed record RawZone(
        int StartIdx,
        int EndIdx,
        double StartS,
        double EndS,
        double EntrySpeedMps,
        double ApexSpeedMps,
        double ApexS,
        double ExitSpeedMps,
        double PeakBrakingG,
        double DistanceMeters,
        double TrailBrakeSeconds);

    public static IReadOnlyList<RecordedBrakingZone> Analyze(CompiledTrack track, IReadOnlyList<TelemetryPoint> samples)
    {
        if (samples.Count < 8)
            return [];

        var totalL = Math.Max(1.0, track.LengthMeters);
        var g0 = UnitConversions.StandardGravityMps2;
        var rawZones = new List<RawZone>();

        var inZone = false;
        var startIdx = 0;
        var peakBrakeG = 0.0;
        var minSpeed = double.MaxValue;
        var minSpeedIdx = 0;
        var trailBrakeSec = 0.0;

        for (var i = 0; i < samples.Count; i++)
        {
            var p = samples[i];
            var isBraking = p.Brake >= 0.20 || p.AxMps2 <= -2.2;

            if (isBraking && !inZone)
            {
                inZone = true;
                startIdx = i;
                peakBrakeG = Math.Max(0.0, -p.AxMps2 / g0);
                minSpeed = p.SpeedMps;
                minSpeedIdx = i;
                trailBrakeSec = 0.0;
            }
            else if (inZone)
            {
                var brkG = Math.Max(0.0, -p.AxMps2 / g0);
                if (brkG > peakBrakeG) peakBrakeG = brkG;
                if (p.SpeedMps < minSpeed)
                {
                    minSpeed = p.SpeedMps;
                    minSpeedIdx = i;
                }

                if (i > 0)
                {
                    var dt = Math.Max(0.0, p.LapTimeSec - samples[i - 1].LapTimeSec);
                    if (p.Brake >= 0.08 && Math.Abs(p.AyMps2) / g0 >= 0.65)
                        trailBrakeSec += dt;
                }

                if (!isBraking || i == samples.Count - 1)
                {
                    var endIdx = isBraking ? i : Math.Max(startIdx, i - 1);
                    var entryV = samples[startIdx].SpeedMps;
                    var dist = ForwardDist(samples[startIdx].SMeters, samples[endIdx].SMeters, totalL);

                    // Scan past brake release to capture true minimum apex speed & corner exit speed once throttle reapplies
                    var scanLimit = Math.Min(samples.Count - 1, endIdx + 18);
                    for (var k = endIdx; k <= scanLimit; k++)
                    {
                        if (samples[k].SpeedMps < minSpeed)
                        {
                            minSpeed = samples[k].SpeedMps;
                            minSpeedIdx = k;
                        }
                        if (k > endIdx + 2 && samples[k].Throttle >= 0.72 && samples[k].SpeedMps > minSpeed + 3.0)
                            break;
                    }

                    var exitIdx = Math.Min(samples.Count - 1, minSpeedIdx + 8);
                    for (var k = minSpeedIdx + 1; k <= Math.Min(samples.Count - 1, minSpeedIdx + 16); k++)
                    {
                        exitIdx = k;
                        if (samples[k].Throttle >= 0.72 && samples[k].SpeedMps > minSpeed + 5.0)
                            break;
                    }

                    var exitV = Math.Max(minSpeed, samples[exitIdx].SpeedMps);
                    rawZones.Add(new RawZone(
                        startIdx,
                        endIdx,
                        samples[startIdx].SMeters,
                        samples[endIdx].SMeters,
                        entryV,
                        minSpeed,
                        samples[minSpeedIdx].SMeters,
                        exitV,
                        peakBrakeG,
                        dist,
                        trailBrakeSec));

                    inZone = false;
                }
            }
        }

        // Merge wrap-around braking zone that started right before Start/Finish (s ~ L) and continued past s = 0
        if (rawZones.Count >= 2)
        {
            var first = rawZones[0];
            var last = rawZones[^1];
            var gapAcrossSeam = (totalL - last.EndS) + first.StartS;
            if (gapAcrossSeam <= 35.0)
            {
                var mergedApexV = Math.Min(last.ApexSpeedMps, first.ApexSpeedMps);
                var mergedApexS = first.ApexSpeedMps <= last.ApexSpeedMps ? first.ApexS : last.ApexS;
                var merged = new RawZone(
                    StartIdx: last.StartIdx,
                    EndIdx: first.EndIdx,
                    StartS: last.StartS,
                    EndS: first.EndS,
                    EntrySpeedMps: Math.Max(last.EntrySpeedMps, first.EntrySpeedMps),
                    ApexSpeedMps: mergedApexV,
                    ApexS: mergedApexS,
                    ExitSpeedMps: Math.Max(mergedApexV, first.ExitSpeedMps),
                    PeakBrakingG: Math.Max(last.PeakBrakingG, first.PeakBrakingG),
                    DistanceMeters: last.DistanceMeters + first.DistanceMeters + Math.Max(0.0, gapAcrossSeam),
                    TrailBrakeSeconds: last.TrailBrakeSeconds + first.TrailBrakeSeconds);

                rawZones.RemoveAt(rawZones.Count - 1);
                rawZones[0] = merged;
            }
        }

        var zones = new List<RecordedBrakingZone>(rawZones.Count);
        foreach (var rz in rawZones)
        {
            if (rz.EntrySpeedMps - rz.ApexSpeedMps < 6.0 || rz.DistanceMeters < 10.0 || rz.PeakBrakingG < 0.45)
                continue;

            var tag = MatchCornerTag(track, rz.ApexS, zones.Count + 1);
            zones.Add(new RecordedBrakingZone(
                CornerTag: tag,
                StartSMeters: rz.StartS,
                EntrySpeedMps: rz.EntrySpeedMps,
                ApexSpeedMps: rz.ApexSpeedMps,
                ExitSpeedMps: rz.ExitSpeedMps,
                PeakBrakingG: rz.PeakBrakingG,
                BrakingDistanceMeters: rz.DistanceMeters,
                TrailBrakeSeconds: rz.TrailBrakeSeconds));
        }

        return zones;
    }

    private static string MatchCornerTag(CompiledTrack track, double sMeters, int fallbackIndex)
    {
        if (track.CornerLabels.Count == 0)
            return $"T{fallbackIndex}";

        var totalL = Math.Max(1.0, track.LengthMeters);
        var best = track.CornerLabels[0];
        var bestDist = double.MaxValue;

        for (var i = 0; i < track.CornerLabels.Count; i++)
        {
            var c = track.CornerLabels[i];
            var d = Math.Abs(c.ActiveSMeters - sMeters);
            d = Math.Min(d, totalL - d);
            if (d < bestDist)
            {
                bestDist = d;
                best = c;
            }
        }

        return bestDist <= 95.0 ? $"T{best.ActiveNumber} · {best.Name}" : $"T{fallbackIndex}";
    }

    private static double ForwardDist(double startS, double endS, double totalL)
    {
        var d = endS - startS;
        if (d < 0) d += totalL;
        return d;
    }
}
