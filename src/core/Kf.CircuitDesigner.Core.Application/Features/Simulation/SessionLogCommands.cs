using System.Globalization;
using System.Text;
using System.Text.Json;
using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Shared;
using Kf.CircuitDesigner.Core.Shared.Units;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Simulation;

public sealed class SaveSessionLog
{
    public sealed record Command(SessionLogRecord Record) : IRequest<Result<Guid>>;

    public sealed class Handler(ISessionLogStore store) : IRequestHandler<Command, Result<Guid>>
    {
        public async Task<Result<Guid>> Handle(Command request, CancellationToken cancellationToken)
        {
            if (request.Record.Laps.Count == 0 && request.Record.BrakingZones.Count == 0)
                return Result<Guid>.Failure("empty_session", "Complete at least one braking zone or lap before saving a session log.");

            await store.SaveAsync(request.Record, cancellationToken);
            return Result<Guid>.Success(request.Record.Id);
        }
    }
}

public sealed class ListSessionLogs
{
    public sealed record Query(Guid? TrackDraftId = null, int Limit = 25) : IRequest<IReadOnlyList<SessionLogRecord>>;

    public sealed class Handler(ISessionLogStore store) : IRequestHandler<Query, IReadOnlyList<SessionLogRecord>>
    {
        public Task<IReadOnlyList<SessionLogRecord>> Handle(Query request, CancellationToken cancellationToken) =>
            store.ListAsync(request.TrackDraftId, request.Limit, cancellationToken);
    }
}

public sealed class DeleteSessionLog
{
    public sealed record Command(Guid Id) : IRequest<Result<bool>>;

    public sealed class Handler(ISessionLogStore store) : IRequestHandler<Command, Result<bool>>
    {
        public async Task<Result<bool>> Handle(Command request, CancellationToken cancellationToken)
        {
            await store.DeleteAsync(request.Id, cancellationToken);
            return Result<bool>.Success(true);
        }
    }
}

/// <summary>
/// Exports a recorded session telemetry &amp; braking log to clean JSON or CSV files on disk for inspection.
/// </summary>
public sealed class ExportSessionLog
{
    public sealed record Command(
        SessionLogRecord Record,
        string Format = "json",
        string? OutputDirectory = null) : IRequest<Result<string>>;

    private static readonly JsonSerializerOptions PrettyJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public sealed class Handler : IRequestHandler<Command, Result<string>>
    {
        public async Task<Result<string>> Handle(Command request, CancellationToken cancellationToken)
        {
            var rec = request.Record;
            var dir = string.IsNullOrWhiteSpace(request.OutputDirectory)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Kf.CircuitDesigner",
                    "session-logs")
                : request.OutputDirectory;

            Directory.CreateDirectory(dir);

            var safeTrack = SanitizeFileName(rec.TrackName);
            var safeCar = SanitizeFileName(rec.VehicleName);
            var stamp = rec.StartedAtUtc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var isCsv = string.Equals(request.Format, "csv", StringComparison.OrdinalIgnoreCase);
            var ext = isCsv ? "csv" : "json";
            var path = Path.Combine(dir, $"{safeTrack}_{safeCar}_{rec.ProgramMode}_{stamp}.{ext}");

            var content = isCsv ? BuildCsv(rec) : JsonSerializer.Serialize(rec, PrettyJson);
            await File.WriteAllTextAsync(path, content, Encoding.UTF8, cancellationToken);
            return Result<string>.Success(path);
        }

        private static string BuildCsv(SessionLogRecord rec)
        {
            var sb = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;

            sb.AppendLine("# Kf.CircuitDesigner Session Telemetry & Braking Log");
            sb.AppendLine($"# Track,{Escape(rec.TrackName)},GeometryHash,{rec.GeometryHash}");
            sb.AppendLine($"# Vehicle,{Escape(rec.VehicleName)},Program,{rec.ProgramMode},Strategy,{rec.Strategy},StartedUtc,{rec.StartedAtUtc:O}");
            sb.AppendLine($"# BestLapSec,{rec.BestLapSeconds.ToString("F4", inv)},AvgLapSec,{rec.AverageLapSeconds.ToString("F4", inv)},PeakSpeedKmh,{UnitConversions.MpsToKmh(rec.PeakSpeedMps).ToString("F1", inv)},PeakLatG,{rec.PeakLateralG.ToString("F2", inv)},PeakBrakeG,{rec.PeakBrakingG.ToString("F2", inv)}");
            sb.AppendLine();

            sb.AppendLine("[LAPS]");
            sb.AppendLine("LapNumber,LapTimeSec,S1Sec,S2Sec,S3Sec,PeakSpeedMps,PeakSpeedKmh,PeakLateralG,PeakBrakingG");
            foreach (var lap in rec.Laps)
            {
                var s1 = lap.SectorTimesSeconds.Count > 0 ? lap.SectorTimesSeconds[0] : 0;
                var s2 = lap.SectorTimesSeconds.Count > 1 ? lap.SectorTimesSeconds[1] : 0;
                var s3 = lap.SectorTimesSeconds.Count > 2 ? lap.SectorTimesSeconds[2] : 0;
                sb.AppendLine(string.Format(
                    inv,
                    "{0},{1:F4},{2:F4},{3:F4},{4:F4},{5:F2},{6:F1},{7:F2},{8:F2}",
                    lap.LapNumber,
                    lap.LapTimeSeconds,
                    s1,
                    s2,
                    s3,
                    lap.PeakSpeedMps,
                    UnitConversions.MpsToKmh(lap.PeakSpeedMps),
                    lap.PeakLateralG,
                    lap.PeakBrakingG));
            }

            sb.AppendLine();
            sb.AppendLine("[BRAKING_ZONES]");
            sb.AppendLine("CornerTag,StartSMeters,EntrySpeedKmh,ApexSpeedKmh,ExitSpeedKmh,PeakBrakingG,BrakingDistanceMeters,TrailBrakeSeconds");
            foreach (var z in rec.BrakingZones)
            {
                sb.AppendLine(string.Format(
                    inv,
                    "{0},{1:F1},{2:F1},{3:F1},{4:F1},{5:F2},{6:F1},{7:F3}",
                    Escape(z.CornerTag),
                    z.StartSMeters,
                    UnitConversions.MpsToKmh(z.EntrySpeedMps),
                    UnitConversions.MpsToKmh(z.ApexSpeedMps),
                    UnitConversions.MpsToKmh(z.ExitSpeedMps),
                    z.PeakBrakingG,
                    z.BrakingDistanceMeters,
                    z.TrailBrakeSeconds));
            }

            return sb.ToString();
        }

        private static string SanitizeFileName(string name)
        {
            var clean = new string(name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray()).Trim('_');
            return string.IsNullOrWhiteSpace(clean) ? "circuit" : clean.ToLowerInvariant();
        }

        private static string Escape(string s) => s.Contains(',') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }
}
