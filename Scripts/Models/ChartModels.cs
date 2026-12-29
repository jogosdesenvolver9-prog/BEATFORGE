using System.Text.Json.Serialization;

namespace BeatForge.Models;

public sealed class CatalogDocument
{
    [JsonPropertyName("catalog_version")] public int CatalogVersion { get; set; } = 1;
    [JsonPropertyName("tracks")] public List<TrackMeta> Tracks { get; set; } = new();
}

public sealed class TrackMeta
{
    [JsonPropertyName("track_id")] public string TrackId { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("artist")] public string Artist { get; set; } = "";
    [JsonPropertyName("bpm")] public double Bpm { get; set; }
    [JsonPropertyName("duration_ms")] public long DurationMs { get; set; }
    [JsonPropertyName("preview_start_ms")] public long PreviewStartMs { get; set; }
    [JsonPropertyName("audio_path")] public string AudioPath { get; set; } = "";
    [JsonPropertyName("chart_path")] public string ChartPath { get; set; } = "";
    [JsonPropertyName("cover_art")] public string CoverArt { get; set; } = "";
    [JsonPropertyName("genre")] public string Genre { get; set; } = "";
    [JsonPropertyName("tempo_confidence")] public double TempoConfidence { get; set; }
    [JsonPropertyName("favorite")] public bool Favorite { get; set; }
}

public sealed class ChartDocument
{
    [JsonPropertyName("format")] public string Format { get; set; } = "beatforge.bfchart";
    [JsonPropertyName("format_version")] public int FormatVersion { get; set; } = 1;
    [JsonPropertyName("track")] public ChartTrack Track { get; set; } = new();
    [JsonPropertyName("analysis")] public ChartAnalysis Analysis { get; set; } = new();
    [JsonPropertyName("difficulties")] public Dictionary<string, DifficultyChart> Difficulties { get; set; } = new();
}

public sealed class ChartTrack
{
    [JsonPropertyName("track_id")] public string TrackId { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("artist")] public string Artist { get; set; } = "";
    [JsonPropertyName("bpm")] public double Bpm { get; set; }
    [JsonPropertyName("audio_offset_ms")] public int AudioOffsetMs { get; set; }
    [JsonPropertyName("preview_start_ms")] public long PreviewStartMs { get; set; }
    [JsonPropertyName("duration_ms")] public long DurationMs { get; set; }
    [JsonPropertyName("cover_art")] public string CoverArt { get; set; } = "";
    [JsonPropertyName("audio_path")] public string AudioPath { get; set; } = "";
}

public sealed class ChartAnalysis
{
    [JsonPropertyName("method")] public string Method { get; set; } = "";
    [JsonPropertyName("sample_rate_hz")] public int SampleRateHz { get; set; }
    [JsonPropertyName("automatic_chart")] public bool AutomaticChart { get; set; }
    [JsonPropertyName("manually_verified")] public bool ManuallyVerified { get; set; }
    [JsonPropertyName("tempo_confidence")] public double TempoConfidence { get; set; }
    [JsonPropertyName("phase_offset_ms")] public int PhaseOffsetMs { get; set; }
    [JsonPropertyName("note")] public string Note { get; set; } = "";
}

public sealed class DifficultyChart
{
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("notes")] public List<ChartNote> Notes { get; set; } = new();
}

public sealed class ChartNote
{
    [JsonPropertyName("time_ms")] public long TimeMs { get; set; }
    [JsonPropertyName("lane")] public int Lane { get; set; }
    [JsonPropertyName("type")] public string Type { get; set; } = "tap";
    [JsonPropertyName("end_ms")] public long EndMs { get; set; }
    [JsonPropertyName("direction")] public string Direction { get; set; } = "up";
    [JsonPropertyName("accent")] public float Accent { get; set; } = 0.5f;
}
