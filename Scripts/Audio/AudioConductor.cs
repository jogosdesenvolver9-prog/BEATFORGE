using Godot;

namespace BeatForge.Audio;

/// <summary>
/// Single gameplay clock for every chart note, judgment and playfield animation.
/// Uses Godot's scheduled-start estimate for the first mix, then the audio hardware
/// playback cursor refined by the mix clock and output latency.
/// Positive UserOffsetMs represents a late tap and moves the gameplay clock backward to compensate.
/// </summary>
public sealed class AudioConductor
{
    private readonly AudioStreamPlayer _player;
    private double _cachedOutputLatencySeconds;
    private ulong _lastLatencyRefreshMs;
    private double _lastSongTimeMs;
    private double _pausedSongTimeMs;
    private bool _clockPaused;
    private bool _startupClockArmed;
    private ulong _playRequestedAtUsec;
    private double _startupDelayMs;
    private double _startupSongPositionMs;

    public double UserOffsetMs { get; set; }
    public double OutputLatencyMs => _cachedOutputLatencySeconds * 1000.0;
    public bool IsPlaying => _player.Playing;
    public AudioStreamPlayer Player => _player;

    public AudioConductor(AudioStreamPlayer player)
    {
        _player = player ?? throw new ArgumentNullException(nameof(player));
        RefreshOutputLatency(true);
    }

    public double SongTimeMs
    {
        get
        {
            if (_clockPaused) return _pausedSongTimeMs;
            if (!_player.Playing) return _lastSongTimeMs;

            double playbackPosition = _player.GetPlaybackPosition();
            double estimateMs;

            // The first buffer is scheduled for the next mix. During that tiny window,
            // use the documented system-clock estimate so the song does not start its
            // gameplay clock before the first audible sample reaches the output.
            if (_startupClockArmed && playbackPosition <= 0.001)
            {
                double elapsedMs = (Time.GetTicksUsec() - _playRequestedAtUsec) / 1000.0;
                double rawSongTimeMs = _startupSongPositionMs + elapsedMs - _startupDelayMs;
                estimateMs = CalibrationMath.ApplyOffsetToSongTime(rawSongTimeMs, UserOffsetMs);
            }
            else
            {
                _startupClockArmed = false;
                double estimateSeconds = playbackPosition
                    + AudioServer.GetTimeSinceLastMix()
                    - _cachedOutputLatencySeconds;
                estimateMs = CalibrationMath.ApplyOffsetToSongTime(estimateSeconds * 1000.0, UserOffsetMs);
            }

            estimateMs = Math.Max(0.0, estimateMs);

            // The audio thread and main thread are asynchronous; discard backward jitter.
            if (estimateMs < _lastSongTimeMs) estimateMs = _lastSongTimeMs;
            _lastSongTimeMs = estimateMs;
            RefreshOutputLatency(false);
            return estimateMs;
        }
    }

    public void Play(AudioStream stream, long fromMs = 0, float pitchScale = 1.0f)
    {
        ArgumentNullException.ThrowIfNull(stream);
        _player.Stop();
        _player.Stream = stream;
        _player.PitchScale = Math.Clamp(pitchScale, 0.25f, 4.0f);
        RefreshOutputLatency(true);
        ArmStartupClock(Math.Max(0, fromMs));
        _player.Play((float)(Math.Max(0, fromMs) / 1000.0));
        _lastSongTimeMs = CalibrationMath.ApplyOffsetToSongTime(fromMs - _startupDelayMs, UserOffsetMs);
        _pausedSongTimeMs = _lastSongTimeMs;
        _clockPaused = false;
    }

    public void Pause()
    {
        if (_clockPaused) return;
        _pausedSongTimeMs = SongTimeMs;
        _player.StreamPaused = true;
        _clockPaused = true;
    }

    public void Resume()
    {
        if (!_clockPaused) return;
        _player.StreamPaused = false;
        _lastSongTimeMs = _pausedSongTimeMs;
        _clockPaused = false;
        RefreshOutputLatency(true);
        // Re-arm only if Godot has not advanced the stream cursor yet (pause during startup).
        if (_player.GetPlaybackPosition() <= 0.001)
            ArmStartupClock(Math.Max(0, _pausedSongTimeMs + UserOffsetMs));
    }

    public void Stop()
    {
        _player.Stop();
        _clockPaused = false;
        _startupClockArmed = false;
        _lastSongTimeMs = 0;
        _pausedSongTimeMs = 0;
    }

    private void ArmStartupClock(double songPositionMs)
    {
        _playRequestedAtUsec = Time.GetTicksUsec();
        // Both terms matter: the next mix schedules the first buffer; output latency
        // estimates when that buffer is heard by the player.
        _startupDelayMs = Math.Max(0.0,
            (AudioServer.GetTimeToNextMix() + _cachedOutputLatencySeconds) * 1000.0);
        _startupSongPositionMs = songPositionMs;
        _startupClockArmed = true;
    }

    private void RefreshOutputLatency(bool force)
    {
        ulong now = Time.GetTicksMsec();
        if (!force && now - _lastLatencyRefreshMs < 3000) return;
        _cachedOutputLatencySeconds = Math.Max(0.0, AudioServer.GetOutputLatency());
        _lastLatencyRefreshMs = now;
    }
}
