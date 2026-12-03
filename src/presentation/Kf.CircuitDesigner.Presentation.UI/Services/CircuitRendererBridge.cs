using Kf.CircuitDesigner.Core.Application.Features.Assets;
using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Units;
using Microsoft.JSInterop;

namespace Kf.CircuitDesigner.Presentation.UI.Services;

/// <summary>
/// Thin JSInterop bridge pushing immutable CompiledTrack snapshots to the modular PixiJS viewport
/// and forwarding raw user pointer/keyboard gestures back to Blazor -> MediatR CQRS.
/// </summary>
public sealed class CircuitRendererBridge(IJSRuntime js) : IAsyncDisposable
{
    private DotNetObjectReference<CircuitRendererBridge>? _selfRef;
    private bool _mounted;

    public event Action<Guid?>? NodeSelected;
    public event Action<Guid, double, double>? NodeMoved;
    public event Action<Guid, double, double, double, double, bool>? HandleMoved;
    public event Action<int, double, double>? NodeInserted;
    public event Action<TrackSide, double, double>? SurfaceStripPainted;
    public event Action<int, double, double>? PitNodeMoved;
    public event Action<double>? TrackStationClicked;
    public event Action<string, double, double, double, double>? SceneryPlaced;
    public event Action<Guid, double, double>? SceneryMoved;
    public event Action<Guid?>? ScenerySelected;
    public event Action<double, double>? CursorMoved;
    public event Action<string>? ShortcutPressed;
    public event Action? FollowCamUnlocked;

    public async Task MountAsync(string hostElementId)
    {
        _selfRef ??= DotNetObjectReference.Create(this);
        try
        {
            _mounted = await js.InvokeAsync<bool>("CircuitRenderer.mount", hostElementId, _selfRef);
            if (_mounted)
            {
                await js.InvokeVoidAsync("CircuitShortcuts.attach", _selfRef);
            }
        }
        catch (JSDisconnectedException)
        {
            _mounted = false;
        }
    }

    public async Task UnmountAsync()
    {
        if (!_mounted) return;
        _mounted = false;
        try
        {
            await js.InvokeVoidAsync("CircuitShortcuts.detach");
            await js.InvokeVoidAsync("CircuitRenderer.dispose");
        }
        catch (JSDisconnectedException) { }
    }

    public Task RegisterAssetsAsync(IReadOnlyList<ListAssetCatalog.SceneryAssetViewModel> assets)
    {
        var payload = assets.Select(a => new
        {
            id = a.Id,
            category = a.Category,
            name = a.Name,
            pngUrl = a.PngRelativeUrl,
            widthMeters = a.WidthMeters,
            heightMeters = a.HeightMeters
        });
        return SafeInvokeVoidAsync("CircuitRenderer.registerAssets", payload);
    }

