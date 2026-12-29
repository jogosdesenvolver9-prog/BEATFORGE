namespace BeatForge.Gameplay;

public enum JudgmentTier { Forged, Perfect, Great, Good, Miss }

public readonly record struct JudgmentResult(JudgmentTier Tier, double ErrorMs, int BaseScore, float AccuracyWeight);

public sealed class JudgmentSystem
{
    public const double ForgedWindowMs = 22.0;
    public const double PerfectWindowMs = 45.0;
    public const double GreatWindowMs = 85.0;
    public const double GoodWindowMs = 130.0;

    public JudgmentResult Evaluate(double errorMs)
    {
        double abs = Math.Abs(errorMs);
        if (abs <= ForgedWindowMs) return new(JudgmentTier.Forged, errorMs, 1000, 1.0f);
        if (abs <= PerfectWindowMs) return new(JudgmentTier.Perfect, errorMs, 1000, 1.0f);
        if (abs <= GreatWindowMs) return new(JudgmentTier.Great, errorMs, 700, 0.70f);
        if (abs <= GoodWindowMs) return new(JudgmentTier.Good, errorMs, 400, 0.40f);
        return new(JudgmentTier.Miss, errorMs, 0, 0.0f);
    }
}

public sealed class SessionStats
{
    public const int MaxTimingSamples = 4096;
    public long Score { get; private set; }
    public int Combo { get; private set; }
    public int MaxCombo { get; private set; }
    public int Forged { get; private set; }
    public int Perfect { get; private set; }
    public int Great { get; private set; }
    public int Good { get; private set; }
    public int Miss { get; private set; }
    public float Integrity { get; private set; } = 100.0f;
    public float Accuracy { get; private set; }
    public int TotalNotes { get; }
    public int TimingSampleCount { get; private set; }
    public double[] TimingErrorsMs { get; } = new double[MaxTimingSamples];
    private double _weightedAccuracy;
    private int _resolved;
    private readonly float _scoreMultiplier;

    public SessionStats(int totalNotes, float scoreMultiplier)
    {
        TotalNotes = Math.Max(1, totalNotes);
        _scoreMultiplier = scoreMultiplier;
    }

    public void Apply(JudgmentResult result)
    {
        _resolved++;
        if (TimingSampleCount < TimingErrorsMs.Length && result.Tier != JudgmentTier.Miss)
            TimingErrorsMs[TimingSampleCount++] = result.ErrorMs;

        switch (result.Tier)
        {
            case JudgmentTier.Forged: Forged++; Combo++; Score += (long)(result.BaseScore * _scoreMultiplier + Combo * 2); _weightedAccuracy += 1.0; break;
            case JudgmentTier.Perfect: Perfect++; Combo++; Score += (long)(result.BaseScore * _scoreMultiplier + Combo * 2); _weightedAccuracy += 1.0; break;
            case JudgmentTier.Great: Great++; Combo++; Score += (long)(result.BaseScore * _scoreMultiplier + Combo * 2); _weightedAccuracy += 0.70; break;
            case JudgmentTier.Good: Good++; Combo++; Score += (long)(result.BaseScore * _scoreMultiplier + Combo * 2); _weightedAccuracy += 0.40; break;
            default: Miss++; Combo = 0; Integrity = Math.Max(0, Integrity - 8.0f); break;
        }
        MaxCombo = Math.Max(MaxCombo, Combo);
        Accuracy = (float)(_weightedAccuracy / TotalNotes * 100.0);
    }

    public string Rank => Accuracy >= 99.50f ? "SSS" : Accuracy >= 99.00f ? "SS" : Accuracy >= 97.00f ? "S" : Accuracy >= 93.00f ? "A" : Accuracy >= 85.00f ? "B" : Accuracy >= 70.00f ? "C" : "D";
    public int Resolved => _resolved;
    public void AddHoldTick() { Score += 25; Combo++; MaxCombo = Math.Max(MaxCombo, Combo); }
}
