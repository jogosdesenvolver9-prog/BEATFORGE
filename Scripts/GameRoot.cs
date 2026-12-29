using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using BeatForge.Audio;
using BeatForge.Import;
using BeatForge.Charts;
using BeatForge.Gameplay;
using BeatForge.Models;
using BeatForge.Save;
using Godot;
using FileAccess = Godot.FileAccess;

namespace BeatForge;

public partial class GameRoot : Control
{
    private enum Screen { Title, SongSelect, Gameplay, Pause, Countdown, Results, Calibration, Settings, BootError }
    private static readonly Color Ink = new(0.025f, 0.035f, 0.070f);
    private static readonly Color Panel = new(0.065f, 0.090f, 0.150f);
    private static readonly Color Panel2 = new(0.095f, 0.125f, 0.200f);
    private static readonly Color Cyan = new(0.32f, 0.92f, 1.00f);
    private static readonly Color Pink = new(1.00f, 0.30f, 0.62f);
    private static readonly Color Violet = new(0.62f, 0.48f, 1.00f);
    private static readonly Color Lime = new(0.75f, 1.00f, 0.40f);
    private static readonly Color TextMuted = new(0.56f, 0.63f, 0.78f);
    private static readonly string[] DifficultyNames = { "Easy", "Normal", "Hard", "Forge" };
    private static readonly Color[] LaneColors = { Cyan, Violet, Pink, Lime };

    private readonly ChartParser _chartParser = new();
    private readonly SaveManager _save = new();
    private readonly JudgmentSystem _judgment = new();
    private readonly InputRouter _inputRouter = new();
    private readonly NotePool _notePool = new(384);
    private readonly AudioStreamPlayer _musicPlayer = new();
    private FileDialog? _audioFileDialog;
    private readonly ConcurrentQueue<ImportCompletion> _importQueue = new();
    private readonly List<TrackMeta> _userTrackMetas = new();
    private bool _importInProgress;
    private int _songListPage;
    private const int VisibleSongRows = 3;
    private readonly AudioStreamPlayer _sfxPlayer = new();
    private readonly AudioStreamPlayer[] _hitPlayers = new AudioStreamPlayer[8];
    private int _hitCursor;
    private AudioEffectSpectrumAnalyzerInstance? _spectrumInstance;
    private ColorRect? _judgmentFx;
    private ShaderMaterial? _judgmentMaterial;
    private readonly long[] _shockTimes = new long[8];
    private readonly int[] _shockLanes = new int[8];
    private readonly float[] _shockStrength = new float[8];
    private int _shockCursor;
    private readonly AudioStreamPlayer[] _previewPlayers = { new(), new() };
    private Tween? _previewTween;
    private long _previewStopAtMs;
    private bool _previewFadeStarted;
    private long _finishGraceDeadlineMs;
    private readonly TrackRuntime[] _tracks = new TrackRuntime[16];
    private int _trackCount;
    private int _selectedTrack;
    private int _previewIndex;
    private int _selectedDifficulty;
    private TrackRuntime? _currentTrack;
    private DifficultyChart? _currentChart;
    private SessionStats? _stats;
    private AudioConductor? _conductor;
    private readonly AudioAlignmentDatabase _alignment = new();
    private Texture2D? _brandMark;
    private ShaderMaterial? _ambientMaterial;
    private float _beatPulse;
    private long _beatIndex;
    private bool[] _judged = Array.Empty<bool>();
    private bool[] _holdStarted = Array.Empty<bool>();
    private readonly int[] _holdIndexByFinger = new int[16];
    private readonly int[] _flickIndexByFinger = new int[16];
    private readonly int[] _slideIndexByFinger = new int[16];
    private readonly double[] _holdNextTickMs = new double[16];
    private readonly JudgmentResult[] _holdStartJudgment = new JudgmentResult[16];
    private int _nextSpawnIndex;
    private Screen _screen = Screen.Title;
    private string _feedback = "";
    private Color _feedbackColor = Cyan;
    private double _feedbackUntilMs;
    private long _countdownStartMs;
    private int _countdownValue;
    private bool _countdownStartsTrack;
    private int _nextMissIndex;
    private long _lastCalibrationPulseMs;
    private long _calibrationNextPulseMs;
    private int _calibrationBeat;
    private readonly double[] _calibrationErrors = new double[16];
    private readonly bool[] _calibrationRecorded = new bool[16];
    private readonly long[] _calibrationPulseTimes = new long[16];
    private bool _calibrationDone;
    private float _designScale = 1.0f;
    private Vector2 _designOffset = Vector2.Zero;
    private double _visualTime;
    private float _energyPulse;
    private bool _showFavoritesOnly;
    private double _lastJudgmentErrorMs;
    private string _statusMessage = "";
    private string _runtimeErrorMessage = "";
    private long _statusUntilMs;

    private sealed record ImportCompletion(byte[]? AudioBytes, string? Extension, TrackMeta? Meta,
        ChartDocument? Chart, string? Error);

    private sealed class TrackRuntime
    {
        public TrackMeta Meta = new();
        public ChartDocument Chart = new();
        public AudioStream? Audio;
        public Texture2D? Cover;
    }

    public override void _Ready()
    {
        try { InitializeRuntime(); }
        catch (Exception ex) { EnterRuntimeError("Falha durante a inicialização", ex); }
    }

    private void InitializeRuntime()
    {
        MouseFilter = MouseFilterEnum.Stop;
        _save.Load();
        LoadAudioAlignment();
        _brandMark = GD.Load<Texture2D>("res://Assets/UI/beatforge_mark.svg");
        SetupAmbientBackground();
        for (int i = 0; i < 16; i++)
        {
            _holdIndexByFinger[i] = -1;
            _flickIndexByFinger[i] = -1;
            _slideIndexByFinger[i] = -1;
        }

        AddChild(_musicPlayer);
        _musicPlayer.Finished += OnMusicFinished;
        AddChild(_sfxPlayer);
        foreach (AudioStreamPlayer preview in _previewPlayers) AddChild(preview);
        _musicPlayer.VolumeDb = Mathf.LinearToDb(Mathf.Max(0.001f, _save.Settings.MusicVolume));
        _sfxPlayer.VolumeDb = Mathf.LinearToDb(Mathf.Max(0.001f, _save.Settings.SfxVolume));
        _conductor = new AudioConductor(_musicPlayer) { UserOffsetMs = _save.Settings.UserOffsetMs };
        AudioStream? click = GD.Load<AudioStream>("res://Assets/Sfx/calibration_click.wav");
        if (click != null) _sfxPlayer.Stream = click;
        AudioStream? hit = GD.Load<AudioStream>("res://Assets/Sfx/hit.wav");
        for (int i = 0; i < _hitPlayers.Length; i++)
        {
            AudioStreamPlayer player = new() { Stream = hit };
            AddChild(player);
            player.VolumeDb = Mathf.LinearToDb(Mathf.Max(0.001f, _save.Settings.SfxVolume));
            _hitPlayers[i] = player;
        }
        SetupSpectrumAnalyzer();
        SetupJudgmentShader();

        _inputRouter.Pressed += OnLanePressed;
        _inputRouter.Dragged += OnLaneDragged;
        _inputRouter.Released += OnLaneReleased;
        LoadCatalog();
        SetupAudioImportDialog();
        UpdateDesignTransform(); // valid transform for any input arriving before the first _Draw()
        QueueRedraw();
        GD.Print("BEATFORGE_RUNTIME_READY: GameRoot._Ready completed");
    
    }

    public override void _Process(double delta)
    {
        try { ProcessRuntimeFrame(delta); }
        catch (Exception ex) { EnterRuntimeError("Falha durante a atualização do jogo", ex); }
    }

    private void ProcessRuntimeFrame(double delta)
    {
        ProcessImportQueue();
        _visualTime = _screen == Screen.Gameplay && _conductor != null
            ? _conductor.SongTimeMs / 1000.0
            : NowMs() / 1000.0;
        _ambientMaterial?.SetShaderParameter("clock_time", (float)_visualTime);
        _ambientMaterial?.SetShaderParameter("beat_energy", _beatPulse);
        if (_screen == Screen.Gameplay)
        {
            UpdateGameplay();
            UpdateSpectrumReactiveFx();
        }
        else if (_screen == Screen.Countdown)
        {
            long elapsed = NowMs() - _countdownStartMs;
            if (_countdownStartsTrack)
            {
                _countdownValue = Math.Max(0, 2 - (int)(elapsed / 1000));
                if (elapsed >= 2000 && _currentTrack?.Audio != null)
                {
                    _conductor?.Play(_currentTrack.Audio, 0, _save.Settings.Overclock ? 1.25f : 1.0f);
                    _countdownStartsTrack = false;
                    _screen = Screen.Gameplay;
                    _countdownValue = 0;
                    ApplyHaptics(20);
                }
            }
            else
            {
                _countdownValue = Math.Max(0, 3 - (int)(elapsed / 1000));
                if (elapsed >= 3000)
                {
                    _conductor?.Resume();
                    _screen = Screen.Gameplay;
                    _countdownValue = 0;
                }
            }
        }
        else if (_screen == Screen.Calibration) UpdateCalibrationPulse();

        UpdatePreviewLifecycle();
        if (_feedbackUntilMs > 0 && NowMs() > _feedbackUntilMs) _feedback = "";
        QueueRedraw();
    
    }


    private void EnterRuntimeError(string phase, Exception ex)
    {
        _runtimeErrorMessage = phase + ": " + ex.GetType().Name + " — " + ex.Message;
        _screen = Screen.BootError;
        SetProcess(false);
        try
        {
            _conductor?.Stop();
            _musicPlayer.Stop();
            _sfxPlayer.Stop();
            foreach (AudioStreamPlayer preview in _previewPlayers) preview.Stop();
        }
        catch { }
        GD.PushError("BEATFORGE_RUNTIME_FAILURE: " + _runtimeErrorMessage + "\n" + ex);
        QueueRedraw();
    }

    private void DrawBootError()
    {
        DrawRect(new Rect2(0, 0, 440, 960), new Color("#070b18"));
        DrawBrand(54);
        DrawText("FALHA DE INICIALIZAÇÃO", 220, 255, 21, Pink, HorizontalAlignment.Center);
        DrawText("O jogo foi protegido para não fechar em silêncio.", 220, 292, 10, TextMuted, HorizontalAlignment.Center);
        DrawRect(new Rect2(24, 330, 392, 214), Panel);
        string detail = _runtimeErrorMessage.Length > 150 ? _runtimeErrorMessage.Substring(0, 147) + "..." : _runtimeErrorMessage;
        string[] chunks = detail.Split('\n');
        float y = 375;
        foreach (string chunk in chunks)
        {
            DrawText(chunk.Length > 64 ? chunk.Substring(0, 61) + "..." : chunk, 38, y, 9, Colors.White);
            y += 22;
        }
        DrawText("Envie este erro junto com o log da compilação.", 220, 600, 9, TextMuted, HorizontalAlignment.Center);
        DrawText("BEATFORGE 10.0 · GODOT 4.4.1 .NET", 220, 900, 9, Cyan, HorizontalAlignment.Center);
    }
    private void SetupAmbientBackground()
    {
        Shader? shader = GD.Load<Shader>("res://Shaders/aurora_background.gdshader");
        if (shader == null) return;
        _ambientMaterial = new ShaderMaterial { Shader = shader };
        ColorRect background = new()
        {
            Color = Colors.White,
            MouseFilter = MouseFilterEnum.Ignore,
            ZIndex = -100,
            ShowBehindParent = true,
            Material = _ambientMaterial
        };
        AddChild(background);
        background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
    }