    public Task SetCompiledTrackAsync(CompiledTrack track, bool fitToTrack = false)
    {
        var payload = new
        {
            draftId = track.DraftId.ToString(),
            geometryHash = track.GeometryHash,
            lengthMeters = track.LengthMeters,
            drivingDirection = track.DrivingDirection.ToString(),
            bounds = new
            {
                minX = track.BoundsMeters.MinX,
                minY = track.BoundsMeters.MinY,
                maxX = track.BoundsMeters.MaxX,
                maxY = track.BoundsMeters.MaxY
            },
            nodes = track.ControlNodes.Select(n => new
            {
                id = n.Id.ToString(),
                x = n.PositionMeters.X,
                y = n.PositionMeters.Y,
                handleInX = n.HandleInMeters.X,
                handleInY = n.HandleInMeters.Y,
                handleOutX = n.HandleOutMeters.X,
                handleOutY = n.HandleOutMeters.Y,
                symmetricHandles = n.SymmetricHandles,
                roadWidthMeters = n.RoadWidthMeters,
                crossfallDegrees = n.CrossfallDegrees,
                hasExplicitHandles = n.HasExplicitHandles
            }),
            samples = track.Samples.Select(s => new
            {
                s = s.SMeters,
                x = s.PositionMeters.X,
                y = s.PositionMeters.Y,
                lx = s.LeftEdgeMeters.X,
                ly = s.LeftEdgeMeters.Y,
                rx = s.RightEdgeMeters.X,
                ry = s.RightEdgeMeters.Y,
                nx = s.LeftNormal.X,
                ny = s.LeftNormal.Y,
                kappa = s.CurvatureInvMeters,
                crossfallDeg = s.ActiveCrossfallDegrees
            }),
            surfaceStrips = track.SurfaceStrips.Select(st => new
            {
                id = st.Id.ToString(),
                material = st.Material.ToString(),
                side = st.ActiveSide.ToString(),
                startS = st.StartSMeters,
                endS = st.EndSMeters,
                widthMeters = st.WidthMeters,
                lockedByUser = st.LockedByUser,
                quads = st.Quads.Select(q => new
                {
                    ix0 = q.InnerStart.X,
                    iy0 = q.InnerStart.Y,
                    ox0 = q.OuterStart.X,
                    oy0 = q.OuterStart.Y,
                    ox1 = q.OuterEnd.X,
                    oy1 = q.OuterEnd.Y,
                    ix1 = q.InnerEnd.X,
                    iy1 = q.InnerEnd.Y,
                    seg = q.SegmentIndex
                })
            }),
            pitLane = track.PitLane is null ? null : new
            {
                side = track.PitLane.Side.ToString(),
                widthMeters = track.PitLane.WidthMeters,
                speedLimitMps = track.PitLane.SpeedLimitMps,
                controlPoints = track.PitLane.ControlPointsMeters.Select(p => new { x = p.X, y = p.Y }),
                samples = track.PitLane.Samples.Select(p => new
                {
                    x = p.PositionMeters.X,
                    y = p.PositionMeters.Y,
                    lx = p.LeftEdgeMeters.X,
                    ly = p.LeftEdgeMeters.Y,
                    rx = p.RightEdgeMeters.X,
                    ry = p.RightEdgeMeters.Y
                }),
                pitBoxes = track.PitLane.PitBoxes.Select(b => new
                {
                    boxNumber = b.BoxNumber,
                    x = b.CenterMeters.X,
                    y = b.CenterMeters.Y,
                    headingRad = b.HeadingRadians,
                    lengthMeters = b.LengthMeters,
                    widthMeters = b.WidthMeters
                }),
                limiterStartIndex = track.PitLane.LimiterStartSampleIndex,
                limiterEndIndex = track.PitLane.LimiterEndSampleIndex
            },
            sectorGates = track.SectorGates.Select(g => new
            {
                sectorNumber = g.SectorNumber,
                sMeters = g.SMeters,
                lx = g.LeftEdgeMeters.X,
                ly = g.LeftEdgeMeters.Y,
                rx = g.RightEdgeMeters.X,
                ry = g.RightEdgeMeters.Y
            }),
            sectorZones = track.SectorZones.Select(z => new
            {
                sectorNumber = z.SectorNumber,
                startSMeters = z.StartSMeters,
                endSMeters = z.EndSMeters,
                lengthMeters = z.LengthMeters,
                x = z.BadgePositionMeters.X,
                y = z.BadgePositionMeters.Y
            }),
            cornerLabels = track.CornerLabels.Select(c => new
            {
                id = c.Id.ToString(),
                number = c.ActiveNumber,
                name = c.Name,
                sMeters = c.ActiveSMeters,
                x = c.PositionMeters.X,
                y = c.PositionMeters.Y
            }),
            speedTraps = track.SpeedTraps.Select(t => new
            {
                id = t.Id.ToString(),
                label = t.Label,
                sMeters = t.ActiveSMeters,
                lx = t.LeftEdgeMeters.X,
                ly = t.LeftEdgeMeters.Y,
                rx = t.RightEdgeMeters.X,
                ry = t.RightEdgeMeters.Y
            }),
            scenery = track.Scenery.Select(sc => new
            {
                id = sc.Id.ToString(),
                assetId = sc.AssetId,
                x = sc.PositionMeters.X,
                y = sc.PositionMeters.Y,
                rotationRad = sc.RotationRadians,
                scale = sc.Scale
            }),
            diagnostics = track.Diagnostics.Select(d => new
            {
                code = d.Code,
                severity = d.Severity,
                message = d.Message,
                sMeters = d.SMeters,
                x = d.LocationMeters?.X,
                y = d.LocationMeters?.Y
            })
        };

        return SafeInvokeVoidAsync("CircuitRenderer.setSceneData", payload, fitToTrack);
    }

