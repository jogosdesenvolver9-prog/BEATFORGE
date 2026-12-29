namespace BeatForge.Audio;

/// <summary>Deterministic musical grid derived from the same millisecond clock as audio playback.</summary>
public static class BeatGrid
{
    public static double BeatDurationMs(double bpm)
        => double.IsFinite(bpm) && bpm >= 30.0 && bpm <= 300.0 ? 60_000.0 / bpm : 0.0;

    public static double Phase(double songTimeMs, double bpm, double firstBeatOffsetMs = 0.0)
    {
        double duration = BeatDurationMs(bpm);
        if (!double.IsFinite(songTimeMs) || duration <= 0.0) return 0.0;
        double beat = (songTimeMs - firstBeatOffsetMs) / duration;
        return beat - Math.Floor(beat);
    }

    public static long BeatIndex(double songTimeMs, double bpm, double firstBeatOffsetMs = 0.0)
    {
        double duration = BeatDurationMs(bpm);
        if (!double.IsFinite(songTimeMs) || duration <= 0.0) return 0;
        return (long)Math.Floor((songTimeMs - firstBeatOffsetMs) / duration);
    }

    public static double NextBeatTimeMs(double songTimeMs, double bpm, double firstBeatOffsetMs = 0.0)
    {
        double duration = BeatDurationMs(bpm);
        if (!double.IsFinite(songTimeMs) || duration <= 0.0) return songTimeMs;
        long next = BeatIndex(songTimeMs, bpm, firstBeatOffsetMs) + 1;
        return firstBeatOffsetMs + next * duration;
    }

    public static float Pulse(double songTimeMs, double bpm, double firstBeatOffsetMs = 0.0)
        => (float)Math.Exp(-Phase(songTimeMs, bpm, firstBeatOffsetMs) * 8.0);
}