    private void LoadAudioAlignment()
    {
        const string path = "res://Assets/AudioAlignment.json";
        if (!FileAccess.FileExists(path)) return;
        FileAccess? file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null) return;
        string json = file.GetAsText();
        file.Close();
        if (!_alignment.LoadJson(json))
            GD.PushWarning("AudioAlignment.json inválido; usando os offsets do chart e da calibração do dispositivo.");
    }

    private double CurrentTrackAlignmentOffsetMs
        => _currentTrack == null ? 0.0 : _alignment.GetOffsetMs(_currentTrack.Meta.TrackId);

    private double EffectiveAudioOffsetMs
        => _save.Settings.UserOffsetMs
            + (_currentTrack?.Chart.Track.AudioOffsetMs ?? 0)
            + CurrentTrackAlignmentOffsetMs;

    private void SetupSpectrumAnalyzer()
    {
        AudioEffectSpectrumAnalyzer analyzer = new();
        analyzer.Set("fft_size", 1); // 512-point FFT: low-latency reactive ambience.
        analyzer.BufferLength = 0.35f;
        int bus = AudioServer.GetBusIndex("Master");
        if (bus < 0) bus = 0;
        AudioServer.AddBusEffect(bus, analyzer);
        int effectIndex = AudioServer.GetBusEffectCount(bus) - 1;
        _spectrumInstance = AudioServer.GetBusEffectInstance(bus, effectIndex) as AudioEffectSpectrumAnalyzerInstance;
    }

    private void SetupJudgmentShader()
    {
        Shader? shader = GD.Load<Shader>("res://Shaders/judgment_line.gdshader");
        if (shader == null) return;
        _judgmentMaterial = new ShaderMaterial { Shader = shader };
        _judgmentFx = new ColorRect
        {
            Color = Colors.White,
            MouseFilter = MouseFilterEnum.Ignore,
            Material = _judgmentMaterial,
            Visible = false,
            ZIndex = 8
        };
        AddChild(_judgmentFx);
    }

    private void UpdateSpectrumReactiveFx()
    {
        if (_spectrumInstance == null) return;
        Vector2 sub = _spectrumInstance.GetMagnitudeForFrequencyRange(20.0f, 150.0f);
        Vector2 mid = _spectrumInstance.GetMagnitudeForFrequencyRange(140.0f, 2400.0f);
        Vector2 high = _spectrumInstance.GetMagnitudeForFrequencyRange(2000.0f, 8000.0f);
        float bass = Math.Clamp((sub.X + sub.Y) * 2.8f, 0.0f, 1.0f);
        float mids = Math.Clamp((mid.X + mid.Y) * 1.8f, 0.0f, 1.0f);
        float treble = Math.Clamp((high.X + high.Y) * 1.4f, 0.0f, 1.0f);
        _energyPulse = Math.Max(_energyPulse * 0.72f, bass);
        if (_judgmentMaterial != null)
        {
            _judgmentMaterial.SetShaderParameter("scan_glow", 0.22f + bass * 0.8f + mids * 0.15f);
            _judgmentMaterial.SetShaderParameter("shock_strength", Math.Max(0.0f, 1.0f - (NowMs() - _shockTimes[(_shockCursor + _shockTimes.Length - 1) % _shockTimes.Length]) / 420.0f));
            _judgmentMaterial.SetShaderParameter("shock_phase", (treble + (NowMs() % 420) / 420.0f) % 1.0f);
        }
    }

    private void LoadCatalog()
    {
        try
        {
            CatalogDocument catalog = _chartParser.LoadCatalog();
            if (catalog.Tracks.Count > _tracks.Length)
                throw new InvalidDataException($"O catálogo contém {catalog.Tracks.Count} faixas, acima do limite runtime de {_tracks.Length}.");

            TrackRuntime[] loadedTracks = new TrackRuntime[catalog.Tracks.Count];
            for (int i = 0; i < catalog.Tracks.Count; i++)
            {
                TrackMeta meta = catalog.Tracks[i];
                if (string.IsNullOrWhiteSpace(meta.TrackId) || string.IsNullOrWhiteSpace(meta.AudioPath)
                    || string.IsNullOrWhiteSpace(meta.ChartPath) || string.IsNullOrWhiteSpace(meta.CoverArt))
                    throw new InvalidDataException($"Metadados incompletos na posição {i} de Assets/Catalog.json.");

                if (!ResourceLoader.Exists(meta.AudioPath))
                    throw new FileNotFoundException($"Áudio referenciado não existe: {meta.AudioPath}");
                if (!ResourceLoader.Exists(meta.ChartPath))
                    throw new FileNotFoundException($"Chart referenciado não existe: {meta.ChartPath}");

                ChartDocument chart = _chartParser.LoadBfChart(meta.ChartPath);
                if (chart.Track.TrackId != meta.TrackId || chart.Track.AudioPath != meta.AudioPath
                    || Math.Abs(chart.Track.DurationMs - meta.DurationMs) > 2)
                    throw new InvalidDataException($"Catálogo e chart não correspondem para {meta.TrackId}.");

                AudioStream? audio = GD.Load<AudioStream>(meta.AudioPath);
                if (audio == null)
                    throw new InvalidDataException($"Godot não conseguiu carregar o áudio: {meta.AudioPath}");
                double audioDurationMs = audio.GetLength() * 1000.0;
                if (audioDurationMs > 0 && Math.Abs(audioDurationMs - meta.DurationMs) > 250.0)
                    throw new InvalidDataException($"Duração do stream carregado diverge do catálogo em {meta.TrackId}: {audioDurationMs:0} ms vs {meta.DurationMs} ms.");

                meta.Favorite = _save.Data.FavoriteTrackIds.Contains(meta.TrackId);
                loadedTracks[i] = new TrackRuntime
                {
                    Meta = meta,
                    Chart = chart,
                    Audio = audio,
                    Cover = GD.Load<Texture2D>(meta.CoverArt)
                };
            }

            Array.Copy(loadedTracks, _tracks, loadedTracks.Length);
            _trackCount = loadedTracks.Length;
            LoadUserLibrary();
        }
        catch (Exception ex)
        {
            _statusMessage = "Falha ao carregar catálogo: " + ex.Message;
            _statusUntilMs = NowMs() + 8000;
            GD.PushError(_statusMessage);
        }
    }

    private void SetupAudioImportDialog()
    {
        _audioFileDialog = new FileDialog
        {
            Title = "Importar música",
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = true,
            ModeOverridesTitle = false,
            Size = new Vector2I(900, 700),
            Filters = new[] { "*.mp3,*.wav,*.ogg;Arquivos de áudio;audio/mpeg,audio/wav,audio/x-wav,audio/ogg,audio/vorbis" }
        };
        _audioFileDialog.FileSelected += OnAudioFileSelected;
        AddChild(_audioFileDialog);
    }

    private void OpenAudioImportDialog()
    {
        if (_importInProgress)
        {
            ShowStatus("Aguarde: uma música já está sendo analisada.");
            return;
        }
        if (_trackCount >= _tracks.Length)
        {
            ShowStatus("Biblioteca cheia. O limite atual é de 16 músicas.");
            return;
        }
        if (_audioFileDialog == null)
        {
            ShowStatus("O seletor de arquivos não foi inicializado.");
            return;
        }
        _audioFileDialog.PopupCenteredRatio(0.92f);
    }

    private void OnAudioFileSelected(string sourcePath)
    {
        if (_importInProgress) return;
        try
        {
            // Godot 4.4+ Android native FileDialog returns a SAF content:// URI.
            // FileAccess can read that URI directly; we immediately copy the bytes into user://.
            byte[] bytes = FileAccess.GetFileAsBytes(sourcePath);
            if (bytes.Length < 128) throw new InvalidDataException("O arquivo está vazio ou não pôde ser lido.");
            if (bytes.Length > 50 * 1024 * 1024) throw new InvalidDataException("O limite de importação é 50 MB por faixa.");
            string format = MusicAnalysisEngine.DetectFormat(bytes);
            string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            string trackId = "local_" + hash[..16];
            for (int i = 0; i < _trackCount; i++)
            {
                if (_tracks[i].Meta.TrackId == trackId)
                {
                    _selectedTrack = i;
                    _showFavoritesOnly = false;
                    _songListPage = Math.Max(0, i / VisibleSongRows);
                    PreviewSelectedTrack();
                    ShowStatus("Essa música já está na biblioteca.");
                    return;
                }
            }

            string title = "Música importada " + (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % 100000).ToString("00000");
            string artist = "Arquivo local";
            string audioPath = $"user://songs/{trackId}.{format}";
            string chartPath = $"user://songs/{trackId}.bfchart";
            string coverPath = "res://Assets/Covers/cover_001.svg";
            _importInProgress = true;
            ShowStatus("Analisando áudio, pulsação e ataques espectrais...");
            _ = Task.Run(() =>
            {
                try
                {
                    MusicAnalysisEngine.ImportResult result = MusicAnalysisEngine.Analyze(
                        bytes, format, title, artist, audioPath, chartPath, coverPath);
                    TrackMeta meta = new()
                    {
                        TrackId = result.TrackId,
                        Title = title,
                        Artist = artist,
                        Bpm = result.Bpm,
                        TempoConfidence = result.TempoConfidence,
                        DurationMs = result.DurationMs,
                        PreviewStartMs = Math.Min(8000, result.DurationMs / 8),
                        AudioPath = audioPath,
                        ChartPath = chartPath,
                        CoverArt = coverPath,
                        Genre = "Importada · análise automática",
                        Favorite = false
                    };
                    _importQueue.Enqueue(new ImportCompletion(bytes, format, meta, result.Chart, null));
                }
                catch (Exception ex)
                {
                    _importQueue.Enqueue(new ImportCompletion(null, null, null, null, ex.Message));
                }
            });
        }
        catch (Exception ex)
        {
            _importInProgress = false;
            ShowStatus("Não foi possível importar: " + ex.Message);
            GD.PushWarning("BEATFORGE import: " + ex);
        }
    }

    private void ProcessImportQueue()
    {
        while (_importQueue.TryDequeue(out ImportCompletion? completion))
        {
            _importInProgress = false;
            if (!string.IsNullOrWhiteSpace(completion.Error))
            {
                ShowStatus("Análise não concluída: " + completion.Error);
                GD.PushWarning("BEATFORGE analysis: " + completion.Error);
                continue;
            }
            try
            {
                if (completion.AudioBytes == null || completion.Meta == null || completion.Chart == null || completion.Extension == null)
                    throw new InvalidDataException("O resultado da análise veio incompleto.");
                if (_trackCount >= _tracks.Length) throw new InvalidOperationException("A biblioteca atingiu o limite de 16 faixas.");

                Directory.CreateDirectory(ProjectSettings.GlobalizePath("user://songs"));
                using (FileAccess audioFile = FileAccess.Open(completion.Meta.AudioPath, FileAccess.ModeFlags.Write)
                    ?? throw new IOException("Não foi possível salvar o áudio importado."))
                    audioFile.StoreBuffer(completion.AudioBytes);
                string chartJson = JsonSerializer.Serialize(completion.Chart, new JsonSerializerOptions { WriteIndented = true });
                using (FileAccess chartFile = FileAccess.Open(completion.Meta.ChartPath, FileAccess.ModeFlags.Write)
                    ?? throw new IOException("Não foi possível salvar o chart gerado."))
                    chartFile.StoreString(chartJson);

                AudioStream? audio = CreateAudioStreamFromBytes(completion.Extension, completion.AudioBytes);
                if (audio == null) throw new InvalidDataException("O Godot não conseguiu abrir o arquivo de áudio após a análise.");
                ChartDocument verifiedChart = _chartParser.LoadBfChart(completion.Meta.ChartPath);
                if (verifiedChart.Track.TrackId != completion.Meta.TrackId
                    || verifiedChart.Track.AudioPath != completion.Meta.AudioPath
                    || Math.Abs(verifiedChart.Track.DurationMs - completion.Meta.DurationMs) > 2)
                    throw new InvalidDataException("O chart gerado não corresponde ao áudio salvo.");

                completion.Meta.Favorite = false;
                _userTrackMetas.Add(completion.Meta);
                try
                {
                    SaveUserLibraryIndex();
                }
                catch
                {
                    _userTrackMetas.RemoveAt(_userTrackMetas.Count - 1);
                    throw;
                }
                _tracks[_trackCount] = new TrackRuntime
                {
                    Meta = completion.Meta,
                    Chart = verifiedChart,
                    Audio = audio,
                    Cover = GD.Load<Texture2D>(completion.Meta.CoverArt)
                };
                _selectedTrack = _trackCount;
                _trackCount++;
                _showFavoritesOnly = false;
                _songListPage = Math.Max(0, (_trackCount - 1) / VisibleSongRows);
                PreviewSelectedTrack();
                ShowStatus($"Importada · {completion.Meta.Bpm:0.0} BPM estimados · confiança {completion.Meta.TempoConfidence:P0} · mapa automático não revisado.");
            }
            catch (Exception ex)
            {
                ShowStatus("Falha ao salvar a música: " + ex.Message);
                GD.PushError("BEATFORGE save imported track: " + ex);
            }
        }
    }

    private static AudioStream? CreateAudioStreamFromBytes(string extension, byte[] bytes)
    {
        return extension.ToLowerInvariant() switch
        {
            "mp3" => AudioStreamMP3.LoadFromBuffer(bytes),
            "wav" => AudioStreamWav.LoadFromBuffer(bytes),
            "ogg" => AudioStreamOggVorbis.LoadFromBuffer(bytes),
            _ => null
        };
    }

    private void LoadUserLibrary()
    {
        const string indexPath = "user://songs/index.json";
        if (!FileAccess.FileExists(indexPath)) return;
        try
        {
            CatalogDocument? library = JsonSerializer.Deserialize<CatalogDocument>(FileAccess.GetFileAsString(indexPath));
            if (library?.Tracks == null) throw new InvalidDataException("Índice da biblioteca local inválido.");
            HashSet<string> loadedIds = new(StringComparer.Ordinal);
            foreach (TrackMeta meta in library.Tracks)
            {
                if (_trackCount >= _tracks.Length)
                {
                    ShowStatus("Limite de 16 músicas atingido; algumas importadas não foram carregadas.");
                    break;
                }
                try
                {
                    if (meta.TrackId.Length != 22 || !meta.TrackId.StartsWith("local_", StringComparison.Ordinal)
                        || !meta.TrackId.AsSpan(6).ToString().All(Uri.IsHexDigit) || !loadedIds.Add(meta.TrackId))
                        throw new InvalidDataException("Identificador da faixa local inválido ou duplicado.");
                    if (!meta.AudioPath.StartsWith($"user://songs/{meta.TrackId}.", StringComparison.Ordinal)
                        || meta.ChartPath != $"user://songs/{meta.TrackId}.bfchart")
                        throw new InvalidDataException("Caminhos da biblioteca local não correspondem ao identificador da música.");
                    if (!FileAccess.FileExists(meta.AudioPath) || !FileAccess.FileExists(meta.ChartPath))
                        throw new FileNotFoundException("Áudio ou chart importado ausente.");
                    string extension = System.IO.Path.GetExtension(meta.AudioPath).TrimStart('.').ToLowerInvariant();
                    byte[] bytes = FileAccess.GetFileAsBytes(meta.AudioPath);
                    AudioStream? audio = CreateAudioStreamFromBytes(extension, bytes);
                    if (audio == null) throw new InvalidDataException("Formato de áudio salvo não reconhecido.");
                    ChartDocument chart = _chartParser.LoadBfChart(meta.ChartPath);
                    if (chart.Track.TrackId != meta.TrackId || chart.Track.AudioPath != meta.AudioPath
                        || Math.Abs(chart.Track.DurationMs - meta.DurationMs) > 2)
                        throw new InvalidDataException("Índice e chart da música importada não correspondem.");
                    double streamDurationMs = audio.GetLength() * 1000.0;
                    if (streamDurationMs > 0 && Math.Abs(streamDurationMs - meta.DurationMs) > 250.0)
                        throw new InvalidDataException("A duração do áudio salvo diverge do índice local.");
                    meta.Favorite = _save.Data.FavoriteTrackIds.Contains(meta.TrackId);
                    _tracks[_trackCount++] = new TrackRuntime
                    {
                        Meta = meta,
                        Chart = chart,
                        Audio = audio,
                        Cover = GD.Load<Texture2D>(meta.CoverArt)
                    };
                    _userTrackMetas.Add(meta);
                }
                catch (Exception ex)
                {
                    GD.PushWarning($"BEATFORGE: música local ignorada ({meta.TrackId}): {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            ShowStatus("Biblioteca local não pôde ser lida: " + ex.Message);
            GD.PushWarning("BEATFORGE user library: " + ex);
        }
    }

    private void SaveUserLibraryIndex()
    {
        string directory = ProjectSettings.GlobalizePath("user://songs");
        Directory.CreateDirectory(directory);
        CatalogDocument library = new() { CatalogVersion = 1, Tracks = _userTrackMetas };
        string json = JsonSerializer.Serialize(library, new JsonSerializerOptions { WriteIndented = true });
        string indexPath = Path.Combine(directory, "index.json");
        string temporaryPath = indexPath + ".tmp";
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, indexPath, overwrite: true);
    }

    private List<int> GetFilteredTrackIndices()
    {
        List<int> indices = new(_trackCount);
        for (int i = 0; i < _trackCount; i++)
            if (!_showFavoritesOnly || _tracks[i].Meta.Favorite) indices.Add(i);
        return indices;
    }

    private void PreviewSelectedTrack()
    {
        if (_trackCount == 0) return;
        TrackRuntime track = _tracks[Math.Clamp(_selectedTrack, 0, _trackCount - 1)];
        if (track.Audio == null) return;

        _previewTween?.Kill();
        int next = 1 - _previewIndex;
        AudioStreamPlayer outgoing = _previewPlayers[_previewIndex];
        AudioStreamPlayer incoming = _previewPlayers[next];
        incoming.Stop();
        incoming.Stream = track.Audio;
        incoming.VolumeDb = -60.0f;
        incoming.PitchScale = 1.0f;
        float startSeconds = Math.Clamp(track.Meta.PreviewStartMs / 1000.0f, 0.0f, Math.Max(0.0f, (float)track.Audio.GetLength() - 0.1f));
        incoming.Play(startSeconds);

        float previewTargetDb = Mathf.LinearToDb(Mathf.Max(0.001f, _save.Settings.MusicVolume * 0.22f));
        _previewTween = CreateTween();
        _previewTween.SetParallel(true);
        _previewTween.TweenProperty(incoming, "volume_db", previewTargetDb, 0.22f);
        _previewTween.TweenProperty(outgoing, "volume_db", -60.0f, 0.18f);
        _previewTween.Chain().TweenCallback(Callable.From(outgoing.Stop));
        _previewIndex = next;
        _previewStopAtMs = NowMs() + 12000;
        _previewFadeStarted = false;
    }

    private void UpdatePreviewLifecycle()
    {
        if (_previewStopAtMs <= 0 || _previewFadeStarted || NowMs() < _previewStopAtMs) return;
        _previewFadeStarted = true;
        _previewStopAtMs = 0;
        AudioStreamPlayer active = _previewPlayers[_previewIndex];
        if (!active.Playing) return;
        _previewTween?.Kill();
        _previewTween = CreateTween();
        _previewTween.TweenProperty(active, "volume_db", -60.0f, 0.35f);
        _previewTween.TweenCallback(Callable.From(active.Stop));
    }

    private void StopPreviews()
    {
        _previewStopAtMs = 0;
        _previewFadeStarted = false;
        _previewTween?.Kill();
        _previewTween = null;
        foreach (AudioStreamPlayer player in _previewPlayers)
        {
            player.Stop();
            player.VolumeDb = -60.0f;
        }
    }

    private void StartSelectedTrack()
    {
        if (_trackCount == 0 || _conductor == null) return;
        _currentTrack = _tracks[_selectedTrack];
        string difficultyName = DifficultyNames[_selectedDifficulty];
        if (!_currentTrack.Chart.Difficulties.TryGetValue(difficultyName, out _currentChart))
        {
            ShowStatus("Dificuldade ausente neste chart.");
            return;
        }
        if (_currentTrack.Audio == null)
        {
            ShowStatus("Arquivo de áudio não carregou.");
            return;
        }

        StopPreviews();
        _judged = new bool[_currentChart.Notes.Count];
        _holdStarted = new bool[_currentChart.Notes.Count];
        for (int i = 0; i < 16; i++)
        {
            _holdIndexByFinger[i] = -1;
            _flickIndexByFinger[i] = -1;
            _slideIndexByFinger[i] = -1;
            _holdNextTickMs[i] = 0;
        }
        _inputRouter.Reset();
        _finishGraceDeadlineMs = 0;
        _notePool.ReleaseAll();
        _nextSpawnIndex = 0;
        _nextMissIndex = 0;
        float scoreMultiplier = _save.Settings.Overclock ? 0.8f : 1.0f;
        _stats = new SessionStats(_currentChart.Notes.Count, scoreMultiplier);
        _conductor.UserOffsetMs = EffectiveAudioOffsetMs;
        _conductor.Stop();
        _countdownStartsTrack = true;
        _countdownStartMs = NowMs();
        _countdownValue = 2;
        _screen = Screen.Countdown;
        _feedback = "";
    }

    private void UpdateGameplay()
    {
        if (_currentTrack == null || _currentChart == null || _stats == null || _conductor == null) return;
        double songMs = _conductor.SongTimeMs;
        const double lookAheadMs = 2050.0;
        List<ChartNote> notes = _currentChart.Notes;
        while (_nextSpawnIndex < notes.Count && notes[_nextSpawnIndex].TimeMs <= songMs + lookAheadMs)
        {
            if (!_judged[_nextSpawnIndex]) _notePool.Rent(_nextSpawnIndex);
            _nextSpawnIndex++;
        }

        // Timeline miss resolution never depends on the render pool or frame rate.
        while (_nextMissIndex < notes.Count && notes[_nextMissIndex].TimeMs < songMs - JudgmentSystem.GoodWindowMs)
        {
            int missed = _nextMissIndex++;
            if (!_judged[missed] && !_holdStarted[missed])
                ResolveNote(missed, _judgment.Evaluate(-JudgmentSystem.GoodWindowMs - 1), true);
        }

        double visualSongMs = songMs + _save.Settings.VisualOffsetMs;
        NotePool.VisualNote[] visuals = _notePool.Items;
        for (int i = 0; i < visuals.Length; i++)
        {
            NotePool.VisualNote visual = visuals[i];
            if (!visual.Active) continue;
            ChartNote note = notes[visual.ChartIndex];
            double deltaMs = note.TimeMs - visualSongMs;
            float speed = 0.42f * _save.Settings.ScrollSpeed;
            visual.Y = JudgmentLineY() - (float)(deltaMs * speed);
            visual.Height = note.Type == "hold" ? Math.Max(22, (float)((note.EndMs - note.TimeMs) * speed)) : 19;
            visual.Alpha = _save.Settings.FadeOut ? Math.Clamp((float)(deltaMs / 430.0), 0.12f, 1.0f) : 1.0f;

            if (_judged[visual.ChartIndex]) visual.Active = false;
        }
        UpdateHolds(songMs);
        if (_stats.Integrity <= 0 && !_save.Settings.NoFail) FinishSong();
        else if (_finishGraceDeadlineMs > 0 && NowMs() >= _finishGraceDeadlineMs) FinishSong();
        // _currentChart is the selected DifficultyChart (notes only).
        // Tempo/analysis metadata belongs to the selected TrackRuntime.Chart document.
        ChartDocument activeDocument = _currentTrack.Chart;
        double beatBpm = activeDocument.Track.Bpm;
        double beatPhaseOffsetMs = activeDocument.Analysis.PhaseOffsetMs;
        _beatPulse = BeatGrid.Pulse(songMs, beatBpm, beatPhaseOffsetMs);
        _beatIndex = BeatGrid.BeatIndex(songMs, beatBpm, beatPhaseOffsetMs);
        _energyPulse = Math.Max(_energyPulse * 0.92f, FindUpcomingAccent(songMs));
    }

    private float FindUpcomingAccent(double songMs)
    {
        if (_currentChart == null) return 0;
        float value = 0;
        List<ChartNote> notes = _currentChart.Notes;
        int end = Math.Min(notes.Count, _nextSpawnIndex + 8);
        for (int i = Math.Max(0, _nextSpawnIndex - 2); i < end; i++)
        {
            double distance = Math.Abs(notes[i].TimeMs - songMs);
            if (distance < 180) value = Math.Max(value, notes[i].Accent * (1.0f - (float)distance / 180.0f));
        }
        return value;
    }

    private void UpdateHolds(double songMs)
    {
        for (int finger = 0; finger < _holdIndexByFinger.Length; finger++)
        {
            int index = _holdIndexByFinger[finger];
            if (index < 0 || _currentChart == null) continue;
            ChartNote note = _currentChart.Notes[index];
            if (songMs >= note.EndMs)
            {
                CompleteHold(finger, false);
                continue;
            }
            while (_holdNextTickMs[finger] > 0 && songMs >= _holdNextTickMs[finger])
            {
                if (_stats != null) _stats.AddHoldTick();
                _holdNextTickMs[finger] += 100.0;
            }
        }
    }

    private void OnLanePressed(int finger, int lane, float x, float y)
    {
        if (_screen != Screen.Gameplay || _currentChart == null || _conductor == null || _stats == null) return;
        if (y < 150 || y > 850) return;
        double now = _conductor.SongTimeMs;
        int index = FindCandidate(lane, now);
        if (index < 0) return;
        ChartNote note = _currentChart.Notes[index];
        double error = now - note.TimeMs;
        JudgmentResult judgement = _judgment.Evaluate(error);

        if (note.Type == "tap")
        {
            ResolveNote(index, judgement, false);
        }
        else if (note.Type == "hold")
        {
            if (Math.Abs(error) <= JudgmentSystem.GoodWindowMs && _holdIndexByFinger[finger] < 0)
            {
                _holdIndexByFinger[finger] = index;
                _holdStarted[index] = true;
                _holdStartJudgment[finger] = judgement;
                _holdNextTickMs[finger] = note.TimeMs + 100.0;
                ShowFeedback("HOLD", LaneColors[note.Lane]);
            }
        }
        else if (note.Type == "flick")
        {
            _flickIndexByFinger[finger] = index;
        }
        else if (note.Type == "slide")
        {
            _slideIndexByFinger[finger] = index;
        }
    }

    private void OnLaneDragged(int finger, int fromLane, int toLane, float dx, float dy)
    {
        if (_screen != Screen.Gameplay || _currentChart == null || _conductor == null) return;
        double now = _conductor.SongTimeMs;
        int flickIndex = _flickIndexByFinger[finger];
        if (flickIndex >= 0)
        {
            ChartNote note = _currentChart.Notes[flickIndex];
            string gesture = Math.Abs(dx) > Math.Abs(dy) ? (dx < 0 ? "left" : "right") : (dy < 0 ? "up" : "down");
            if (string.IsNullOrEmpty(note.Direction) || note.Direction == gesture || note.Direction == "any")
                ResolveNote(flickIndex, _judgment.Evaluate(now - note.TimeMs), false);
            else ResolveNote(flickIndex, _judgment.Evaluate(JudgmentSystem.GoodWindowMs + 1), true);
            _flickIndexByFinger[finger] = -1;
        }

        int slideIndex = _slideIndexByFinger[finger];
        if (slideIndex >= 0 && toLane != fromLane)
        {
            ChartNote note = _currentChart.Notes[slideIndex];
            bool adjacent = Math.Abs(toLane - fromLane) == 1;
            bool directionOk = note.Direction == "any" || note.Direction == "right" && toLane > fromLane || note.Direction == "left" && toLane < fromLane;
            if (adjacent && directionOk) ResolveNote(slideIndex, _judgment.Evaluate(now - note.TimeMs), false);
            _slideIndexByFinger[finger] = -1;
        }
    }

    private void OnLaneReleased(int finger, int lane, float x, float y)
    {
        if ((uint)finger >= _holdIndexByFinger.Length) return;
        if (_screen == Screen.Pause)
        {
            // A pointer released while paused must not auto-complete its hold.
            if (_holdIndexByFinger[finger] >= 0)
            {
                int hold = _holdIndexByFinger[finger];
                _holdIndexByFinger[finger] = -1;
                _holdNextTickMs[finger] = 0;
                ResolveNote(hold, _judgment.Evaluate(JudgmentSystem.GoodWindowMs + 1), true);
            }
            if (_flickIndexByFinger[finger] >= 0)
            {
                int flick = _flickIndexByFinger[finger];
                _flickIndexByFinger[finger] = -1;
                ResolveNote(flick, _judgment.Evaluate(JudgmentSystem.GoodWindowMs + 1), true);
            }
            if (_slideIndexByFinger[finger] >= 0)
            {
                int slide = _slideIndexByFinger[finger];
                _slideIndexByFinger[finger] = -1;
                ResolveNote(slide, _judgment.Evaluate(JudgmentSystem.GoodWindowMs + 1), true);
            }
            return;
        }
        if (_screen != Screen.Gameplay) return;
        if (_holdIndexByFinger[finger] >= 0) CompleteHold(finger, true);
        if (_flickIndexByFinger[finger] >= 0 && _currentChart != null)
        {
            int index = _flickIndexByFinger[finger];
            ResolveNote(index, _judgment.Evaluate(JudgmentSystem.GoodWindowMs + 1), true);
            _flickIndexByFinger[finger] = -1;
        }
        if (_slideIndexByFinger[finger] >= 0 && _currentChart != null)
        {
            int index = _slideIndexByFinger[finger];
            ResolveNote(index, _judgment.Evaluate(JudgmentSystem.GoodWindowMs + 1), true);
            _slideIndexByFinger[finger] = -1;
        }
    }

    private int FindCandidate(int lane, double now)
    {
        if (_currentChart == null) return -1;
        int best = -1;
        double bestDistance = double.MaxValue;
        List<ChartNote> notes = _currentChart.Notes;
        for (int i = Math.Max(0, _nextSpawnIndex - 24); i < notes.Count && notes[i].TimeMs <= now + JudgmentSystem.GoodWindowMs; i++)
        {
            if (_judged[i] || _holdStarted[i]) continue;
            ChartNote note = notes[i];
            int noteLane = _save.Settings.Mirror ? 3 - note.Lane : note.Lane;
            if (noteLane != lane) continue;
            if (note.Type is not ("tap" or "hold" or "flick" or "slide")) continue;
            double distance = Math.Abs(note.TimeMs - now);
            if (distance <= JudgmentSystem.GoodWindowMs && distance < bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }
        return best;
    }

    private void ResolveNote(int index, JudgmentResult result, bool forcedMiss)
    {
        if (_currentChart == null || _stats == null || (uint)index >= _judged.Length || _judged[index]) return;
        if (forcedMiss && result.Tier != JudgmentTier.Miss)
            result = new JudgmentResult(JudgmentTier.Miss, result.ErrorMs, 0, 0);
        _judged[index] = true;
        _holdStarted[index] = false;
        _stats.Apply(result);
        _lastJudgmentErrorMs = result.ErrorMs;
        string label = result.Tier.ToString().ToUpperInvariant();
        _feedbackColor = result.Tier switch
        {
            JudgmentTier.Perfect => Colors.White,
            JudgmentTier.Great => Violet,
            JudgmentTier.Good => Lime,
            _ => Pink
        };
        ShowFeedback(label, _feedbackColor);
        if (result.Tier != JudgmentTier.Miss) PlayHitSfx();
        if (result.Tier == JudgmentTier.Perfect)
        {
            int lane = _currentChart.Notes[index].Lane;
            _shockTimes[_shockCursor] = NowMs();
            _shockLanes[_shockCursor] = lane;
            _shockStrength[_shockCursor] = 1.0f;
            _shockCursor = (_shockCursor + 1) % _shockTimes.Length;
            ApplyHaptics(12);
        }
        ReleaseVisual(index);
    }

    private void CompleteHold(int finger, bool releasedByPlayer)
    {
        int index = _holdIndexByFinger[finger];
        if (index < 0 || _currentChart == null || _conductor == null || _stats == null) return;
        ChartNote note = _currentChart.Notes[index];
        double now = _conductor.SongTimeMs;
        _holdIndexByFinger[finger] = -1;
        _holdNextTickMs[finger] = 0;
        if (releasedByPlayer && now < note.EndMs - JudgmentSystem.GoodWindowMs)
        {
            ResolveNote(index, _judgment.Evaluate(JudgmentSystem.GoodWindowMs + 1), true);
            return;
        }
        _judged[index] = true;
        _holdStarted[index] = false;
        _stats.Apply(_holdStartJudgment[finger]);
        ShowFeedback("HOLD CLEAR", Lime);
        ReleaseVisual(index);
    }

    private void PlayHitSfx()
    {
        AudioStreamPlayer player = _hitPlayers[_hitCursor];
        _hitCursor = (_hitCursor + 1) % _hitPlayers.Length;
        player.Stop();
        player.Play();
    }

    private void ReleaseVisual(int chartIndex)
    {
        NotePool.VisualNote[] visuals = _notePool.Items;
        for (int i = 0; i < visuals.Length; i++)
            if (visuals[i].Active && visuals[i].ChartIndex == chartIndex) visuals[i].Active = false;
    }

    private void ShowFeedback(string text, Color color)
    {
        _feedback = text;
        _feedbackColor = color;
        _feedbackUntilMs = NowMs() + 430;
    }

    private void ShowStatus(string text)
    {
        _statusMessage = text;
        _statusUntilMs = NowMs() + 2600;
    }

    private void PauseGame()
    {
        if (_screen != Screen.Gameplay) return;
        _conductor?.Pause();
        _screen = Screen.Pause;
        ApplyHaptics(18);
    }

    private void StartResumeCountdown()
    {
        _countdownStartsTrack = false;
        _countdownStartMs = NowMs();
        _countdownValue = 3;
        _screen = Screen.Countdown;
    }

    private void OnMusicFinished()
    {
        if (_screen != Screen.Gameplay || _currentChart == null || _conductor == null) return;

        // Do not grade the final note as a miss merely because the MP3 reached EOF.
        // Wait until its full GOOD window has elapsed, including the maximum supported
        // user input offset and a small scheduler margin.
        long lastNoteMs = _currentChart.Notes.Count == 0 ? 0 : _currentChart.Notes[^1].TimeMs;
        double currentSongMs = _conductor.SongTimeMs;
        double remainingJudgmentMs = Math.Max(0.0, lastNoteMs + JudgmentSystem.GoodWindowMs - currentSongMs);
        long safetyMs = (long)Math.Ceiling(Math.Clamp(_conductor.OutputLatencyMs, 0.0, 120.0)) + 100;
        _finishGraceDeadlineMs = NowMs() + (long)Math.Ceiling(remainingJudgmentMs) + safetyMs;
    }

    private void FinishSong()
    {
        if (_screen != Screen.Gameplay || _stats == null || _currentTrack == null) return;
        // Resolve any trailing or integrity-cutoff notes as misses so final
        // accuracy always uses the complete chart denominator.
        for (int i = 0; i < _judged.Length; i++)
        {
            if (!_judged[i]) ResolveNote(i, _judgment.Evaluate(JudgmentSystem.GoodWindowMs + 1), true);
        }
        for (int finger = 0; finger < _holdIndexByFinger.Length; finger++)
        {
            _holdIndexByFinger[finger] = -1;
            _flickIndexByFinger[finger] = -1;
            _slideIndexByFinger[finger] = -1;
            _holdNextTickMs[finger] = 0;
        }
        _conductor?.Stop();
        StopPreviews();
        _screen = Screen.Results;
        _inputRouter.Reset();
        _save.StoreRecord(_currentTrack.Meta.TrackId, DifficultyNames[_selectedDifficulty], new TrackRecord
        {
            BestScore = _stats.Score,
            Accuracy = _stats.Accuracy,
            Rank = _stats.Rank,
            MaxCombo = _stats.MaxCombo
        });
    }

    private void EnterCalibration()
    {
        _calibrationBeat = 0;
        _calibrationDone = false;
        Array.Clear(_calibrationErrors);
        Array.Clear(_calibrationPulseTimes);
        _lastCalibrationPulseMs = 0;
        Array.Clear(_calibrationRecorded);
        _calibrationNextPulseMs = NowMs() + 1200;
        _screen = Screen.Calibration;
        StopPreviews();
    }

    private void UpdateCalibrationPulse()
    {
        long now = NowMs();
        if (_calibrationBeat >= 16 || now < _calibrationNextPulseMs) return;
        // Predict when this cue reaches the speaker: next mix + output latency.
        // The visual pulse uses the same timestamp, so audio and visual references agree.
        double outputDelayMs = (AudioServer.GetTimeToNextMix() + AudioServer.GetOutputLatency()) * 1000.0;
        _lastCalibrationPulseMs = now + (long)Math.Round(Math.Max(0.0, outputDelayMs));
        int pulseSlot = _calibrationBeat;
        if ((uint)pulseSlot < _calibrationPulseTimes.Length)
            _calibrationPulseTimes[pulseSlot] = _lastCalibrationPulseMs;
        _calibrationNextPulseMs += 600;
        if (_calibrationNextPulseMs <= now) _calibrationNextPulseMs = now + 600;
        _calibrationBeat++;
        _sfxPlayer.Stop();
        if (_sfxPlayer.Stream != null) _sfxPlayer.Play();
        ApplyHaptics(12);
    }

    private void CalibrationTap()
    {
        if (_calibrationDone || _calibrationBeat <= 4) return;
        long now = NowMs();
        int slot = -1;
        long bestAbsoluteError = long.MaxValue;
        int latestAvailable = Math.Min(15, _calibrationBeat - 1);
        // Assign each tap to the closest unused pulse, not necessarily the most recent one.
        for (int candidate = 4; candidate <= latestAvailable; candidate++)
        {
            if (_calibrationRecorded[candidate] || _calibrationPulseTimes[candidate] == 0) continue;
            long absoluteError = Math.Abs(now - _calibrationPulseTimes[candidate]);
            if (absoluteError < bestAbsoluteError)
            {
                bestAbsoluteError = absoluteError;
                slot = candidate;
            }
        }
        if (slot < 0 || bestAbsoluteError > 300) return;
        long errorMs = now - _calibrationPulseTimes[slot];
        _calibrationErrors[slot] = errorMs;
        _calibrationRecorded[slot] = true;
        int completed = 0;
        for (int i = 4; i < 16; i++)
            if (_calibrationRecorded[i]) completed++;
        if (completed == 12)
        {
            double medianError = CalibrationMath.Median(_calibrationErrors.Skip(4).Take(12).ToArray());
            _save.Settings.UserOffsetMs = Math.Clamp(medianError, -300.0, 300.0);
            _conductor!.UserOffsetMs = EffectiveAudioOffsetMs;
            _save.Save();
            _calibrationDone = true;
            ShowStatus("Mediana das 12 batidas salva: " + _save.Settings.UserOffsetMs.ToString("+0.0;-0.0;0.0") + " ms");
        }
    }

    private void HandleCalibrationSlider(Vector2 p, bool persist = false)
    {
        bool changed = false;
        if (p.Y >= 620 && p.Y <= 710)
        {
            double ratio = Math.Clamp((p.X - 85.0) / 270.0, 0.0, 1.0);
            _save.Settings.UserOffsetMs = Math.Round(-300.0 + ratio * 600.0, 1);
            _conductor!.UserOffsetMs = EffectiveAudioOffsetMs;
            changed = true;
        }
        else if (p.Y >= 730 && p.Y <= 820)
        {
            double ratio = Math.Clamp((p.X - 85.0) / 270.0, 0.0, 1.0);
            _save.Settings.VisualOffsetMs = Math.Round(-200.0 + ratio * 400.0, 1);
            changed = true;
        }
        if (changed && persist) _save.Save();
    }

    private void ApplyHaptics(int durationMs)
    {
        if (_save.Settings.Haptics) Input.VibrateHandheld(durationMs);
    }

    private void HandleUiTap(Vector2 p)
    {
        switch (_screen)
        {
            case Screen.Title:
                if (p.Y >= 805 && p.X < 220) EnterCalibration();
                else if (p.Y >= 805 && p.X >= 220) _screen = Screen.Settings;
                else { _screen = Screen.SongSelect; PreviewSelectedTrack(); }
                break;
            case Screen.SongSelect:
                HandleSongSelectTap(p);
                break;
            case Screen.Settings:
                HandleSettingsTap(p);
                break;
            case Screen.Calibration:
                if (p.Y > 850)
                {
                    _save.Save();
                    _screen = Screen.SongSelect;
                    PreviewSelectedTrack();
                }
                else if (_calibrationBeat >= 16 && !_calibrationDone && p.Y > 250 && p.Y < 560)
                {
                    EnterCalibration();
                    ShowStatus("Nova sequência de calibração iniciada.");
                }
                else if (p.Y > 250 && p.Y < 560) CalibrationTap();
                else HandleCalibrationSlider(p);
                break;
            case Screen.Pause:
                if (p.Y >= 430 && p.Y < 520) StartResumeCountdown();
                else if (p.Y >= 520 && p.Y < 610) StartSelectedTrack();
                else if (p.Y >= 610 && p.Y < 715) { _conductor?.Stop(); _screen = Screen.SongSelect; PreviewSelectedTrack(); }
                break;
            case Screen.Results:
                if (p.Y > 760 && p.Y < 850) StartSelectedTrack();
                else if (p.Y >= 850) { _screen = Screen.SongSelect; PreviewSelectedTrack(); }
                break;
            case Screen.Gameplay:
                if (p.X > 350 && p.Y < 125) PauseGame();
                break;
        }
    }

    private void HandleSongSelectTap(Vector2 p)
    {
        List<int> filtered = GetFilteredTrackIndices();
        for (int row = 0; row < VisibleSongRows; row++)
        {
            int position = _songListPage * VisibleSongRows + row;
            if (position >= filtered.Count) break;
            int trackIndex = filtered[position];
            float y = 184 + row * 108;
            if (p.Y < y || p.Y > y + 96) continue;
            TrackRuntime track = _tracks[trackIndex];
            if (p.X > 365)
            {
                track.Meta.Favorite = !track.Meta.Favorite;
                if (track.Meta.Favorite) _save.Data.FavoriteTrackIds.Add(track.Meta.TrackId);
                else _save.Data.FavoriteTrackIds.Remove(track.Meta.TrackId);
                _save.Save();
                if (_showFavoritesOnly && !track.Meta.Favorite)
                {
                    List<int> remaining = GetFilteredTrackIndices();
                    _songListPage = Math.Clamp(_songListPage, 0, Math.Max(0, (remaining.Count - 1) / VisibleSongRows));
                    if (remaining.Count > 0 && !remaining.Contains(_selectedTrack)) _selectedTrack = remaining[0];
                }
            }
            else
            {
                _selectedTrack = trackIndex;
                PreviewSelectedTrack();
            }
            return;
        }

        if (p.Y >= 510 && p.Y <= 558)
        {
            if (p.X < 130) _songListPage = Math.Max(0, _songListPage - 1);
            else if (p.X > 310)
            {
                int pageCount = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)VisibleSongRows));
                _songListPage = Math.Min(pageCount - 1, _songListPage + 1);
            }
            return;
        }
        if (p.Y >= 610 && p.Y <= 682)
        {
            _selectedDifficulty = Math.Clamp((int)((p.X - 20) / 101), 0, 3);
            ApplyHaptics(8);
            return;
        }
        if (p.Y >= 146 && p.Y <= 180 && p.X > 275)
        {
            _showFavoritesOnly = !_showFavoritesOnly;
            _songListPage = 0;
            List<int> nowVisible = GetFilteredTrackIndices();
            if (nowVisible.Count > 0 && !nowVisible.Contains(_selectedTrack))
            {
                _selectedTrack = nowVisible[0];
                PreviewSelectedTrack();
            }
            if (_showFavoritesOnly && nowVisible.Count == 0) ShowStatus("Nenhuma faixa favoritada. Toque na estrela de uma música.");
            return;
        }
        if (p.Y >= 710 && p.Y <= 790 && p.X >= 24 && p.X <= 416)
        {
            StartSelectedTrack();
            return;
        }
        if (p.Y >= 850 && p.Y <= 925)
        {
            if (p.X < 145) EnterCalibration();
            else if (p.X < 292) _screen = Screen.Settings;
            else OpenAudioImportDialog();
        }
    }

    private void HandleSettingsTap(Vector2 p)
    {
        if (p.Y > 860) { if (p.X < 220) EnterCalibration(); else { _save.Save(); _screen = Screen.SongSelect; PreviewSelectedTrack(); } return; }
        if (p.Y >= 185 && p.Y < 253)
        {
            _save.Settings.ScrollSpeed = Math.Clamp(_save.Settings.ScrollSpeed + (p.X < 220 ? -0.05f : 0.05f), 1.0f, 2.5f);
        }
        else if (p.Y >= 259 && p.Y < 327) _save.Settings.Mirror = !_save.Settings.Mirror;
        else if (p.Y >= 333 && p.Y < 401) _save.Settings.FadeOut = !_save.Settings.FadeOut;
        else if (p.Y >= 407 && p.Y < 475) _save.Settings.NoFail = !_save.Settings.NoFail;
        else if (p.Y >= 481 && p.Y < 549) _save.Settings.Overclock = !_save.Settings.Overclock;
        else if (p.Y >= 555 && p.Y < 623) _save.Settings.Haptics = !_save.Settings.Haptics;
        else if (p.Y >= 629 && p.Y < 697)
        {
            if (p.X < 220) _save.Settings.MusicVolume = Math.Clamp(_save.Settings.MusicVolume - 0.05f, 0, 1);
            else _save.Settings.MusicVolume = Math.Clamp(_save.Settings.MusicVolume + 0.05f, 0, 1);
            _musicPlayer.VolumeDb = Mathf.LinearToDb(Mathf.Max(0.001f, _save.Settings.MusicVolume));
            foreach (AudioStreamPlayer preview in _previewPlayers) preview.VolumeDb = Mathf.LinearToDb(Mathf.Max(0.001f, _save.Settings.MusicVolume * 0.2f));
        }
        else if (p.Y >= 703 && p.Y < 771)
        {
            if (p.X < 220) _save.Settings.SfxVolume = Math.Clamp(_save.Settings.SfxVolume - 0.05f, 0, 1);
            else _save.Settings.SfxVolume = Math.Clamp(_save.Settings.SfxVolume + 0.05f, 0, 1);
            _sfxPlayer.VolumeDb = Mathf.LinearToDb(Mathf.Max(0.001f, _save.Settings.SfxVolume));
            foreach (AudioStreamPlayer player in _hitPlayers) player.VolumeDb = _sfxPlayer.VolumeDb;
        }
        else if (p.Y >= 777 && p.Y < 860) _save.Settings.NoteTheme = 1 - _save.Settings.NoteTheme;
        _save.Save();
    }

    public override void _Input(InputEvent inputEvent)
    {
        if (_screen == Screen.BootError) return;
        try { HandleInputEvent(inputEvent); }
        catch (Exception ex) { EnterRuntimeError("Falha ao processar o controle", ex); }
    }

    private void HandleInputEvent(InputEvent inputEvent)
    {
        if (inputEvent is InputEventScreenTouch touch)
        {
            Vector2 p = ToDesign(touch.Position);
            if (touch.Pressed)
            {
                if (_screen == Screen.Gameplay && p.X > 350 && p.Y < 125) PauseGame();
                else if (_screen == Screen.Gameplay) _inputRouter.TouchDown(touch.Index, p.X, p.Y);
                else HandleUiTap(p);
            }
            else if (_screen is Screen.Gameplay or Screen.Pause or Screen.Countdown) _inputRouter.TouchUp(touch.Index, p.X, p.Y);
            else if (_screen == Screen.Calibration) HandleCalibrationSlider(p, true);
        }
        else if (inputEvent is InputEventScreenDrag drag)
        {
            Vector2 p = ToDesign(drag.Position);
            if (_screen == Screen.Gameplay) _inputRouter.TouchMove(drag.Index, p.X, p.Y);
            else if (_screen == Screen.Calibration) HandleCalibrationSlider(p);
        }
        else if (inputEvent is InputEventMouseButton mouse && mouse.ButtonIndex == MouseButton.Left)
        {
            Vector2 p = ToDesign(mouse.Position);
            if (mouse.Pressed)
            {
                if (_screen == Screen.Gameplay && p.X > 350 && p.Y < 125) PauseGame();
                else if (_screen == Screen.Gameplay) _inputRouter.TouchDown(0, p.X, p.Y);
                else HandleUiTap(p);
            }
            else if (_screen is Screen.Gameplay or Screen.Pause or Screen.Countdown) _inputRouter.TouchUp(0, p.X, p.Y);
            else if (_screen == Screen.Calibration) HandleCalibrationSlider(p, true);
        }
        else if (inputEvent is InputEventMouseMotion motion)
        {
            Vector2 p = ToDesign(motion.Position);
            if (_screen == Screen.Gameplay) _inputRouter.TouchMove(0, p.X, p.Y);
            else if (_screen == Screen.Calibration) HandleCalibrationSlider(p);
        }
        else if (inputEvent is InputEventKey key && _screen == Screen.Gameplay)
        {
            int lane = key.Keycode switch
            {
                Key.A or Key.Left => 0,
                Key.S or Key.Down => 1,
                Key.K or Key.Up => 2,
                Key.L or Key.Right => 3,
                _ => -1
            };
            if (key.Pressed && !key.Echo)
            {
                if (key.Keycode == Key.Escape) PauseGame();
                else if (lane >= 0) _inputRouter.TouchDown(0, 24 + lane * 98 + 49, 700);
            }
            else if (!key.Pressed && lane >= 0)
            {
                _inputRouter.TouchUp(0, 24 + lane * 98 + 49, 700);
            }
        }
        else if (inputEvent is InputEventKey titleKey && titleKey.Pressed && !titleKey.Echo
            && titleKey.Keycode == Key.Enter && _screen == Screen.Title)
        {
            _screen = Screen.SongSelect;
            PreviewSelectedTrack();
        }
    
    }

    private void UpdateDesignTransform()
    {
        Vector2 viewport = GetViewportRect().Size;
        Vector2 safePosition = Vector2.Zero;
        Vector2 safeSize = viewport;
        if (OS.HasFeature("android"))
        {
            Rect2I safeArea = DisplayServer.GetDisplaySafeArea();
            Vector2I physicalScreen = DisplayServer.ScreenGetSize();
            if (physicalScreen.X > 0 && physicalScreen.Y > 0 && safeArea.Size.X > 0 && safeArea.Size.Y > 0)
            {
                Vector2 pixelScale = new(viewport.X / physicalScreen.X, viewport.Y / physicalScreen.Y);
                safePosition = new Vector2(safeArea.Position.X, safeArea.Position.Y) * pixelScale;
                safeSize = new Vector2(safeArea.Size.X, safeArea.Size.Y) * pixelScale;
            }
        }
        _designScale = Math.Min(safeSize.X / 440.0f, safeSize.Y / 960.0f);
        _designOffset = safePosition + (safeSize - new Vector2(440, 960) * _designScale) * 0.5f;
    }

    private Vector2 ToDesign(Vector2 point)
    {
        // PERF FIX (audit HIGH-3): this used to call UpdateDesignTransform() on every single
        // touch/drag/mouse-motion event. UpdateDesignTransform() queries
        // DisplayServer.GetDisplaySafeArea()/ScreenGetSize() — platform calls that only need
        // to change on resize/rotation, not dozens of times per second during a drag/slide
        // gesture. _Draw() already refreshes _designScale/_designOffset once per rendered
        // frame, so reusing that cached transform here is correct and adds at most one
        // frame of staleness, which is not perceptible and is the standard pattern for this.
        return (point - _designOffset) / Math.Max(0.001f, _designScale);
    }

    private static long NowMs() => (long)Time.GetTicksMsec();

    private static float JudgmentLineY() => 754.0f;

    public override void _Draw()
    {
        UpdateDesignTransform();
        DrawSetTransform(_designOffset, 0, new Vector2(_designScale, _designScale));
        DrawRect(new Rect2(0, 0, 440, 960), Ink);
        DrawAmbient();

        switch (_screen)
        {
            case Screen.Title: DrawTitle(); break;
            case Screen.SongSelect: DrawSongSelect(); break;
            case Screen.Gameplay: DrawGameplay(); break;
            case Screen.Pause: DrawGameplay(); DrawPauseOverlay(); break;
            case Screen.Countdown: DrawGameplay(); DrawCountdown(); break;
            case Screen.Results: DrawResults(); break;
            case Screen.Calibration: DrawCalibration(); break;
            case Screen.Settings: DrawSettings(); break;
            case Screen.BootError: DrawBootError(); break;
        }
        if (_judgmentFx != null)
        {
            _judgmentFx.Visible = _screen == Screen.Gameplay || _screen == Screen.Pause || _screen == Screen.Countdown;
            _judgmentFx.Position = _designOffset + new Vector2(24, JudgmentLineY() - 10) * _designScale;
            _judgmentFx.Size = new Vector2(392, 20) * _designScale;
        }
        if (_statusMessage.Length > 0 && NowMs() < _statusUntilMs)
        {
            DrawRect(new Rect2(22, 22, 396, 62), Panel2);
            DrawText(_statusMessage, 38, 60, 12, Colors.White);
        }
    }

    private void DrawAmbient()
    {
        float pulse = _screen == Screen.Gameplay ? _energyPulse : 0.12f;
        DrawCircle(new Vector2(220, 170), 190 + pulse * 30, new Color(0.10f, 0.32f, 0.60f, 0.08f + pulse * 0.08f));
        DrawCircle(new Vector2(30, 780), 170, new Color(0.30f, 0.12f, 0.56f, 0.08f));
        DrawCircle(new Vector2(420, 570), 190, new Color(0.05f, 0.50f, 0.58f, 0.05f));
        for (int i = 0; i < 16; i++)
        {
            float x = (i * 83 + 19) % 440;
            float y = (i * 137 + 61) % 960;
            DrawCircle(new Vector2(x, y), 1.4f, new Color(0.55f, 0.78f, 1.0f, 0.23f));
        }
    }

    private void DrawTitle()
    {
        DrawBrand(54);
        if (_brandMark != null) DrawTextureRect(_brandMark, new Rect2(184, 230, 72, 72), false);
        DrawText("THE RHYTHM", 220, 380, 15, Cyan, HorizontalAlignment.Center);
        DrawText("IS YOURS", 220, 412, 15, Pink, HorizontalAlignment.Center);
        DrawText("BEAT", 220, 500, 76, Colors.White, HorizontalAlignment.Center);
        DrawText("FORGE", 220, 570, 76, Cyan, HorizontalAlignment.Center);
        DrawRect(new Rect2(66, 615, 308, 2), new Color(Cyan, 0.75f));
        DrawText("TAP INTO THE FREQUENCY", 220, 655, 12, TextMuted, HorizontalAlignment.Center);
        DrawButton(new Rect2(56, 735, 328, 62), "JOGAR", Cyan);
        DrawButton(new Rect2(56, 815, 156, 56), "CALIBRAR", Panel2, Colors.White);
        DrawButton(new Rect2(228, 815, 156, 56), "CONFIG", Panel2, Colors.White);
        DrawText("PORTRAIT RHYTHM EXPERIENCE", 220, 914, 10, TextMuted, HorizontalAlignment.Center);
        DrawText("NATIVE GODOT · C# · DSP", 220, 934, 9, new Color(TextMuted, 0.55f), HorizontalAlignment.Center);
    }

    private void DrawBrand(float y)
    {
        if (_brandMark != null) DrawTextureRect(_brandMark, new Rect2(22, y - 18, 22, 22), false);
        DrawText("BEAT", 50, y, 20, Colors.White);
        DrawText("FORGE", 107, y, 20, Cyan);
        DrawText("/ RHYTHM SYSTEM", 172, y, 9, TextMuted);
        DrawRect(new Rect2(24, y + 15, 392, 1), new Color(Cyan, 0.24f));
    }

    private void DrawSongSelect()
    {
        DrawBrand(52);
        DrawText("SONG SELECT", 24, 128, 30, Colors.White);
        DrawText("ESCOLHA SUA PRÓXIMA SEQUÊNCIA", 24, 153, 10, TextMuted);
        DrawText(_showFavoritesOnly ? "★ FAVORITOS" : "TODAS AS FAIXAS", 416, 171, 9, Cyan, HorizontalAlignment.Right);

        List<int> filtered = GetFilteredTrackIndices();
        int pageCount = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)VisibleSongRows));
        _songListPage = Math.Clamp(_songListPage, 0, pageCount - 1);
        for (int row = 0; row < VisibleSongRows; row++)
        {
            int position = _songListPage * VisibleSongRows + row;
            float y = 184 + row * 108;
            if (position >= filtered.Count)
            {
                DrawRect(new Rect2(22, y, 396, 96), new Color(Panel, 0.54f));
                DrawText("SLOT DISPONÍVEL", 220, y + 54, 10, new Color(TextMuted, 0.55f), HorizontalAlignment.Center);
                continue;
            }
            int i = filtered[position];
            TrackRuntime track = _tracks[i];
            bool selected = i == _selectedTrack;
            DrawRect(new Rect2(22, y, 396, 96), selected ? new Color(0.10f, 0.19f, 0.29f) : Panel);
            DrawRect(new Rect2(22, y, 4, 96), selected ? Cyan : new Color(0.24f, 0.31f, 0.47f));
            DrawCoverMark(new Rect2(38, y + 14, 68, 68), i, track.Cover);
            DrawText(track.Meta.Title.ToUpperInvariant(), 120, y + 36, 15, Colors.White);
            DrawText(track.Meta.Artist, 120, y + 55, 9, TextMuted);
            string bpmText = track.Meta.Bpm > 0 ? track.Meta.Bpm.ToString("0.0") + " BPM" : "BPM A ANALISAR";
            DrawText(bpmText + "  ·  " + FormatDuration(track.Meta.DurationMs), 120, y + 77, 9, Cyan);
            double syncConfidence = _alignment.GetConfidence(track.Meta.TrackId);
            string syncLabel = syncConfidence >= 0.18
                ? "SYNC " + (syncConfidence * 100.0).ToString("0") + "%"
                : "SYNC AUTO · DEVICE CAL";
            DrawText(syncLabel, 120, y + 89, 7, syncConfidence >= 0.18 ? Lime : TextMuted);
            DrawText(track.Meta.Favorite ? "★" : "☆", 395, y + 24, 17, track.Meta.Favorite ? Lime : TextMuted, HorizontalAlignment.Center);
            string diff = DifficultyNames[_selectedDifficulty].ToUpperInvariant();
            TrackRecord record = _save.GetRecord(track.Meta.TrackId, diff);
            string recordText = record.BestScore > 0 ? record.Rank + " / " + record.BestScore.ToString("N0") : "SEM RECORDE";
            DrawText(recordText, 404, y + 83, 7, selected ? Lime : TextMuted, HorizontalAlignment.Right);
            if (selected) DrawText("●", 395, y + 47, 8, Cyan, HorizontalAlignment.Center);
        }
        if (filtered.Count == 0)
            DrawText(_showFavoritesOnly ? "NENHUMA FAVORITA — TOQUE NA ESTRELA DE UMA FAIXA" : "IMPORTAR UMA MÚSICA PARA COMEÇAR", 220, 337, 10, TextMuted, HorizontalAlignment.Center);

        DrawRect(new Rect2(22, 510, 396, 44), Panel2);
        DrawText("‹  ANTERIOR", 105, 538, 9, _songListPage > 0 ? Colors.White : TextMuted, HorizontalAlignment.Center);
        DrawText((Math.Min(_songListPage + 1, pageCount)).ToString() + " / " + pageCount.ToString(), 220, 538, 9, Cyan, HorizontalAlignment.Center);
        DrawText("PRÓXIMA  ›", 335, 538, 9, _songListPage + 1 < pageCount ? Colors.White : TextMuted, HorizontalAlignment.Center);

        DrawText("DIFFICULTY", 24, 592, 11, TextMuted);
        TrackRuntime? selectedTrackForChips = _trackCount > 0 ? _tracks[Math.Clamp(_selectedTrack, 0, _trackCount - 1)] : null;
        for (int i = 0; i < 4; i++)
        {
            Rect2 chip = new(21 + i * 101, 610, 94, 64);
            DrawRect(chip, i == _selectedDifficulty ? new Color(0.13f, 0.32f, 0.40f) : Panel);
            DrawRect(new Rect2(chip.Position.X, chip.Position.Y + 60, chip.Size.X, 4), i == _selectedDifficulty ? LaneColors[i] : new Color(0.23f, 0.28f, 0.39f));
            DrawText(DifficultyNames[i].ToUpperInvariant(), chip.Position.X + 47, 638, 9, i == _selectedDifficulty ? Colors.White : TextMuted, HorizontalAlignment.Center);
            int level = selectedTrackForChips != null && selectedTrackForChips.Chart.Difficulties.TryGetValue(DifficultyNames[i], out DifficultyChart? d)
                ? d.Level : new[] { 2, 5, 9, 12 }[i];
            DrawText("LV " + level, chip.Position.X + 47, 657, 8, TextMuted, HorizontalAlignment.Center);
        }
        DrawButton(new Rect2(24, 710, 392, 76), "▶   INICIAR PARTIDA", Cyan);
        DrawButton(new Rect2(22, 855, 126, 58), "CALIBRAR", Panel2, TextMuted);
        DrawButton(new Rect2(157, 855, 126, 58), "CONFIG", Panel2, TextMuted);
        DrawButton(new Rect2(292, 855, 126, 58), _importInProgress ? "ANALISANDO" : "+ IMPORTAR", _importInProgress ? Panel2 : new Color(0.18f, 0.27f, 0.40f), _importInProgress ? TextMuted : Cyan);
        DrawText("MP3  ·  WAV  ·  OGG  |  ANÁLISE OFFLINE", 220, 936, 8, TextMuted, HorizontalAlignment.Center);
    }

    private void DrawCoverMark(Rect2 rect, int index, Texture2D? cover)
    {
        if (cover != null)
        {
            DrawTextureRect(cover, rect, false);
            return;
        }
        Color a = index % 2 == 0 ? Cyan : Pink;
        Color b = index % 2 == 0 ? Violet : Lime;
        DrawRect(rect, new Color(0.09f, 0.14f, 0.25f));
        DrawCircle(rect.Position + new Vector2(25, 30), 23, new Color(a, 0.19f));
        DrawCircle(rect.Position + new Vector2(54, 52), 26, new Color(b, 0.19f));
        DrawLine(rect.Position + new Vector2(15, 64), rect.Position + new Vector2(66, 18), a, 3.5f, true);
        DrawLine(rect.Position + new Vector2(15, 71), rect.Position + new Vector2(66, 25), b, 1.2f, true);
    }

    private void DrawGameplay()
    {
        if (_currentTrack == null || _currentChart == null || _stats == null) return;
        DrawRect(new Rect2(0, 0, 440, 960), new Color(0.025f, 0.038f, 0.078f));
        DrawText(_currentTrack.Meta.Title.ToUpperInvariant(), 22, 48, 14, Colors.White);
        DrawText(DifficultyNames[_selectedDifficulty].ToUpperInvariant() + "  ·  " + _currentTrack.Meta.Bpm.ToString("0.0") + " BPM", 22, 69, 9, TextMuted);
        double syncConfidence = _alignment.GetConfidence(_currentTrack.Meta.TrackId);
        string syncLabel = syncConfidence >= 0.18
            ? "SYNC " + (syncConfidence * 100.0).ToString("0") + "% · OFFSET " + CurrentTrackAlignmentOffsetMs.ToString("+0;-0;0") + " ms"
            : "SYNC AUTO · CALIBRAÇÃO DO DISPOSITIVO ATIVA";
        DrawText(syncLabel, 22, 91, 8, syncConfidence >= 0.18 ? Lime : TextMuted);
        if (_currentTrack.Chart.Analysis.AutomaticChart && !_currentTrack.Chart.Analysis.ManuallyVerified)
            DrawText("MAPA AUTOMÁTICO · NÃO REVISADO", 22, 107, 8, new Color(TextMuted, 0.9f));
        DrawText(_stats.Score.ToString("00000000"), 220, 125, 25, Colors.White, HorizontalAlignment.Center);
        DrawText("SCORE", 220, 145, 8, TextMuted, HorizontalAlignment.Center);
        DrawText(_stats.Accuracy.ToString("0.00") + "% ACC", 405, 145, 9, Cyan, HorizontalAlignment.Right);
        DrawText(_stats.Combo.ToString() + "×", 220, 207, 43, _stats.Combo > 0 ? Cyan : TextMuted, HorizontalAlignment.Center);
        DrawText("COMBO", 220, 226, 8, TextMuted, HorizontalAlignment.Center);
        DrawRect(new Rect2(22, 250, 396, 8), new Color(0.13f, 0.17f, 0.26f));
        DrawRect(new Rect2(22, 250, 396 * _stats.Integrity / 100.0f, 8), _stats.Integrity > 35 ? Lime : Pink);
        DrawText("INTEGRITY", 24, 244, 8, TextMuted);
        DrawText("Ⅱ", 397, 77, 23, Cyan, HorizontalAlignment.Center);

        const float laneLeft = 24;
        const float laneWidth = 98;
        float lineY = JudgmentLineY();
        for (int lane = 0; lane < 4; lane++)
        {
            float x = laneLeft + lane * laneWidth;
            DrawRect(new Rect2(x, 270, laneWidth - 2, 560), new Color(0.07f, 0.10f, 0.16f, lane % 2 == 0 ? 0.58f : 0.38f));
            DrawRect(new Rect2(x + laneWidth - 2, 270, 1, 560), new Color(0.42f, 0.61f, 0.79f, 0.16f));
            DrawText((lane + 1).ToString("00"), x + 48, 812, 9, new Color(0.54f, 0.63f, 0.78f, 0.65f), HorizontalAlignment.Center);
        }
        DrawRect(new Rect2(24, lineY, 392, 3), new Color(Cyan, 0.9f));
        DrawRect(new Rect2(24, lineY - 5, 392, 1), new Color(Cyan, 0.16f + _beatPulse * 0.20f));
        DrawCircle(new Vector2(220, lineY + 1), 16 + _energyPulse * 13 + _beatPulse * 8,
            new Color(Cyan, 0.06f + _energyPulse * 0.10f + _beatPulse * 0.10f));
        DrawText("BEAT " + ((_beatIndex % 4 + 4) % 4 + 1).ToString(), 220, lineY - 22, 8,
            new Color(Cyan, 0.40f + _beatPulse * 0.55f), HorizontalAlignment.Center);
        for (int shock = 0; shock < _shockTimes.Length; shock++)
        {
            long age = NowMs() - _shockTimes[shock];
            if (age < 0 || age > 420) continue;
            float fade = 1.0f - age / 420.0f;
            int shockLane = _save.Settings.Mirror ? 3 - _shockLanes[shock] : _shockLanes[shock];
            Vector2 center = new(laneLeft + shockLane * laneWidth + laneWidth / 2, lineY + 1);
            float radius = 10 + age * 0.11f;
            DrawCircle(center, radius, new Color(LaneColors[_shockLanes[shock]], fade * _shockStrength[shock]), false, 2.0f, true);
            DrawLine(center + new Vector2(-radius, -4), center + new Vector2(-radius - 7, -11), new Color(Colors.White, fade), 1.2f, true);
            DrawLine(center + new Vector2(radius, -4), center + new Vector2(radius + 7, -11), new Color(Colors.White, fade), 1.2f, true);
        }
        DrawText("JUDGMENT LINE", 220, lineY + 37, 8, TextMuted, HorizontalAlignment.Center);

        NotePool.VisualNote[] visuals = _notePool.Items;
        for (int i = 0; i < visuals.Length; i++)
        {
            NotePool.VisualNote visual = visuals[i];
            if (!visual.Active || visual.ChartIndex >= _currentChart.Notes.Count) continue;
            ChartNote note = _currentChart.Notes[visual.ChartIndex];
            int lane = _save.Settings.Mirror ? 3 - note.Lane : note.Lane;
            float x = laneLeft + lane * laneWidth + 8;
            float width = laneWidth - 18;
            float y = visual.Y;
            Color color = _save.Settings.NoteTheme == 0 ? LaneColors[note.Lane] : (note.Lane % 2 == 0 ? Pink : Lime);
            if (note.Type == "hold")
            {
                float height = Math.Clamp((float)((note.EndMs - note.TimeMs) * 0.42f * _save.Settings.ScrollSpeed), 18, 520);
                float tailY = y - height;
                DrawRect(new Rect2(x + 24, tailY, width - 48, height), new Color(color, 0.20f * visual.Alpha));
                DrawRect(new Rect2(x + 19, y - 2, width - 38, 14), new Color(color, visual.Alpha));
                DrawRect(new Rect2(x + 19, tailY, width - 38, 10), new Color(color, visual.Alpha));
            }
            else
            {
                DrawRect(new Rect2(x, y, width, 17), new Color(color, visual.Alpha));
                DrawRect(new Rect2(x + 4, y + 2, width - 8, 2), new Color(Colors.White, 0.75f * visual.Alpha));
                if (note.Type == "flick") DrawText("↟", x + width / 2, y + 15, 15, Colors.White, HorizontalAlignment.Center);
                else if (note.Type == "slide") DrawText("↗", x + width / 2, y + 15, 14, Colors.White, HorizontalAlignment.Center);
            }
        }

        if (_feedback.Length > 0 && NowMs() < _feedbackUntilMs)
        {
            DrawText(_feedback, 220, 575, 25, _feedbackColor, HorizontalAlignment.Center);
            DrawText(_stats.Accuracy.ToString("0.00") + "%", 220, 601, 10, TextMuted, HorizontalAlignment.Center);
            if (_feedback != "MISS")
            {
                string timing = Math.Abs(_lastJudgmentErrorMs).ToString("0") + " ms  " + (_lastJudgmentErrorMs < 0 ? "EARLY" : "LATE");
                DrawText(timing, 220, 621, 9, _lastJudgmentErrorMs < 0 ? Violet : Pink, HorizontalAlignment.Center);
            }
        }
        double duration = Math.Max(1, _currentTrack.Meta.DurationMs);
        DrawRect(new Rect2(24, 850, 392, 3), new Color(0.15f, 0.20f, 0.30f));
        float progress = Math.Clamp((float)(_conductor?.SongTimeMs ?? 0) / (float)duration, 0, 1);
        DrawRect(new Rect2(24, 850, 392 * progress, 3), Cyan);
        DrawText(FormatDuration((long)(_conductor?.SongTimeMs ?? 0)), 24, 875, 9, TextMuted);
        DrawText(FormatDuration(_currentTrack.Meta.DurationMs), 416, 875, 9, TextMuted, HorizontalAlignment.Right);
    }

    private void DrawPauseOverlay()
    {
        DrawRect(new Rect2(0, 0, 440, 960), new Color(0.01f, 0.02f, 0.05f, 0.82f));
        DrawText("PAUSADO", 220, 370, 36, Colors.White, HorizontalAlignment.Center);
        DrawText("O RITMO ESPERA POR VOCÊ", 220, 400, 10, TextMuted, HorizontalAlignment.Center);
        DrawButton(new Rect2(44, 440, 352, 68), "CONTINUAR", Cyan);
        DrawButton(new Rect2(44, 530, 352, 68), "REINICIAR FAIXA", Panel2, Colors.White);
        DrawButton(new Rect2(44, 620, 352, 68), "VOLTAR AO CATÁLOGO", Panel2, TextMuted);
    }

    private void DrawCountdown()
    {
        DrawRect(new Rect2(0, 0, 440, 960), new Color(0.01f, 0.02f, 0.05f, 0.72f));
        DrawText(_countdownValue > 0 ? _countdownValue.ToString() : "GO!", 220, 500, 92, Cyan, HorizontalAlignment.Center);
        DrawText("PREPARE-SE", 220, 555, 12, Colors.White, HorizontalAlignment.Center);
    }

    private void DrawResults()
    {
        if (_stats == null || _currentTrack == null) return;
        DrawBrand(52);
        DrawText("RESULTS", 24, 132, 32, Colors.White);
        DrawText(_stats.Rank, 220, 270, 82, _stats.Rank.StartsWith('S') ? Cyan : Colors.White, HorizontalAlignment.Center);
        DrawText("FINAL RANK", 220, 298, 9, TextMuted, HorizontalAlignment.Center);
        DrawText(_stats.Score.ToString("N0"), 220, 365, 33, Colors.White, HorizontalAlignment.Center);
        DrawText("SCORE", 220, 389, 9, TextMuted, HorizontalAlignment.Center);
        DrawText(_stats.Accuracy.ToString("0.00") + "% ACCURACY", 220, 430, 17, Cyan, HorizontalAlignment.Center);
        DrawText("MAX COMBO  " + _stats.MaxCombo + "×", 220, 458, 12, TextMuted, HorizontalAlignment.Center);

        DrawRect(new Rect2(24, 488, 392, 112), Panel);
        string[] labels = { "PERFECT", "GREAT", "GOOD", "MISS" };
        int[] values = { _stats.Perfect, _stats.Great, _stats.Good, _stats.Miss };
        Color[] colors = { Colors.White, Violet, Lime, Pink };
        for (int i = 0; i < labels.Length; i++)
        {
            float x = 24 + i * 98.0f + 49;
            DrawText(values[i].ToString(), x, 540, 21, colors[i], HorizontalAlignment.Center);
            DrawText(labels[i], x, 566, 8, TextMuted, HorizontalAlignment.Center);
        }
        DrawText("TIMING DISTRIBUTION", 24, 640, 10, TextMuted);
        DrawRect(new Rect2(24, 656, 392, 105), new Color(0.045f, 0.065f, 0.11f));
        DrawLine(new Vector2(220, 663), new Vector2(220, 752), new Color(Colors.White, 0.35f), 1);
        DrawText("EARLY", 32, 675, 8, Violet);
        DrawText("LATE", 408, 675, 8, Pink, HorizontalAlignment.Right);
        for (int i = 0; i < _stats.TimingSampleCount; i++)
        {
            float x = 220 + Math.Clamp((float)_stats.TimingErrorsMs[i] / 150.0f, -1, 1) * 176;
            float y = 686 + (i % 8) * 8;
            DrawCircle(new Vector2(x, y), 2.4f, _stats.TimingErrorsMs[i] < 0 ? Violet : Pink);
        }
        DrawButton(new Rect2(24, 785, 392, 62), "↻   TENTAR NOVAMENTE", Cyan);
        DrawButton(new Rect2(24, 866, 392, 54), "VOLTAR AO CATÁLOGO", Panel2, TextMuted);
    }

    private void DrawCalibration()
    {
        DrawBrand(52);
        DrawText("AUDIO / VISUAL", 24, 145, 29, Colors.White);
        DrawText("CALIBRAÇÃO DE LATÊNCIA", 24, 173, 10, TextMuted);
        long pulseAge = _lastCalibrationPulseMs == 0 ? long.MaxValue : NowMs() - _lastCalibrationPulseMs;
        float pulse = pulseAge >= 240 ? 0.0f : Math.Clamp(1.0f - pulseAge / 240.0f, 0.0f, 1.0f);
        DrawCircle(new Vector2(220, 435), 78 + pulse * 22, new Color(Cyan, 0.13f + pulse * 0.10f));
        DrawCircle(new Vector2(220, 435), 51 + pulse * 8, new Color(Cyan, 0.28f + pulse * 0.22f));
        DrawCircle(new Vector2(220, 435), 22, Cyan);
        int recordedCount = 0;
        for (int i = 0; i < _calibrationRecorded.Length; i++) if (_calibrationRecorded[i]) recordedCount++;
        DrawText(_calibrationDone ? "12 / 12" : recordedCount.ToString("00") + " / 12", 220, 555, 27, Colors.White, HorizontalAlignment.Center);
        string calibrationPrompt = _calibrationDone ? "MEDIANA DAS 12 BATIDAS SALVA"
            : _calibrationBeat < 4 ? "4 BATIDAS INICIAIS: AQUECIMENTO"
            : _calibrationBeat >= 16 ? "TOQUE PARA REPETIR A CALIBRAÇÃO"
            : "TOQUE NO PULSO VISUAL / SONORO";
        DrawText(calibrationPrompt, 220, 590, 9, TextMuted, HorizontalAlignment.Center);
        DrawText("OFFSET DE ÁUDIO  " + _save.Settings.UserOffsetMs.ToString("+0.0;-0.0;0.0") + " ms", 220, 648, 10, Cyan, HorizontalAlignment.Center);
        DrawRect(new Rect2(85, 666, 270, 5), new Color(Colors.White, 0.22f));
        DrawCircle(new Vector2(85 + (float)((_save.Settings.UserOffsetMs + 300.0) / 600.0 * 270.0), 668), 9, Cyan);
        DrawText("−300 ms", 85, 692, 8, TextMuted);
        DrawText("+300 ms", 355, 692, 8, TextMuted, HorizontalAlignment.Right);
        DrawText("OFFSET VISUAL  " + _save.Settings.VisualOffsetMs.ToString("+0.0;-0.0;0.0") + " ms", 220, 750, 10, Violet, HorizontalAlignment.Center);
        DrawRect(new Rect2(85, 768, 270, 5), new Color(Colors.White, 0.22f));
        DrawCircle(new Vector2(85 + (float)((_save.Settings.VisualOffsetMs + 200.0) / 400.0 * 270.0), 770), 9, Violet);
        DrawText("−200 ms", 85, 795, 8, TextMuted);
        DrawText("+200 ms", 355, 795, 8, TextMuted, HorizontalAlignment.Right);
        DrawText("4 primeiras batidas ignoradas. Mediana das 12 seguintes.", 220, 824, 8, TextMuted, HorizontalAlignment.Center);
        DrawText("Use o mesmo fone que vai utilizar durante as partidas.", 220, 840, 8, TextMuted, HorizontalAlignment.Center);
        DrawButton(new Rect2(24, 866, 392, 54), "VOLTAR", Panel2, TextMuted);
    }

    private void DrawSettings()
    {
        DrawBrand(52);
        DrawText("CONFIGURAÇÕES", 24, 133, 30, Colors.White);
        DrawText("MODIFICADORES E RESPOSTA DO JOGO", 24, 160, 9, TextMuted);
        DrawSettingRow(185, "SCROLL SPEED", _save.Settings.ScrollSpeed.ToString("0.00") + "×", "TOQUE ESQ / DIR PARA AJUSTAR");
        DrawSettingRow(259, "MIRROR", _save.Settings.Mirror ? "ON" : "OFF", "INVERTE A ORDEM DAS PISTAS");
        DrawSettingRow(333, "FADE-OUT", _save.Settings.FadeOut ? "ON" : "OFF", "NOTAS DESAPARECEM PERTO DA LINHA");
        DrawSettingRow(407, "NO FAIL", _save.Settings.NoFail ? "ON" : "OFF", "INTEGRIDADE NÃO ENCERRA A PARTIDA");
        DrawSettingRow(481, "OVERCLOCK", _save.Settings.Overclock ? "1.25×" : "OFF", "VELOCIDADE E PITCH AUMENTADOS · SCORE 0.8×");
        DrawSettingRow(555, "HAPTICS", _save.Settings.Haptics ? "ON" : "OFF", "VIBRAÇÃO EM ACERTOS IMPORTANTES");
        DrawSettingRow(629, "MUSIC VOLUME", Math.Round(_save.Settings.MusicVolume * 100) + "%", "TOQUE ESQ / DIR PARA AJUSTAR");
        DrawSettingRow(703, "SFX VOLUME", Math.Round(_save.Settings.SfxVolume * 100) + "%", "TOQUE ESQ / DIR PARA AJUSTAR");
        DrawSettingRow(777, "NOTE THEME", _save.Settings.NoteTheme == 0 ? "NEON" : "PRISM", "TOQUE PARA ALTERNAR A PALETA");
        DrawButton(new Rect2(24, 866, 190, 54), "CALIBRAR LATÊNCIA", Panel2, Colors.White);
        DrawButton(new Rect2(226, 866, 190, 54), "SALVAR E VOLTAR", Cyan);
    }

    private void DrawSettingRow(float y, string title, string value, string subtitle)
    {
        DrawRect(new Rect2(24, y, 392, 68), Panel);
        DrawText(title, 40, y + 28, 13, Colors.White);
        DrawText(value, 400, y + 30, 15, Cyan, HorizontalAlignment.Right);
        DrawText(subtitle, 40, y + 54, 8, TextMuted);
    }

    private void DrawButton(Rect2 rect, string label, Color fill, Color? textColor = null)
    {
        DrawRect(rect, fill);
        DrawRect(new Rect2(rect.Position.X, rect.Position.Y, rect.Size.X, 2), new Color(Colors.White, 0.22f));
        DrawText(label, rect.Position.X + rect.Size.X / 2, rect.Position.Y + rect.Size.Y / 2 + 5, 13, textColor ?? Ink, HorizontalAlignment.Center);
    }

    private void DrawText(string text, float x, float y, int size, Color color, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        Font? font = ThemeDB.FallbackFont;
        if (font == null) return;
        DrawString(font, new Vector2(x, y), text, align, -1, size, color);
    }

    private static string FormatDuration(long milliseconds)
    {
        long totalSeconds = Math.Max(0, milliseconds / 1000);
        return (totalSeconds / 60).ToString("00") + ":" + (totalSeconds % 60).ToString("00");
    }
}
