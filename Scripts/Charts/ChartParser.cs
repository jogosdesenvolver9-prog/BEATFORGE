using System.Globalization;
using System.Text.Json;
using BeatForge.Models;
using Godot;
using FileAccess = Godot.FileAccess;

namespace BeatForge.Charts;

public sealed class ChartParser
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public CatalogDocument LoadCatalog(string path = "res://Assets/Catalog.json")
    {
        string json = FileAccess.GetFileAsString(path);
        CatalogDocument? catalog = JsonSerializer.Deserialize<CatalogDocument>(json, JsonOptions);
        if (catalog == null || catalog.Tracks == null || catalog.Tracks.Count == 0)
            throw new InvalidDataException($"Catálogo vazio ou inválido: {path}");
        ValidateAssetManifest(catalog);
        return catalog;
    }


    private static void ValidateAssetManifest(CatalogDocument catalog)
    {
        const string manifestPath = "res://ASSET_MANIFEST.json";
        string manifestJson = FileAccess.GetFileAsString(manifestPath);
        using JsonDocument document = JsonDocument.Parse(manifestJson);
        JsonElement root = document.RootElement;
        if (!root.TryGetProperty("asset_manifest_version", out JsonElement version) || version.GetInt32() != 1)
            throw new InvalidDataException("ASSET_MANIFEST.json: versão ausente ou incompatível.");
        if (!root.TryGetProperty("tracks", out JsonElement tracks) || tracks.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("ASSET_MANIFEST.json: campo tracks ausente ou inválido.");

        Dictionary<string, JsonElement> manifestById = new(StringComparer.Ordinal);
        foreach (JsonElement entry in tracks.EnumerateArray())
        {
            string id = entry.GetProperty("track_id").GetString() ?? string.Empty;
            if (id.Length == 0 || !manifestById.TryAdd(id, entry))
                throw new InvalidDataException($"ASSET_MANIFEST.json: track_id vazio ou duplicado ({id}).");
            string asset = entry.GetProperty("asset").GetString() ?? string.Empty;
            string resourcePath = entry.GetProperty("resource_path").GetString() ?? string.Empty;
            string expectedResourcePath = "res://" + asset.Replace('\\', '/');
            if (!string.Equals(resourcePath, expectedResourcePath, StringComparison.Ordinal))
                throw new InvalidDataException($"ASSET_MANIFEST.json: resource_path incorreto para {id}.");
        }

        if (manifestById.Count != catalog.Tracks.Count)
            throw new InvalidDataException("ASSET_MANIFEST.json e Assets/Catalog.json têm quantidades diferentes de faixas.");

        foreach (TrackMeta meta in catalog.Tracks)
        {
            if (!manifestById.TryGetValue(meta.TrackId, out JsonElement asset))
                throw new InvalidDataException($"ASSET_MANIFEST.json não contém {meta.TrackId}.");
            string expectedPath = asset.GetProperty("resource_path").GetString() ?? string.Empty;
            long expectedDuration = asset.GetProperty("duration_ms").GetInt64();
            if (!string.Equals(meta.AudioPath, expectedPath, StringComparison.Ordinal))
                throw new InvalidDataException($"Assets/Catalog.json aponta {meta.TrackId} para um áudio diferente do manifesto.");
            if (Math.Abs(meta.DurationMs - expectedDuration) > 2)
                throw new InvalidDataException($"Duração do catálogo diverge do manifesto para {meta.TrackId}.");
        }
    }

    public ChartDocument LoadBfChart(string path)
    {
        string json = FileAccess.GetFileAsString(path);
        ChartDocument? chart = JsonSerializer.Deserialize<ChartDocument>(json, JsonOptions);
        if (chart == null || chart.Format != "beatforge.bfchart" || chart.FormatVersion != 1)
            throw new InvalidDataException($"Arquivo .bfchart inválido ou versão incompatível: {path}");
        if (chart.Track == null || chart.Difficulties == null || chart.Track.DurationMs <= 0 || chart.Difficulties.Count == 0)
            throw new InvalidDataException($"{path}: duração, metadados da faixa ou lista de dificuldades inválida.");

        foreach (KeyValuePair<string, DifficultyChart> entry in chart.Difficulties)
        {
            DifficultyChart difficulty = entry.Value;
            if (difficulty?.Notes == null || difficulty.Notes.Count == 0)
                throw new InvalidDataException($"{path} [{entry.Key}]: dificuldade vazia ou sem lista de notas.");
            long previousTime = -1;
            long latestJudgableEnd = 0;
            Dictionary<int, long> lastTimeByLane = new();
            Dictionary<int, long> lastHoldEndByLane = new();
            foreach (ChartNote note in difficulty.Notes)
            {
                if (note == null)
                    throw new InvalidDataException($"{path} [{entry.Key}]: nota nula no chart.");
                if (note.Lane < 0 || note.Lane > 3)
                    throw new InvalidDataException($"{path} [{entry.Key}]: lane {note.Lane} fora de 0-3.");
                if (note.TimeMs < 0 || note.TimeMs > chart.Track.DurationMs)
                    throw new InvalidDataException($"{path} [{entry.Key}]: nota em {note.TimeMs} ms fora da duração da faixa.");
                if (note.TimeMs < previousTime)
                    throw new InvalidDataException($"{path} [{entry.Key}]: notes fora de ordem temporal.");

                note.Type = NormalizeType(note.Type);
                if (note.EndMs < note.TimeMs || (note.Type == "hold" && note.EndMs <= note.TimeMs))
                    throw new InvalidDataException($"{path} [{entry.Key}]: end_ms inválido para nota {note.TimeMs}.");
                if (note.EndMs > chart.Track.DurationMs)
                    throw new InvalidDataException($"{path} [{entry.Key}]: fim de nota ultrapassa a duração da faixa.");
                if (lastHoldEndByLane.TryGetValue(note.Lane, out long activeHoldEnd) && note.TimeMs < activeHoldEnd)
                    throw new InvalidDataException($"{path} [{entry.Key}]: nota sobrepõe um hold ativo na lane {note.Lane}.");
                if (note.Type == "flick" && note.Direction is not ("up" or "down" or "left" or "right" or "any"))
                    throw new InvalidDataException($"{path} [{entry.Key}]: direção de flick inválida ({note.Direction}).");
                if (note.Type == "slide" && note.Direction is not ("left" or "right" or "any"))
                    throw new InvalidDataException($"{path} [{entry.Key}]: direção de slide inválida ({note.Direction}).");
                if (lastTimeByLane.TryGetValue(note.Lane, out long lastTime) && lastTime == note.TimeMs)
                    throw new InvalidDataException($"{path} [{entry.Key}]: notas duplicadas na lane {note.Lane} em {note.TimeMs} ms.");
                if (note.Type == "hold")
                {
                    lastHoldEndByLane[note.Lane] = note.EndMs;
                }
                latestJudgableEnd = Math.Max(latestJudgableEnd, note.Type == "hold" ? note.EndMs : note.TimeMs);
                lastTimeByLane[note.Lane] = note.TimeMs;
                previousTime = note.TimeMs;
            }
            if (chart.Track.DurationMs - latestJudgableEnd < 130)
                throw new InvalidDataException($"{path} [{entry.Key}]: margem final inferior à janela GOOD de 130 ms.");
        }
        return chart;
    }

    public DifficultyChart ImportOsuMania(string text, int targetLanes = 4)
    {
        int mode = 0;
        int keyCount = 4;
        bool inDifficulty = false;
        bool inHitObjects = false;
        List<ChartNote> notes = new();

        using StringReader reader = new(text);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            line = line.Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (line.StartsWith("[", StringComparison.Ordinal))
            {
                inDifficulty = line.Equals("[Difficulty]", StringComparison.OrdinalIgnoreCase);
                inHitObjects = line.Equals("[HitObjects]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (inDifficulty && line.StartsWith("CircleSize:", StringComparison.OrdinalIgnoreCase))
                int.TryParse(line[(line.IndexOf(':') + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out keyCount);
            if (!inHitObjects && line.StartsWith("Mode:", StringComparison.OrdinalIgnoreCase))
                int.TryParse(line[(line.IndexOf(':') + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out mode);

            if (!inHitObjects) continue;
            string[] parts = line.Split(',');
            if (parts.Length < 5) continue;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x)) continue;
            if (!long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long timeMs)) continue;
            if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int typeBits)) continue;
            int lane = Math.Clamp((int)(x / 512.0 * Math.Max(1, keyCount)), 0, Math.Max(0, keyCount - 1));
            lane = Math.Clamp((int)Math.Round(lane * (targetLanes - 1.0) / Math.Max(1, keyCount - 1)), 0, targetLanes - 1);
            ChartNote note = new() { TimeMs = timeMs, Lane = lane, Type = "tap", EndMs = timeMs };
            if ((typeBits & 128) != 0 && parts.Length >= 6)
            {
                string endToken = parts[5].Split(':')[0];
                if (long.TryParse(endToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out long endMs))
                {
                    note.Type = "hold";
                    note.EndMs = Math.Max(timeMs, endMs);
                }
            }
            notes.Add(note);
        }

        if (mode != 3) throw new InvalidDataException("O arquivo .osu não está no modo osu!mania (Mode: 3).");
        if (keyCount < 1) throw new InvalidDataException("CircleSize inválido no arquivo .osu.");
        notes.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));
        return new DifficultyChart { Level = 5, Notes = notes };
    }

    private static string NormalizeType(string? type)
    {
        if (string.IsNullOrWhiteSpace(type))
            throw new InvalidDataException("Tipo de nota vazio ou nulo.");
        string value = type.Trim().ToLowerInvariant();
        if (value is "tap" or "hold" or "flick" or "slide") return value;
        throw new InvalidDataException($"Tipo de nota desconhecido: '{type}'. O chart não será convertido silenciosamente em tap.");
    }
}
