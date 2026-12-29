using BeatForge.Models;

namespace BeatForge.Charts;

/// <summary>
/// Managed fallback for PCM onset detection when the native GDExtension is absent.
/// It intentionally creates Tap-only candidates; it never guesses Hold/Flick/Slide.
/// </summary>
public static class PcmOnsetFallback
{
    private const int FrameSize = 1024;
    private const int HopLength = 256;
    private const int MinimumGapMs = 92;
    private static readonly int[] LanePattern = { 0, 2, 1, 3 };

    public static List<ChartNote> Analyze(float[] samples, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (sampleRate < 8000)
            throw new ArgumentOutOfRangeException(nameof(sampleRate), "Sample rate precisa ser de pelo menos 8 kHz.");
        if (samples.Length < FrameSize * 2)
            throw new InvalidDataException("Áudio PCM curto demais para análise de fallback.");

        int frameCount = 1 + (samples.Length - FrameSize) / HopLength;
        double[] energy = new double[frameCount];
        double[] highEnergy = new double[frameCount];
        double[] flux = new double[frameCount];
        double maximumFlux = 0.0;

        for (int frame = 0; frame < frameCount; frame++)
        {
            int start = frame * HopLength;
            double sum = 0.0;
            double high = 0.0;
            float previous = ReadSafeSample(samples, start);
            for (int i = 0; i < FrameSize; i++)
            {
                float sample = ReadSafeSample(samples, start + i);
                sum += sample * sample;
                if (i > 0)
                {
                    double difference = sample - previous;
                    high += difference * difference;
                }
                previous = sample;
            }

            energy[frame] = Math.Sqrt(sum / FrameSize);
            highEnergy[frame] = Math.Sqrt(high / FrameSize);
            if (frame > 0)
            {
                double currentFeature = energy[frame] * 0.72 + highEnergy[frame] * 0.28;
                double previousFeature = energy[frame - 1] * 0.72 + highEnergy[frame - 1] * 0.28;
                flux[frame] = Math.Max(0.0, currentFeature - previousFeature);
                maximumFlux = Math.Max(maximumFlux, flux[frame]);
            }
        }

        List<ChartNote> notes = new();
        if (maximumFlux <= 1e-8) return notes;

        // Reuse one median scratch buffer; do not allocate a new array for every FFT frame.
        double[] localWindow = new double[25];
        long lastTimeMs = -MinimumGapMs;
        for (int frame = 2; frame + 2 < frameCount; frame++)
        {
            int begin = Math.Max(1, frame - 12);
            int end = Math.Min(frameCount - 1, frame + 13);
            int length = 0;
            for (int k = begin; k < end; k++) localWindow[length++] = flux[k];
            Array.Sort(localWindow, 0, length);
            double median = localWindow[length / 2];
            double threshold = median * 1.6 + maximumFlux * 0.025;
            if (flux[frame] < threshold || flux[frame] < flux[frame - 1] || flux[frame] <= flux[frame + 1])
                continue;

            long timeMs = (long)Math.Round((frame * HopLength + FrameSize * 0.5) * 1000.0 / sampleRate);
            if (timeMs - lastTimeMs < MinimumGapMs) continue;

            int lane = LanePattern[notes.Count % LanePattern.Length];
            notes.Add(new ChartNote
            {
                TimeMs = timeMs,
                Lane = lane,
                Type = "tap",
                EndMs = timeMs,
                Accent = (float)Math.Clamp(flux[frame] / maximumFlux, 0.0, 1.0)
            });
            lastTimeMs = timeMs;
        }

        return notes;
    }

    private static float ReadSafeSample(float[] samples, int index)
    {
        float value = samples[index];
        return float.IsFinite(value) ? Math.Clamp(value, -1.0f, 1.0f) : 0.0f;
    }
}