    public Task SetRacingLineOverlayAsync(
        PlannedTrajectory? primary,
        PlannedTrajectory? reference = null,
        IReadOnlyList<TrajectorySample>? empiricalOverlay = null)
    {
        if (primary is null)
            return SafeInvokeVoidAsync("CircuitRenderer.setRacingLineOverlay", (object?)null);

        static object MapSample(TrajectorySample s) => new
        {
            s = s.SMeters,
            x = s.PositionMeters.X,
            y = s.PositionMeters.Y,
            d = s.LateralOffsetMeters,
            speedMps = s.TargetSpeedMps,
            axMps2 = s.TargetAxMps2,
            ayMps2 = s.TargetAyMps2,
            throttle = s.ThrottleDemand,
            brake = s.BrakeDemand,
            util = s.FrictionUtilization
        };

        var payload = new
        {
            objective = primary.Objective.ToString(),
            minSpeedMps = primary.MinCornerSpeedMps,
            maxSpeedMps = primary.TopSpeedMps,
            primary = primary.Samples.Select(MapSample),
            reference = reference?.Samples.Select(MapSample),
            empirical = empiricalOverlay is { Count: >= 4 } ? empiricalOverlay.Select(MapSample) : null,
            brakingMarkers = primary.BrakingMarkers.Select(b => new
            {
                s = b.SMeters,
                x = b.PositionMeters.X,
                y = b.PositionMeters.Y,
                entryKmh = UnitConversions.MpsToKmh(b.EntrySpeedMps),
                apexKmh = UnitConversions.MpsToKmh(b.ApexSpeedMps),
                distanceMeters = b.BrakingDistanceMeters
            }),
            apexMarkers = primary.ApexMarkers.Select(a => new
            {
                s = a.SMeters,
                x = a.PositionMeters.X,
                y = a.PositionMeters.Y,
                speedKmh = UnitConversions.MpsToKmh(a.SpeedMps),
                cornerName = a.CornerName
            })
        };

        return SafeInvokeVoidAsync("CircuitRenderer.setRacingLineOverlay", payload);
    }

    public Task SetSimulationFrameAsync(SimulationSessionSnapshot? snapshot, bool followCamera = false, bool clearSkids = false)
    {
        if (snapshot is null || snapshot.Cars.Count == 0)
            return SafeInvokeVoidAsync("CircuitRenderer.setSimulationFrame", (object?)null, false, clearSkids);

        var payload = new
        {
            isRunning = snapshot.IsRunning,
            followCarId = snapshot.FollowedCarId,
            cars = snapshot.Cars.Select(c => new
            {
                carId = c.CarId,
                code = c.Code,
                vehicleProfileId = c.VehicleProfileId,
                primaryHex = c.PrimaryHex,
                secondaryHex = c.SecondaryHex,
                x = c.X,
                y = c.Y,
                headingRad = c.HeadingRadians,
                steerRad = c.SteerRadians,
                speedMps = c.SpeedMps,
                throttle = c.Throttle,
                brake = c.Brake,
                gear = c.Gear,
                engineRpm = c.EngineRpm,
                tyreUtilization = c.TyreUtilization,
                surface = c.Surface.ToString(),
                bodyWidthMeters = c.BodyWidthMeters,
                bodyLengthMeters = c.BodyLengthMeters,
                position = c.Position,
                isSlipping = c.IsSlipping
            }),
            ghost = snapshot.Ghost is null ? null : new
            {
                x = snapshot.Ghost.X,
                y = snapshot.Ghost.Y,
                headingRad = snapshot.Ghost.HeadingRadians,
                bodyWidthMeters = snapshot.Ghost.BodyWidthMeters,
                bodyLengthMeters = snapshot.Ghost.BodyLengthMeters
            }
        };

        return SafeInvokeVoidAsync("CircuitRenderer.setSimulationFrame", payload, followCamera, clearSkids);
    }

    public Task SetAudioConfigAsync(bool enabled, double volume) =>
        SafeInvokeVoidAsync("CircuitRenderer.setAudioConfig", enabled, volume);

    public Task UnlockAudioAsync() =>
        SafeInvokeVoidAsync("CircuitRenderer.unlockAudio");

