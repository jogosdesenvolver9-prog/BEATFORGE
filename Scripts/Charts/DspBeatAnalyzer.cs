using BeatForge.Models;
using Godot;

namespace BeatForge.Charts;

/// <summary>Bridge to the native C++ GDExtension analyzer for PCM WAV imports.</summary>
public sealed class DspBeatAnalyzer
{
    public List<ChartNote> AnalyzePcm(float[] samples, int sampleRate)
    {
        if (samples.Length < 2048) throw new InvalidDataException("Áudio PCM curto demais para análise.");
        if (!ClassDB.ClassExists("DspBeatAnalyzer"))
        {
            GD.PushWarning("BeatForgeDSP ausente; usando o analisador PCM C# de fallback (Tap-only).");
            return PcmOnsetFallback.Analyze(samples, sampleRate);
        }

        GodotObject analyzer = ClassDB.Instantiate("DspBeatAnalyzer").AsGodotObject();
        try
        {
            // C# maps Godot's PackedFloat32Array Variant to System.Single[].
            Variant result = analyzer.Call("analyze_pcm", samples, sampleRate);
            Godot.Collections.Array output = result.AsGodotArray();
            List<ChartNote> notes = new(output.Count);
            foreach (Variant item in output)
            {
                Godot.Collections.Dictionary data = item.AsGodotDictionary();
                notes.Add(new ChartNote
                {
                    TimeMs = data["time_ms"].AsInt64(),
                    Lane = Math.Clamp((int)data["lane"].AsInt64(), 0, 3),
                    Type = "tap",
                    EndMs = data["time_ms"].AsInt64(),
                    Accent = (float)data["strength"].AsDouble()
                });
            }
            return notes;
        }
        finally
        {
            analyzer.Free();
        }
    }

    public List<ChartNote> AnalyzePcmWav(string filePath)
    {
        (float[] samples, int sampleRate) = ReadPcm16Wav(filePath);
        return AnalyzePcm(samples, sampleRate);
    }

    private static (float[] Samples, int SampleRate) ReadPcm16Wav(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using BinaryReader reader = new(stream);
        if (new string(reader.ReadChars(4)) != "RIFF") throw new InvalidDataException("WAV inválido: RIFF ausente.");
        reader.ReadInt32();
        if (new string(reader.ReadChars(4)) != "WAVE") throw new InvalidDataException("WAV inválido: WAVE ausente.");
        short channels = 0, bits = 0;
        int sampleRate = 0;
        long dataOffset = -1;
        int dataSize = 0;
        while (stream.Position + 8 <= stream.Length)
        {
            string chunk = new(reader.ReadChars(4));
            int size = reader.ReadInt32();
            long next = stream.Position + size + (size & 1);
            if (chunk == "fmt ")
            {
                short format = reader.ReadInt16();
                channels = reader.ReadInt16();
                sampleRate = reader.ReadInt32();
                reader.ReadInt32(); reader.ReadInt16(); bits = reader.ReadInt16();
                if (format != 1 || bits != 16) throw new NotSupportedException("Importação WAV requer PCM linear 16-bit.");
            }
            else if (chunk == "data") { dataOffset = stream.Position; dataSize = size; break; }
            stream.Position = Math.Min(next, stream.Length);
        }
        if (dataOffset < 0 || channels < 1 || sampleRate < 1) throw new InvalidDataException("WAV sem dados PCM ou cabeçalho incompleto.");
        int frameCount = dataSize / (channels * 2);
        float[] mono = new float[frameCount];
        stream.Position = dataOffset;
        for (int i = 0; i < frameCount; i++)
        {
            int sum = 0;
            for (int ch = 0; ch < channels; ch++) sum += reader.ReadInt16();
            mono[i] = sum / (float)(channels * 32768.0);
        }
        return (mono, sampleRate);
    }
}
