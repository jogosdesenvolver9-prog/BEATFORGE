using System.Text;
using BeatForge.Import;
using Xunit;

namespace BeatForge.Tests;

public sealed class MusicImportTests
{
    private static readonly (string File, long DurationMs)[] Fixtures =
    {
        ("imported_001.mp3", 45140),
        ("imported_002.mp3", 26331),
        ("imported_003.mp3", 32444)
    };

    [Theory]
    [MemberData(nameof(ImportedTracks))]
    public void Mp3Import_DecodesAnalyzesAndBuildsFourPlayableDifficultyMaps(string fileName, long expectedDurationMs)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName);
        Assert.True(File.Exists(path), $"Fixture ausente: {path}");
        byte[] bytes = File.ReadAllBytes(path);
        Assert.Equal("mp3", MusicAnalysisEngine.DetectFormat(bytes));

        MusicAnalysisEngine.ImportResult result = MusicAnalysisEngine.Analyze(
            bytes, "mp3", fileName, "Test fixture",
            "user://songs/test.mp3", "user://songs/test.bfchart",
            "res://Assets/Covers/cover_001.svg");

        Assert.InRange(Math.Abs(result.DurationMs - expectedDurationMs), 0, 600);
        Assert.InRange(result.Bpm, 40.0, 240.0);
        Assert.InRange(result.TempoConfidence, 0.0, 1.0);
        Assert.Equal(22, result.TrackId.Length);
        Assert.Equal(64, result.Sha256.Length);
        Assert.True(result.Chart.Analysis.AutomaticChart);
        Assert.False(result.Chart.Analysis.ManuallyVerified);
        Assert.Equal(result.TempoConfidence, result.Chart.Analysis.TempoConfidence, 8);
        Assert.Equal(result.TrackId, result.Chart.Track.TrackId);

        foreach (string name in new[] { "Easy", "Normal", "Hard", "Forge" })
        {
            Assert.True(result.Chart.Difficulties.TryGetValue(name, out var difficulty));
            Assert.NotNull(difficulty);
            Assert.NotEmpty(difficulty!.Notes);
            Assert.Equal(difficulty.Notes.OrderBy(n => n.TimeMs).ThenBy(n => n.Lane).ToArray(), difficulty.Notes.ToArray());
            Assert.All(difficulty.Notes, note =>
            {
                Assert.InRange(note.Lane, 0, 3);
                Assert.Equal("tap", note.Type);
                Assert.InRange(note.TimeMs, 0, result.DurationMs - 130);
            });
            Assert.Equal(4, difficulty.Notes.Select(n => n.Lane).Distinct().Count());
        }
    }


    [Theory]
    [InlineData(1, 16, "wav")]
    [InlineData(3, 32, "wav")]
    public void WavImport_DecodesPcmAndFloatWaveforms(int encoding, int bits, string format)
    {
        byte[] bytes = BuildClickWave(encoding, bits);
        Assert.Equal(format, MusicAnalysisEngine.DetectFormat(bytes));

        MusicAnalysisEngine.ImportResult result = MusicAnalysisEngine.Analyze(
            bytes, format, "Synthetic clicks", "Test",
            "user://songs/synthetic.wav", "user://songs/synthetic.bfchart",
            "res://Assets/Covers/cover_001.svg");

        Assert.InRange(Math.Abs(result.DurationMs - 6000), 0, 3);
        Assert.Equal(4, result.Chart.Difficulties.Count);
        Assert.All(result.Chart.Difficulties.Values, difficulty => Assert.NotEmpty(difficulty.Notes));
    }

    [Fact]
    public void OggVorbisImport_DecodesAndCreatesPlayableCharts()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "rhythm_test.ogg");
        Assert.True(File.Exists(path), $"Fixture ausente: {path}");
        byte[] bytes = File.ReadAllBytes(path);
        Assert.Equal("ogg", MusicAnalysisEngine.DetectFormat(bytes));

        MusicAnalysisEngine.ImportResult result = MusicAnalysisEngine.Analyze(
            bytes, "ogg", "Vorbis clicks", "Test",
            "user://songs/synthetic.ogg", "user://songs/synthetic.bfchart",
            "res://Assets/Covers/cover_001.svg");

        Assert.InRange(Math.Abs(result.DurationMs - 6000), 0, 100);
        Assert.Equal(4, result.Chart.Difficulties.Count);
        Assert.All(result.Chart.Difficulties.Values, difficulty => Assert.NotEmpty(difficulty.Notes));
    }

    private static byte[] BuildClickWave(int encoding, int bits)
    {
        const int sampleRate = 22050;
        const int frames = sampleRate * 6;
        const int channels = 1;
        int bytesPerSample = bits / 8;
        int dataLength = frames * channels * bytesPerSample;
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataLength);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((ushort)encoding);
        writer.Write((ushort)channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * bytesPerSample);
        writer.Write((ushort)(channels * bytesPerSample));
        writer.Write((ushort)bits);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataLength);
        for (int i = 0; i < frames; i++)
        {
            double time = i / (double)sampleRate;
            double pulseTime = time % 0.25;
            float sample = pulseTime < 0.055
                ? (float)(0.48 * Math.Sin(2.0 * Math.PI * 880.0 * time))
                : 0.0f;
            if (encoding == 3) writer.Write(sample);
            else writer.Write((short)Math.Clamp((int)Math.Round(sample * 32767.0), short.MinValue, short.MaxValue));
        }
        writer.Flush();
        return stream.ToArray();
    }

    public static IEnumerable<object[]> ImportedTracks()
    {
        foreach (var fixture in Fixtures)
            yield return new object[] { fixture.File, fixture.DurationMs };
    }

    [Fact]
    public void DetectFormat_RejectsUnknownAndTruncatedData()
    {
        Assert.Throws<InvalidDataException>(() => MusicAnalysisEngine.DetectFormat(new byte[16]));
        Assert.Throws<InvalidDataException>(() => MusicAnalysisEngine.Analyze(
            new byte[16], "mp3", "bad", "bad", "user://bad.mp3", "user://bad.bfchart", ""));
    }
}
