using BeatForge.Audio;
using BeatForge.Charts;
using BeatForge.Gameplay;
using Xunit;

namespace BeatForge.Tests;

public sealed class CoreGameplayTests
{
    [Theory]
    [InlineData(0, JudgmentTier.Forged)]
    [InlineData(22, JudgmentTier.Forged)]
    [InlineData(22.01, JudgmentTier.Perfect)]
    [InlineData(45, JudgmentTier.Perfect)]
    [InlineData(45.01, JudgmentTier.Great)]
    [InlineData(85, JudgmentTier.Great)]
    [InlineData(85.01, JudgmentTier.Good)]
    [InlineData(130, JudgmentTier.Good)]
    [InlineData(130.01, JudgmentTier.Miss)]
    public void JudgmentWindows_AreStable(double errorMs, JudgmentTier expected)
    {
        Assert.Equal(expected, new JudgmentSystem().Evaluate(errorMs).Tier);
    }

    [Fact]
    public void NegativeAndPositiveTimingErrorsUseSameWindow()
    {
        JudgmentSystem system = new();
        Assert.Equal(system.Evaluate(80).Tier, system.Evaluate(-80).Tier);
        Assert.Equal(system.Evaluate(21).Tier, system.Evaluate(-21).Tier);
    }

    [Fact]
    public void SessionStats_AccuracyUsesFullChartDenominatorAndMissBreaksCombo()
    {
        SessionStats stats = new(totalNotes: 3, scoreMultiplier: 1.0f);
        stats.Apply(new JudgmentSystem().Evaluate(0));
        stats.Apply(new JudgmentSystem().Evaluate(0));
        stats.Apply(new JudgmentSystem().Evaluate(131));
        Assert.Equal(2, stats.MaxCombo);
        Assert.Equal(0, stats.Combo);
        Assert.Equal(66.66666f, stats.Accuracy, 3);
        Assert.Equal(1, stats.Miss);
    }

    [Fact]
    public void CalibrationMath_TrimsExtremeOutliers()
    {
        double[] samples = { -240, -10, -8, -7, -6, -5, -4, -3, -2, -1, 0, 1, 2, 3, 10, 240 };
        Assert.Equal(-2.5, CalibrationMath.TrimmedMean(samples, 2), 8);
    }

    [Theory]
    [InlineData(1000.0, 50.0, 950.0)]
    [InlineData(1000.0, -30.0, 1030.0)]
    [InlineData(10.0, 50.0, 0.0)]
    public void CalibrationOffsetCompensatesMeasuredTapError(double rawTime, double measuredError, double expected)
    {
        Assert.Equal(expected, CalibrationMath.ApplyOffsetToSongTime(rawTime, measuredError), 6);
    }

    [Fact]
    public void PcmFallback_DetectsTransientsAndReturnsValidTapNotes()
    {
        const int sampleRate = 22050;
        float[] samples = new float[sampleRate * 4];
        for (int beat = 0; beat < 4; beat++)
        {
            int start = beat * sampleRate + 1000;
            for (int i = 0; i < 900; i++)
            {
                float envelope = MathF.Exp(-i / 180.0f);
                samples[start + i] = 0.7f * envelope * MathF.Sin(2.0f * MathF.PI * 90.0f * i / sampleRate);
            }
        }

        List<BeatForge.Models.ChartNote> notes = PcmOnsetFallback.Analyze(samples, sampleRate);
        Assert.True(notes.Count >= 3);
        Assert.All(notes, note =>
        {
            Assert.InRange(note.Lane, 0, 3);
            Assert.Equal("tap", note.Type);
            Assert.InRange(note.TimeMs, 0, 4000);
            Assert.True(float.IsFinite(note.Accent));
        });
    }

    [Fact]
    public void CalibrationMath_RejectsNonFiniteSamples()
    {
        Assert.Throws<ArgumentException>(() => CalibrationMath.TrimmedMean(new[] { 1.0, double.NaN, 2.0 }));
    }
}
