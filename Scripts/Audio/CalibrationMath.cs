namespace BeatForge.Audio;

/// <summary>Robust offset estimator shared by the calibration screen and tests.</summary>
public static class CalibrationMath
{
    /// <summary>
    /// Converts a measured tap error into a playhead correction. Positive errors mean
    /// the player tapped after the audible cue, so the gameplay clock must be shifted
    /// backward by that amount; negative errors are shifted forward.
    /// </summary>
    public static double ApplyOffsetToSongTime(double rawSongTimeMs, double measuredTapErrorMs)
    {
        if (!double.IsFinite(rawSongTimeMs) || !double.IsFinite(measuredTapErrorMs))
            throw new ArgumentException("O relógio e o offset precisam ser valores finitos.");
        return Math.Max(0.0, rawSongTimeMs - measuredTapErrorMs);
    }

    /// <summary>Median with the average of the two center values for an even sample count.</summary>
    public static double Median(IReadOnlyList<double> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (samples.Count == 0) throw new ArgumentException("A calibração não contém amostras.", nameof(samples));
        double[] ordered = new double[samples.Count];
        for (int i = 0; i < samples.Count; i++)
        {
            if (!double.IsFinite(samples[i]))
                throw new ArgumentException("A calibração contém um valor não finito.", nameof(samples));
            ordered[i] = samples[i];
        }
        Array.Sort(ordered);
        int middle = ordered.Length / 2;
        return (ordered.Length & 1) == 1 ? ordered[middle] : (ordered[middle - 1] + ordered[middle]) * 0.5;
    }

    public static double TrimmedMean(IReadOnlyList<double> samples, int trimEachSide = 2)
    {
        if (samples == null) throw new ArgumentNullException(nameof(samples));
        if (trimEachSide < 0) throw new ArgumentOutOfRangeException(nameof(trimEachSide));
        if (samples.Count == 0) throw new ArgumentException("A calibração não contém amostras.", nameof(samples));
        if (samples.Count <= trimEachSide * 2)
            throw new ArgumentException("Amostras insuficientes para a média aparada.", nameof(samples));

        double[] ordered = new double[samples.Count];
        for (int i = 0; i < samples.Count; i++)
        {
            double value = samples[i];
            if (!double.IsFinite(value))
                throw new ArgumentException("A calibração contém um valor não finito.", nameof(samples));
            ordered[i] = value;
        }

        Array.Sort(ordered);
        int start = trimEachSide;
        int end = ordered.Length - trimEachSide;
        double sum = 0.0;
        for (int i = start; i < end; i++) sum += ordered[i];
        return sum / (end - start);
    }
}
