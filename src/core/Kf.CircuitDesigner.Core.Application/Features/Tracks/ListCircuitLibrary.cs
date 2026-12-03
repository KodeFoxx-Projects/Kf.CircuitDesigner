using System.Globalization;
using System.Text;
using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using MediatR;

namespace Kf.CircuitDesigner.Core.Application.Features.Tracks;

/// <summary>
/// Returns all available circuits (persisted SQLite user projects + built-in starter circuits)
/// with real compiled geometry metadata and SVG silhouettes computed from CompiledTrack.
/// </summary>
public sealed class ListCircuitLibrary
{
    public sealed record Query(TrackDraft? UnsavedActiveDraft = null) : IRequest<IReadOnlyList<CircuitCardViewModel>>;

    public sealed record CircuitCardViewModel(
        Guid Id,
        string Name,
        string Category,
        string Tag,
        bool IsSavedInDatabase,
        bool IsEdited,
        bool HasUnsavedEdits,
        int Revision,
        double LengthMeters,
        int EstimatedCornerCount,
        TravelDirection DrivingDirection,
        string AccentHex,
        string SvgPathData,
        string PitLaneSvgPathData,
        double StartX1,
        double StartY1,
        double StartX2,
        double StartY2);

    public sealed class Handler(ITrackProjectStore store, ITrackCompiler compiler)
        : IRequestHandler<Query, IReadOnlyList<CircuitCardViewModel>>
    {
        public async Task<IReadOnlyList<CircuitCardViewModel>> Handle(Query request, CancellationToken cancellationToken)
        {
            var savedSummaries = await store.ListAsync(cancellationToken);
            var savedById = new Dictionary<Guid, TrackDraft>();

            foreach (var summary in savedSummaries)
            {
                var draft = await store.GetByIdAsync(summary.Id, cancellationToken);
                if (draft is not null)
                {
                    savedById[draft.Id] = draft;
                }
            }

            var unsaved = request.UnsavedActiveDraft;
            var results = new List<CircuitCardViewModel>();
            var starters = StarterCircuitFactory.CreateAll();
            var starterIds = starters.Select(s => s.Id).ToHashSet();

            // 0. Brand-new unsaved custom circuit (not yet in SQLite and not a starter)
            if (unsaved is not null && !starterIds.Contains(unsaved.Id) && !savedById.ContainsKey(unsaved.Id))
            {
                results.Add(BuildCard(
                    unsaved,
                    compiler,
                    isSaved: false,
                    isEdited: true,
                    hasUnsavedEdits: true,
                    category: "Saved",
                    tag: "NEW · UNSAVED",
                    accent: "#F59E0B"));
            }

            // 1. User-created SQLite circuits (not overriding a starter)
            foreach (var saved in savedById.Values.Where(d => !starterIds.Contains(d.Id)))
            {
                var isDirtyMatch = unsaved is not null && unsaved.Id == saved.Id;
                var activeDraft = isDirtyMatch ? unsaved! : saved;
                var tag = isDirtyMatch ? $"EDITED · UNSAVED" : $"SAVED · REV {saved.Revision}";
                results.Add(BuildCard(
                    activeDraft,
                    compiler,
                    isSaved: true,
                    isEdited: true,
                    hasUnsavedEdits: isDirtyMatch,
                    category: "Saved",
                    tag: tag,
                    accent: "#E10600"));
            }

            // 2. Starter circuits (showing live unsaved edits > SQLite customized version > stock starter)
            for (var i = 0; i < starters.Count; i++)
            {
                var starter = starters[i];
                var isSavedCustom = savedById.TryGetValue(starter.Id, out var savedDraft);
                var isDirtyMatch = unsaved is not null && unsaved.Id == starter.Id;
                var activeDraft = isDirtyMatch ? unsaved! : (savedDraft ?? starter);
                var isEdited = isSavedCustom || isDirtyMatch;

                var (category, accent) = i switch
                {
                    0 => ("GP", "#E10600"),
                    1 => ("Technical", "#00A19B"),
                    2 => ("Technical", "#FF8000"),
                    3 => ("Oval", "#2563EB"),
                    _ => ("Technical", "#E85D04")
                };

                var tag = isDirtyMatch
                    ? "EDITED · UNSAVED"
                    : isSavedCustom
                        ? $"CUSTOMIZED · REV {activeDraft.Revision}"
                        : $"STARTER 0{i + 1}";

                results.Add(BuildCard(
                    activeDraft,
                    compiler,
                    isSaved: isSavedCustom,
                    isEdited: isEdited,
                    hasUnsavedEdits: isDirtyMatch,
                    category: category,
                    tag: tag,
                    accent: accent));
            }

            return results;
        }

        private static CircuitCardViewModel BuildCard(
            TrackDraft draft,
            ITrackCompiler compiler,
            bool isSaved,
            bool isEdited,
            bool hasUnsavedEdits,
            string category,
            string tag,
            string accent)
        {
            var compiledResult = compiler.Compile(draft);
            var length = compiledResult.IsSuccess ? compiledResult.Value!.LengthMeters : 0;
            var corners = compiledResult.IsSuccess ? compiledResult.Value!.EstimatedCornerCount : 0;
            var (svg, pitSvg, sfX1, sfY1, sfX2, sfY2) = compiledResult.IsSuccess
                ? BuildSvgPreview(compiledResult.Value!)
                : (string.Empty, string.Empty, 0.0, 0.0, 0.0, 0.0);

            return new CircuitCardViewModel(
                Id: draft.Id,
                Name: draft.Name,
                Category: category,
                Tag: tag,
                IsSavedInDatabase: isSaved,
                IsEdited: isEdited,
                HasUnsavedEdits: hasUnsavedEdits,
                Revision: draft.Revision,
                LengthMeters: length,
                EstimatedCornerCount: corners,
                DrivingDirection: draft.DrivingDirection,
                AccentHex: accent,
                SvgPathData: svg,
                PitLaneSvgPathData: pitSvg,
                StartX1: sfX1,
                StartY1: sfY1,
                StartX2: sfX2,
                StartY2: sfY2);
        }

        private static (string MainPath, string PitPath, double SfX1, double SfY1, double SfX2, double SfY2) BuildSvgPreview(CompiledTrack track)
        {
            if (track.Samples.Count < 4) return (string.Empty, string.Empty, 0, 0, 0, 0);

            // Compute tight bounds including pit lane so nothing clips
            var minX = track.BoundsMeters.MinX;
            var minY = track.BoundsMeters.MinY;
            var maxX = track.BoundsMeters.MaxX;
            var maxY = track.BoundsMeters.MaxY;
            if (track.PitLane is not null)
            {
                foreach (var p in track.PitLane.Samples)
                {
                    if (p.PositionMeters.X < minX) minX = p.PositionMeters.X;
                    if (p.PositionMeters.Y < minY) minY = p.PositionMeters.Y;
                    if (p.PositionMeters.X > maxX) maxX = p.PositionMeters.X;
                    if (p.PositionMeters.Y > maxY) maxY = p.PositionMeters.Y;
                }
            }

            var spanX = Math.Max(1.0, maxX - minX);
            var spanY = Math.Max(1.0, maxY - minY);
            const double viewW = 220.0;
            const double viewH = 116.0;
            const double pad = 12.0;
            var scale = Math.Min((viewW - pad * 2) / spanX, (viewH - pad * 2) / spanY);
            var offX = (viewW - spanX * scale) * 0.5;
            var offY = (viewH - spanY * scale) * 0.5;

            double ToSvgX(double wx) => offX + (wx - minX) * scale;
            double ToSvgY(double wy) => viewH - (offY + (wy - minY) * scale);

            // Curvature-aware decimation: preserve tight chicanes & hairpins cleanly while keeping SVG light
            var n = track.Samples.Count;
            var maxStride = Math.Max(1, n / 180);
            var sb = new StringBuilder();
            var lastEmitted = -maxStride;
            for (var i = 0; i < n; i++)
            {
                var sample = track.Samples[i];
                var highCurvature = Math.Abs(sample.CurvatureInvMeters) > 0.015;
                var minGap = highCurvature ? Math.Max(1, maxStride / 3) : maxStride;
                if (i != 0 && (i - lastEmitted) < minGap)
                    continue;

                var sx = ToSvgX(sample.PositionMeters.X);
                var sy = ToSvgY(sample.PositionMeters.Y);
                sb.Append(lastEmitted < 0 ? 'M' : 'L');
                sb.AppendFormat(CultureInfo.InvariantCulture, " {0:F1} {1:F1} ", sx, sy);
                lastEmitted = i;
            }
            sb.Append('Z');

            // Subtle pit-lane silhouette
            var pitSb = new StringBuilder();
            if (track.PitLane is { Samples.Count: >= 3 } pit)
            {
                var pitStride = Math.Max(1, pit.Samples.Count / 36);
                for (var i = 0; i < pit.Samples.Count; i += pitStride)
                {
                    var p = pit.Samples[i].PositionMeters;
                    pitSb.Append(i == 0 ? 'M' : 'L');
                    pitSb.AppendFormat(CultureInfo.InvariantCulture, " {0:F1} {1:F1} ", ToSvgX(p.X), ToSvgY(p.Y));
                }
                var lastP = pit.Samples[^1].PositionMeters;
                pitSb.AppendFormat(CultureInfo.InvariantCulture, "L {0:F1} {1:F1}", ToSvgX(lastP.X), ToSvgY(lastP.Y));
            }

            // Crisp Start/Finish perpendicular tick marker
            var s0 = track.Samples[0];
            var sfCx = ToSvgX(s0.PositionMeters.X);
            var sfCy = ToSvgY(s0.PositionMeters.Y);
            // LeftNormal in world (+Y up) maps to (nx, -ny) in SVG (+Y down)
            var nx = s0.LeftNormal.X;
            var ny = -s0.LeftNormal.Y;
            const double halfTick = 5.5;
            var sfX1 = sfCx + nx * halfTick;
            var sfY1 = sfCy + ny * halfTick;
            var sfX2 = sfCx - nx * halfTick;
            var sfY2 = sfCy - ny * halfTick;

            return (sb.ToString(), pitSb.ToString(), sfX1, sfY1, sfX2, sfY2);
        }
    }
}
