using System.Text.Json;
using BeatForge.Models;

namespace BeatForge.Charts;

/// <summary>Builds four ergonomic density tiers from the C++ analyzer onset output.</summary>
public sealed class ChartAutoBuilder
{
    public ChartDocument Build(ChartTrack metadata, IReadOnlyList<ChartNote> detectedOnsets)
    {
        if (detectedOnsets.Count == 0) throw new InvalidDataException("O analisador não encontrou transientes suficientes para criar um chart.");
        List<ChartNote> ordered = detectedOnsets
            .Where(n => n.TimeMs >= 0 && n.TimeMs <= metadata.DurationMs)
            .OrderBy(n => n.TimeMs)
            .ToList();

        List<ChartNote> easy = new();
        List<ChartNote> normal = new();
        List<ChartNote> hard = new();
        List<ChartNote> forge = new();
        long lastEasy = -1000, lastNormal = -1000, lastHard = -1000, lastForge = -1000;

        for (int i = 0; i < ordered.Count; i++)
        {
            ChartNote note = CloneTap(ordered[i]);
            if (i % 3 == 0 && note.TimeMs - lastEasy >= 280) { easy.Add(note); lastEasy = note.TimeMs; }
            if (i % 2 == 0 && note.TimeMs - lastNormal >= 155) { normal.Add(CloneTap(note)); lastNormal = note.TimeMs; }
            if (note.Accent >= 0.12f && note.TimeMs - lastHard >= 110) { hard.Add(CloneTap(note)); lastHard = note.TimeMs; }
            if (note.TimeMs - lastForge >= 92) { forge.Add(CloneTap(note)); lastForge = note.TimeMs; }
        }

        return new ChartDocument
        {
            Format = "beatforge.bfchart",
            FormatVersion = 1,
            Track = metadata,
            Analysis = new ChartAnalysis
            {
                Method = "native C++ 2048-point FFT spectral flux + onset peak picking",
                SampleRateHz = 0,
                AutomaticChart = true,
                ManuallyVerified = false,
                Note = "Automatic chart generated from PCM. Review timing and lanes before competitive release."
            },
            Difficulties = new Dictionary<string, DifficultyChart>
            {
                ["Easy"] = new() { Level = 2, Notes = easy },
                ["Normal"] = new() { Level = 5, Notes = normal },
                ["Hard"] = new() { Level = 9, Notes = hard },
                ["Forge"] = new() { Level = 12, Notes = forge }
            }
        };
    }

    public void Save(ChartDocument chart, string absolutePath)
    {
        string json = JsonSerializer.Serialize(chart, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(absolutePath, json);
    }

    private static ChartNote CloneTap(ChartNote note) => new()
    {
        TimeMs = note.TimeMs,
        Lane = Math.Clamp(note.Lane, 0, 3),
        Type = "tap",
        EndMs = note.TimeMs,
        Direction = "up",
        Accent = Math.Clamp(note.Accent, 0.0f, 1.0f)
    };
}