    public Task SetOptionsAsync(
        bool showGrid,
        bool showCurvatureComb,
        bool showNodes,
        bool showAllHandles,
        bool snapToGrid,
        double gridSnapMeters,
        bool editable,
        string? activeSceneryAssetId = null,
        double sceneryScale = 1.0,
        bool sceneryAutoAlign = true,
        bool showRacingLine = false,
        bool showRacingMarkers = false) =>
        SafeInvokeVoidAsync("CircuitRenderer.setOptions", new
        {
            showGrid,
            showCurvatureComb,
            showNodes,
            showAllHandles,
            snapToGrid,
            gridSnapMeters,
            editable,
            activeSceneryAssetId,
            sceneryScale,
            sceneryAutoAlign,
            showRacingLine,
            showRacingMarkers
        });

    public Task SetToolAsync(string tool) => SafeInvokeVoidAsync("CircuitRenderer.setTool", tool);
    public Task SetSelectedNodeAsync(Guid? nodeId) => SafeInvokeVoidAsync("CircuitRenderer.setSelectedNode", nodeId?.ToString());
    public Task SetSelectedSceneryAsync(Guid? sceneryId) => SafeInvokeVoidAsync("CircuitRenderer.setSelectedScenery", sceneryId?.ToString());
    public Task FitTrackAsync() => SafeInvokeVoidAsync("CircuitRenderer.fitTrack");
    public Task ZoomByAsync(double factor) => SafeInvokeVoidAsync("CircuitRenderer.zoomBy", factor);
    public Task FocusPointAsync(double x, double y, double pixelsPerMeter = 4.5) => SafeInvokeVoidAsync("CircuitRenderer.focusPoint", x, y, pixelsPerMeter);

    private async Task SafeInvokeVoidAsync(string identifier, params object?[] args)
    {
        if (!_mounted) return;
        try
        {
            await js.InvokeVoidAsync(identifier, args);
        }
        catch (JSDisconnectedException)
        {
            _mounted = false;
        }
    }

    [JSInvokable]
    public void OnNodeSelected(string? nodeId) =>
        NodeSelected?.Invoke(Guid.TryParse(nodeId, out var id) ? id : null);

    [JSInvokable]
    public void OnNodeMoved(string nodeId, double x, double y)
    {
        if (Guid.TryParse(nodeId, out var id)) NodeMoved?.Invoke(id, x, y);
    }

    [JSInvokable]
    public void OnHandleMoved(string nodeId, double inX, double inY, double outX, double outY, bool symmetric)
    {
        if (Guid.TryParse(nodeId, out var id)) HandleMoved?.Invoke(id, inX, inY, outX, outY, symmetric);
    }

    [JSInvokable]
    public void OnNodeInserted(int afterIndex, double x, double y) =>
        NodeInserted?.Invoke(afterIndex, x, y);

    [JSInvokable]
    public void OnSurfaceStripPainted(string sideName, double startActiveFrac, double endActiveFrac)
    {
        var side = Enum.TryParse<TrackSide>(sideName, ignoreCase: true, out var parsed) ? parsed : TrackSide.Left;
        SurfaceStripPainted?.Invoke(side, startActiveFrac, endActiveFrac);
    }

    [JSInvokable]
    public void OnPitNodeMoved(int index, double x, double y) =>
        PitNodeMoved?.Invoke(index, x, y);

    [JSInvokable]
    public void OnTrackStationClicked(double activeFraction) =>
        TrackStationClicked?.Invoke(activeFraction);

    [JSInvokable]
    public void OnSceneryPlaced(string assetId, double x, double y, double rotationRad, double scale) =>
        SceneryPlaced?.Invoke(assetId, x, y, rotationRad, scale);

    [JSInvokable]
    public void OnSceneryMoved(string itemId, double x, double y)
    {
        if (Guid.TryParse(itemId, out var id)) SceneryMoved?.Invoke(id, x, y);
    }

    [JSInvokable]
    public void OnScenerySelected(string? itemId) =>
        ScenerySelected?.Invoke(Guid.TryParse(itemId, out var id) ? id : null);

    [JSInvokable]
    public void OnCursorMoved(double x, double y) => CursorMoved?.Invoke(x, y);

    [JSInvokable]
    public void OnShortcut(string action) => ShortcutPressed?.Invoke(action);

    [JSInvokable]
    public void OnFollowCamUnlocked() => FollowCamUnlocked?.Invoke();

    public async ValueTask DisposeAsync()
    {
        await UnmountAsync();
        _selfRef?.Dispose();
        _selfRef = null;
    }
}
