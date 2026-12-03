namespace Kf.CircuitDesigner.Services.Simulation;

/// <summary>
/// Single authoritative fixed-timestep simulation clock (120 Hz) with bounded catch-up.
/// Playback rate is applied strictly once here—never duplicated inside physics integration.
/// </summary>
public sealed class SimulationClock
{
    public const double FixedHz = 120.0;
    public const double FixedDtSeconds = 1.0 / FixedHz;
    public const double MinPlaybackRate = 0.25;
    public const double MaxPlaybackRate = 4.0;
    public const int DefaultMaxStepsPerUpdate = 16;

    private double _accumulatorSeconds;

    public double SimulationTimeSeconds { get; private set; }
    public long TotalStepsExecuted { get; private set; }
    public long DroppedSteps { get; private set; }
    public double PlaybackRate { get; private set; } = 1.0;
    public bool IsPaused { get; private set; } = true;

    public void SetPlaybackRate(double rate)
    {
        if (!double.IsFinite(rate))
        {
            throw new ArgumentOutOfRangeException(nameof(rate), "Playback rate must be finite.");
        }

        PlaybackRate = Math.Clamp(rate, MinPlaybackRate, MaxPlaybackRate);
    }

    public void Play() => IsPaused = false;
    public void Pause() => IsPaused = true;

    public void Reset()
    {
        _accumulatorSeconds = 0;
        SimulationTimeSeconds = 0;
        TotalStepsExecuted = 0;
        DroppedSteps = 0;
        IsPaused = true;
    }

    /// <summary>
    /// Advances the accumulator by elapsed wall-clock seconds and returns the exact number of fixed steps to execute.
    /// </summary>
    public int ConsumeFixedSteps(double elapsedWallSeconds, int maxStepsPerUpdate = DefaultMaxStepsPerUpdate)
    {
        if (IsPaused || elapsedWallSeconds <= 0 || !double.IsFinite(elapsedWallSeconds))
        {
            return 0;
        }

        // Guard against window-drag or sleep spikes producing huge catch-up bursts.
        var clampedWall = Math.Min(elapsedWallSeconds, 0.25);
        _accumulatorSeconds += clampedWall * PlaybackRate;

        var pendingSteps = (int)Math.Floor(_accumulatorSeconds / FixedDtSeconds);
        if (pendingSteps <= 0)
        {
            return 0;
        }

        var executed = Math.Min(pendingSteps, Math.Max(1, maxStepsPerUpdate));
        var dropped = pendingSteps - executed;

        _accumulatorSeconds -= pendingSteps * FixedDtSeconds;
        SimulationTimeSeconds += executed * FixedDtSeconds;
        TotalStepsExecuted += executed;
        DroppedSteps += dropped;

        return executed;
    }

    /// <summary>Advances by exactly one deterministic fixed physics step while paused.</summary>
    public int StepOnce()
    {
        SimulationTimeSeconds += FixedDtSeconds;
        TotalStepsExecuted += 1;
        return 1;
    }

    /// <summary>Normalized remainder in [0, 1) for visual pose interpolation.</summary>
    public double InterpolationAlpha => Math.Clamp(_accumulatorSeconds / FixedDtSeconds, 0.0, 1.0);
}
