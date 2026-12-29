using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using FileAccess = System.IO.FileAccess;

namespace BeatForge.Save;

public sealed class UserSettings
{
    [JsonPropertyName("scroll_speed")] public float ScrollSpeed { get; set; } = 1.0f;
    [JsonPropertyName("mirror")] public bool Mirror { get; set; }
    [JsonPropertyName("fade_out")] public bool FadeOut { get; set; }
    [JsonPropertyName("no_fail")] public bool NoFail { get; set; }
    [JsonPropertyName("overclock")] public bool Overclock { get; set; }
    [JsonPropertyName("user_offset_ms")] public double UserOffsetMs { get; set; }
    [JsonPropertyName("visual_offset_ms")] public double VisualOffsetMs { get; set; }
    [JsonPropertyName("music_volume")] public float MusicVolume { get; set; } = 0.85f;
    [JsonPropertyName("sfx_volume")] public float SfxVolume { get; set; } = 0.75f;
    [JsonPropertyName("haptics")] public bool Haptics { get; set; } = true;
    [JsonPropertyName("note_theme")] public int NoteTheme { get; set; }
}

public sealed class TrackRecord
{
    [JsonPropertyName("best_score")] public long BestScore { get; set; }
    [JsonPropertyName("accuracy")] public float Accuracy { get; set; }
    [JsonPropertyName("rank")] public string Rank { get; set; } = "—";
    [JsonPropertyName("max_combo")] public int MaxCombo { get; set; }
}

public sealed class SaveDocument
{
    [JsonPropertyName("version")] public int Version { get; set; } = 1;
    [JsonPropertyName("settings")] public UserSettings Settings { get; set; } = new();
    [JsonPropertyName("records")] public Dictionary<string, TrackRecord> Records { get; set; } = new();
    [JsonPropertyName("favorite_track_ids")] public List<string> FavoriteTrackIds { get; set; } = new();
}

public sealed class SaveManager
{
    private const string SavePath = "user://beatforge_save_v1.json";
    private const string SettingsPath = "user://settings.cfg";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public SaveDocument Data { get; private set; } = new();
    public UserSettings Settings => Data.Settings;

    public void Load()
    {
        string path = ProjectSettings.GlobalizePath(SavePath);
        string backupPath = path + ".bak";
        Data = new SaveDocument();

        if ((File.Exists(path) || File.Exists(backupPath))
            && (TryLoad(path, out SaveDocument? loaded) || TryLoad(backupPath, out loaded)))
            Data = loaded!;

        NormalizeData();
        LoadSettingsConfig();
        NormalizeData();
    }

    private static bool TryLoad(string path, out SaveDocument? loaded)
    {
        loaded = null;
        if (!File.Exists(path)) return false;
        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            loaded = JsonSerializer.Deserialize<SaveDocument>(json);
            return loaded is { Version: 1 };
        }
        catch
        {
            loaded = null;
            return false;
        }
    }

    private void NormalizeData()
    {
        Data.Settings ??= new UserSettings();
        Data.Records ??= new Dictionary<string, TrackRecord>();
        Data.FavoriteTrackIds ??= new List<string>();
        Data.Settings.ScrollSpeed = Math.Clamp(Data.Settings.ScrollSpeed, 1.0f, 4.0f);
        Data.Settings.UserOffsetMs = Math.Clamp(Data.Settings.UserOffsetMs, -300.0, 300.0);
        Data.Settings.VisualOffsetMs = Math.Clamp(Data.Settings.VisualOffsetMs, -200.0, 200.0);
        Data.Settings.MusicVolume = Math.Clamp(Data.Settings.MusicVolume, 0.0f, 1.0f);
        Data.Settings.SfxVolume = Math.Clamp(Data.Settings.SfxVolume, 0.0f, 1.0f);
        Data.Settings.NoteTheme = Math.Clamp(Data.Settings.NoteTheme, 0, 1);
    }

    public TrackRecord GetRecord(string trackId, string difficulty)
    {
        string key = MakeKey(trackId, difficulty);
        return Data.Records.TryGetValue(key, out TrackRecord? record) ? record : new TrackRecord();
    }

    public bool StoreRecord(string trackId, string difficulty, TrackRecord record)
    {
        string key = MakeKey(trackId, difficulty);
        TrackRecord current = GetRecord(trackId, difficulty);
        bool better = record.BestScore > current.BestScore
            || (record.BestScore == current.BestScore && (record.Accuracy > current.Accuracy || record.MaxCombo > current.MaxCombo));
        if (!better) return false;
        Data.Records[key] = record;
        Save();
        return true;
    }

    public void Save()
    {
        NormalizeData();
        Data.Version = 1;
        string path = ProjectSettings.GlobalizePath(SavePath);
        string? directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory))
            throw new IOException("Não foi possível resolver o diretório do save do BEATFORGE.");

        Directory.CreateDirectory(directory);
        string tempPath = path + ".tmp";
        string backupPath = path + ".bak";
        string json = JsonSerializer.Serialize(Data, Options);

        // Write and flush a sibling temp file first; same-volume rename avoids partial JSON.
        using (FileStream stream = new(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (StreamWriter writer = new(stream, new UTF8Encoding(false)))
        {
            writer.Write(json);
            writer.Flush();
            stream.Flush(true);
        }

        if (File.Exists(path)) File.Copy(path, backupPath, true);
        File.Move(tempPath, path, true);
        SaveSettingsConfig();
    }

    private void LoadSettingsConfig()
    {
        ConfigFile config = new();
        if (config.Load(SettingsPath) != Error.Ok) return;
        Data.Settings.UserOffsetMs = config.GetValue("audio", "offset_ms", Data.Settings.UserOffsetMs).AsDouble();
        Data.Settings.VisualOffsetMs = config.GetValue("visual", "offset_ms", Data.Settings.VisualOffsetMs).AsDouble();
    }

    private void SaveSettingsConfig()
    {
        ConfigFile config = new();
        config.SetValue("audio", "offset_ms", Data.Settings.UserOffsetMs);
        config.SetValue("visual", "offset_ms", Data.Settings.VisualOffsetMs);
        Error error = config.Save(SettingsPath);
        if (error != Error.Ok) throw new IOException($"Não foi possível salvar {SettingsPath}: {error}.");
    }

    private static string MakeKey(string trackId, string difficulty) => trackId + ":" + difficulty;
}
