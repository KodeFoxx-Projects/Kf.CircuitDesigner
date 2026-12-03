using Kf.CircuitDesigner.Services.Simulation;
using Xunit;

namespace Kf.CircuitDesigner.UnitTests;

public sealed class SimulationClockTests
{
    [Fact]
    public void PlaybackRate_IsAppliedOnce_AndAdvancesExactFixedSteps()
    {
        var clock = new SimulationClock();
        clock.Play();

        // 0.1 s at 1x = 12 steps at 120 Hz.
        var steps1x = clock.ConsumeFixedSteps(0.10, maxStepsPerUpdate: 32);
        Assert.Equal(12, steps1x);
        Assert.Equal(0.10, clock.SimulationTimeSeconds, precision: 6);

        // 0.1 s at 2x = 24 steps at 120 Hz (strictly linear, never 4x).
        clock.SetPlaybackRate(2.0);
        var steps2x = clock.ConsumeFixedSteps(0.10, maxStepsPerUpdate: 32);
        Assert.Equal(24, steps2x);
        Assert.Equal(0.30, clock.SimulationTimeSeconds, precision: 6);
        Assert.Equal(0, clock.DroppedSteps);
    }

    [Fact]
    public void PausedClock_ExecutesZeroSteps_UntilStepOnceIsCalled()
    {
        var clock = new SimulationClock();

        Assert.Equal(0, clock.ConsumeFixedSteps(0.10));
        Assert.Equal(0.0, clock.SimulationTimeSeconds);

        Assert.Equal(1, clock.StepOnce());
        Assert.Equal(SimulationClock.FixedDtSeconds, clock.SimulationTimeSeconds, precision: 9);
    }

    [Fact]
    public void LargeWallClockSpike_IsBoundedAndCountsDroppedSteps()
    {
        var clock = new SimulationClock();
        clock.Play();

        // Wall spike of 5 s clamps to 0.25 s (= 30 steps at 120 Hz); cap to 16 -> 14 dropped.
        var executed = clock.ConsumeFixedSteps(5.0, maxStepsPerUpdate: 16);
        Assert.Equal(16, executed);
        Assert.Equal(14, clock.DroppedSteps);
    }
}
