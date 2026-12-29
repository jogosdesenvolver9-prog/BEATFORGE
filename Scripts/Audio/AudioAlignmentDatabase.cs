using System.Text.Json;

namespace BeatForge.Audio;

public sealed record AudioAlignmentEntry(
    double OffsetMs,
    double Confidence,
    double MatchRate,
    double P95ResidualMs,
    int MatchedEvents,
    double EstimatedBpm);

/// <summary>
/// Per-track phase corrections measured against the bundled audio. The original
/// .bfchart and MP3 files remain unchanged; weak matches always fall back to 0 ms.
/// </summary>
public sealed class AudioAlignmentDatabase
{
    private readonly Dictionary<string, AudioAlignmentEntry> _entries = new(StringComparer.Ordinal);

    public bool LoadJson(string json)
    {
        _entries.Clear();
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement tracks = document.RootElement.GetProperty("tracks");
            foreach (JsonProperty track in tracks.EnumerateObject())
            {
                JsonElement value = track.Value;
                int matched = value.TryGetProperty("matched_events", out JsonElement node)
                    && node.TryGetInt32(out int count) ? Math.Max(0, count) : 0;
                _entries[track.Name] = new AudioAlignmentEntry(
                    Math.Clamp(ReadFinite(value, "audio_offset_ms"), -120.0, 120.0),
                    Math.Clamp(ReadFinite(value, "confidence"), 0.0, 1.0),
                    Math.Clamp(ReadFinite(value, "match_rate"), 0.0, 1.0),
                    Math.Max(0.0, ReadFinite(value, "p95_residual_ms")),
                    matched,
                    Math.Clamp(ReadFinite(value, "estimated_bpm"), 0.0, 300.0));
            }
            return true;
        }
        catch (JsonException) { _entries.Clear(); return false; }
        catch (InvalidOperationException) { _entries.Clear(); return false; }
        catch (KeyNotFoundException) { _entries.Clear(); return false; }
    }

    public double GetOffsetMs(string trackId)
        => _entries.TryGetValue(trackId, out AudioAlignmentEntry? entry) && entry.Confidence >= 0.18
            ? entry.OffsetMs : 0.0;

    public double GetConfidence(string trackId)
        => _entries.TryGetValue(trackId, out AudioAlignmentEntry? entry) ? entry.Confidence : 0.0;

    public bool TryGet(string trackId, out AudioAlignmentEntry? entry)
        => _entries.TryGetValue(trackId, out entry);

    private static double ReadFinite(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out JsonElement value) || !value.TryGetDouble(out double number))
            return 0.0;
        return double.IsFinite(number) ? number : 0.0;
    }
}
