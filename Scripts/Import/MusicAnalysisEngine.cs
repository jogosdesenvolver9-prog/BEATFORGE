using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using BeatForge.Charts;
using BeatForge.Models;
using NLayer;
using NVorbis;

namespace BeatForge.Import;

/// <summary>
/// Offline, deterministic music analysis. It decodes MP3/OGG/PCM-WAV to mono 22.05 kHz,
/// estimates onset times from spectral flux, estimates a tempo/phase hypothesis, and
/// builds playable tap charts. Results are explicitly marked automatic/unverified.
/// </summary>
public static class MusicAnalysisEngine
{
    public const int AnalysisSampleRate = 22050;
    private const int FftSize = 2048;
    private const int HopSize = 256;
    private const int MaxDurationSeconds = 8 * 60;

    private readonly record struct BandEnergy(float B0, float B1, float B2, float B3)
    {
        public float this[int index] => index switch
        {
            0 => B0, 1 => B1, 2 => B2, 3 => B3, _ => 0.0f
        };
    }

    private sealed record Event(int Frame, int TimeMs, float Strength, BandEnergy Bands);
    private sealed record Analysis(List<Event> Events, double Bpm, double Confidence, int PhaseMs, int SampleCount);

    public sealed record ImportResult(string TrackId, long DurationMs, double Bpm, double TempoConfidence,
        int AudioOffsetMs, ChartDocument Chart, string Sha256, int SourceSampleRate, string Format);

    public static ImportResult Analyze(byte[] data, string format, string title, string artist,
        string audioPath, string chartPath, string coverPath, CancellationToken cancellationToken = default)
    {
        if (data == null || data.Length < 128) throw new InvalidDataException("Arquivo de áudio vazio ou pequeno demais.");
        if (data.Length > 50 * 1024 * 1024) throw new InvalidDataException("O arquivo ultrapassa o limite seguro de 50 MB.");

        string ext = format.Trim().TrimStart('.').ToLowerInvariant();
        float[] mono;
        int sourceRate;
        switch (ext)
        {
            case "mp3":
                (mono, sourceRate) = DecodeMp3(data, cancellationToken);
                break;
            case "ogg":
                (mono, sourceRate) = DecodeOgg(data, cancellationToken);
                break;
            case "wav":
                (mono, sourceRate) = DecodeWav(data, cancellationToken);
                break;
            default:
                throw new InvalidDataException("Formato não suportado. Use MP3, WAV PCM ou OGG Vorbis.");
        }

        if (mono.Length < AnalysisSampleRate * 3)
            throw new InvalidDataException("A música precisa ter pelo menos 3 segundos de áudio válido.");
        if (mono.Length > AnalysisSampleRate * MaxDurationSeconds)
            throw new InvalidDataException("A música ultrapassa o limite de 8 minutos para análise/importação.");

        Analysis analysis = AnalyzePcm(mono, cancellationToken);
        if (analysis.Events.Count < 8)
            throw new InvalidDataException("Não foi possível detectar ataques rítmicos suficientes. A faixa pode ser silenciosa, muito ambiente ou ter áudio inválido.");

        string id = "local_" + Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant()[..16];
        long durationMs = (long)Math.Round(mono.Length * 1000.0 / AnalysisSampleRate);
        ChartDocument chart = BuildChart(id, title, artist, audioPath, coverPath, durationMs, analysis);
        return new ImportResult(id, durationMs, analysis.Bpm, analysis.Confidence, 0, chart,
            Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(), sourceRate, ext);
    }

    public static string DetectFormat(byte[] data)
    {
        if (data.Length >= 12 && data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F'
            && data[8] == (byte)'W' && data[9] == (byte)'A' && data[10] == (byte)'V' && data[11] == (byte)'E') return "wav";
        if (data.Length >= 4 && data[0] == (byte)'O' && data[1] == (byte)'g' && data[2] == (byte)'g' && data[3] == (byte)'S') return "ogg";
        if (data.Length >= 3 && data[0] == (byte)'I' && data[1] == (byte)'D' && data[2] == (byte)'3') return "mp3";
        if (data.Length >= 2 && data[0] == 0xFF && (data[1] & 0xE0) == 0xE0) return "mp3";
        throw new InvalidDataException("O arquivo selecionado não parece ser MP3, WAV ou OGG.");
    }

    private static (float[] Samples, int SourceRate) DecodeMp3(byte[] data, CancellationToken token)
    {
        using MemoryStream input = new(data, writable: false);
        using MpegFile decoder = new(input);
        return DecodeInterleaved(decoder.ReadSamples, decoder.Channels, decoder.SampleRate, decoder.Duration, token);
    }

    private static (float[] Samples, int SourceRate) DecodeOgg(byte[] data, CancellationToken token)
    {
        using MemoryStream input = new(data, writable: false);
        using VorbisReader decoder = new(input, closeOnDispose: false);
        return DecodeInterleaved(decoder.ReadSamples, decoder.Channels, decoder.SampleRate, decoder.TotalTime, token);
    }

    private static (float[] Samples, int SourceRate) DecodeInterleaved(
        Func<float[], int, int, int> readSamples, int channels, int sampleRate, TimeSpan duration, CancellationToken token)
    {
        if (channels < 1 || channels > 2) throw new InvalidDataException($"Número de canais não suportado: {channels}. Use mono ou estéreo.");
        if (sampleRate < 8000 || sampleRate > 192000) throw new InvalidDataException($"Taxa de amostragem inválida: {sampleRate} Hz.");
        if (duration <= TimeSpan.Zero || duration.TotalSeconds > MaxDurationSeconds)
            throw new InvalidDataException("Duração desconhecida ou superior a 8 minutos.");

        int estimated = Math.Max(1, (int)Math.Ceiling(duration.TotalSeconds * AnalysisSampleRate) + 16);
        float[] output = new float[estimated];
        int outputCount = 0;
        void Add(float value)
        {
            if (outputCount >= AnalysisSampleRate * MaxDurationSeconds)
                throw new InvalidDataException("A música decodificada ultrapassou o limite de 8 minutos.");
            if (outputCount == output.Length) Array.Resize(ref output, Math.Min(AnalysisSampleRate * MaxDurationSeconds, Math.Max(output.Length + 1, output.Length * 2)));
            output[outputCount++] = value;
        }

        float[] block = new float[8192 * channels];
        double nextSourcePosition = 0.0;
        double sourceStep = sampleRate / (double)AnalysisSampleRate;
        long sourceFrame = 0;
        float previous = 0.0f;
        bool hasPrevious = false;
        int read;
        while ((read = readSamples(block, 0, block.Length)) > 0)
        {
            token.ThrowIfCancellationRequested();
            int complete = read - (read % channels);
            for (int i = 0; i < complete; i += channels)
            {
                float mono = 0;
                for (int c = 0; c < channels; c++) mono += block[i + c];
                mono /= channels;
                mono = Math.Clamp(float.IsFinite(mono) ? mono : 0.0f, -1.0f, 1.0f);

                if (!hasPrevious)
                {
                    Add(mono);
                    nextSourcePosition += sourceStep;
                    hasPrevious = true;
                }
                else
                {
                    while (nextSourcePosition <= sourceFrame)
                    {
                        double alpha = Math.Clamp(nextSourcePosition - (sourceFrame - 1), 0.0, 1.0);
                        Add((float)(previous + (mono - previous) * alpha));
                        nextSourcePosition += sourceStep;
                    }
                }
                previous = mono;
                sourceFrame++;
            }
        }
        if (outputCount < AnalysisSampleRate * 3) throw new InvalidDataException("O decodificador não encontrou áudio suficiente.");
        Array.Resize(ref output, outputCount);
        return (output, sampleRate);
    }

    private static (float[] Samples, int SourceRate) DecodeWav(byte[] data, CancellationToken token)
    {
        if (data.Length < 44) throw new InvalidDataException("WAV truncado: cabeçalho incompleto.");
        int offset = 12;
        ushort encoding = 0, channels = 0, bits = 0;
        int sampleRate = 0;
        int dataOffset = -1, dataLength = 0;
        while (offset + 8 <= data.Length)
        {
            string chunkId = System.Text.Encoding.ASCII.GetString(data, offset, 4);
            uint chunkLengthU = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + 4, 4));
            if (chunkLengthU > int.MaxValue) throw new InvalidDataException("Chunk WAV grande demais.");
            int chunkLength = (int)chunkLengthU;
            int chunkStart = offset + 8;
            if (chunkStart + (long)chunkLength > data.Length) throw new InvalidDataException("WAV truncado dentro de um chunk.");
            if (chunkId == "fmt ")
            {
                if (chunkLength < 16) throw new InvalidDataException("Cabeçalho fmt do WAV inválido.");
                encoding = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(chunkStart, 2));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(chunkStart + 2, 2));
                sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(chunkStart + 4, 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(chunkStart + 14, 2));
            }
            else if (chunkId == "data")
            {
                dataOffset = chunkStart;
                dataLength = chunkLength;
            }
            offset = chunkStart + chunkLength + (chunkLength & 1);
        }

        if (dataOffset < 0 || dataLength <= 0) throw new InvalidDataException("WAV sem bloco de áudio data.");
        if (channels < 1 || channels > 2 || sampleRate < 8000 || sampleRate > 192000)
            throw new InvalidDataException("WAV com canais ou sample rate não suportados.");
        if (encoding != 1 && encoding != 3) throw new InvalidDataException("WAV comprimido não suportado. Use PCM ou float IEEE.");
        if (encoding == 3 && bits != 32) throw new InvalidDataException("WAV float deve ser 32-bit.");
        if (encoding == 1 && bits is not (8 or 16 or 24 or 32)) throw new InvalidDataException($"WAV PCM de {bits} bits não suportado.");

        int bytesPerSample = bits / 8;
        int frameBytes = bytesPerSample * channels;
        if (dataLength % frameBytes != 0) throw new InvalidDataException("Bloco data do WAV termina no meio de um frame de áudio.");
        int frameCount = dataLength / frameBytes;
        if (frameCount < 1) throw new InvalidDataException("WAV não contém frames de áudio.");
        double targetStep = sampleRate / (double)AnalysisSampleRate;
        double nextSourcePosition = 0.0;
        int estimatedSamples = Math.Max(1, (int)Math.Ceiling(frameCount / targetStep) + 2);
        float[] mono = new float[Math.Min(estimatedSamples, AnalysisSampleRate * MaxDurationSeconds)];
        int monoCount = 0;
        void Add(float value)
        {
            if (monoCount >= AnalysisSampleRate * MaxDurationSeconds)
                throw new InvalidDataException("A música ultrapassa 8 minutos.");
            if (monoCount == mono.Length) Array.Resize(ref mono, Math.Min(AnalysisSampleRate * MaxDurationSeconds, Math.Max(mono.Length + 1, mono.Length * 2)));
            mono[monoCount++] = value;
        }
        float previous = 0;
        for (int frame = 0; frame < frameCount; frame++)
        {
            if ((frame & 0x3FFFF) == 0) token.ThrowIfCancellationRequested();
            int p = dataOffset + frame * frameBytes;
            double sampleSum = 0;
            for (int channel = 0; channel < channels; channel++)
            {
                int s = p + channel * bytesPerSample;
                float value;
                if (encoding == 3)
                    value = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(s, 4)));
                else if (bits == 8)
                    value = (data[s] - 128) / 128.0f;
                else if (bits == 16)
                    value = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(s, 2)) / 32768.0f;
                else if (bits == 24)
                {
                    int raw = data[s] | (data[s + 1] << 8) | (data[s + 2] << 16);
                    if ((raw & 0x800000) != 0) raw |= unchecked((int)0xFF000000);
                    value = raw / 8388608.0f;
                }
                else
                    value = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(s, 4)) / 2147483648.0f;
                sampleSum += Math.Clamp(float.IsFinite(value) ? value : 0.0f, -1.0f, 1.0f);
            }
            float current = (float)(sampleSum / channels);
            if (frame == 0)
            {
                Add(current);
                nextSourcePosition += targetStep;
            }
            else
            {
                while (nextSourcePosition <= frame)
                {
                    double alpha = Math.Clamp(nextSourcePosition - (frame - 1), 0.0, 1.0);
                    Add((float)(previous + (current - previous) * alpha));
                    nextSourcePosition += targetStep;
                }
            }
            previous = current;
        }
        if (monoCount < AnalysisSampleRate * 3) throw new InvalidDataException("WAV contém menos de 3 segundos de áudio.");
        Array.Resize(ref mono, monoCount);
        return (mono, sampleRate);
    }

    private static Analysis AnalyzePcm(float[] samples, CancellationToken token)
    {
        if (samples.Length < FftSize) throw new InvalidDataException("Áudio curto demais para análise espectral.");
        int frames = 1 + (samples.Length - FftSize) / HopSize;
        float[] flux = new float[frames];
        BandEnergy[] bands = new BandEnergy[frames];
        double[] real = new double[FftSize];
        double[] imag = new double[FftSize];
        double[] previousMagnitude = new double[FftSize / 2 + 1];
        double[] currentMagnitude = new double[FftSize / 2 + 1];
        double[] window = new double[FftSize];
        for (int i = 0; i < FftSize; i++) window[i] = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / (FftSize - 1));
        int[][] bandBins = BuildBandBins();

        for (int frame = 0; frame < frames; frame++)
        {
            if ((frame & 0x3FF) == 0) token.ThrowIfCancellationRequested();
            int start = frame * HopSize;
            for (int i = 0; i < FftSize; i++)
            {
                real[i] = samples[start + i] * window[i];
                imag[i] = 0;
            }
            Fft(real, imag);
            double positiveFlux = 0;
            double previousSum = 0;
            for (int bin = 0; bin < currentMagnitude.Length; bin++)
            {
                double mag = Math.Sqrt(real[bin] * real[bin] + imag[bin] * imag[bin]);
                currentMagnitude[bin] = mag;
                positiveFlux += Math.Max(0, mag - previousMagnitude[bin]);
                previousSum += previousMagnitude[bin];
            }
            flux[frame] = (float)(positiveFlux / Math.Max(1e-5, previousSum));
            float b0 = 0, b1 = 0, b2 = 0, b3 = 0;
            for (int band = 0; band < 4; band++)
            {
                double energy = 0;
                foreach (int bin in bandBins[band]) energy += currentMagnitude[bin] * currentMagnitude[bin];
                float value = (float)Math.Sqrt(energy / Math.Max(1, bandBins[band].Length));
                switch (band)
                {
                    case 0: b0 = value; break;
                    case 1: b1 = value; break;
                    case 2: b2 = value; break;
                    case 3: b3 = value; break;
                }
            }
            bands[frame] = new BandEnergy(b0, b1, b2, b3);
            Array.Copy(currentMagnitude, previousMagnitude, currentMagnitude.Length);
        }

        float[] residual = LocalMedianResidual(flux, radius: 40);
        float[] positive = residual.Where(v => v > 0).OrderBy(v => v).ToArray();
        if (positive.Length == 0) return new Analysis(new List<Event>(), 0, 0, 0, samples.Length);
        float q55 = Quantile(positive, 0.55);
        float max = positive[^1];
        float globalThreshold = Math.Max(q55 * 0.72f, max * 0.028f);
        List<Event> events = new();
        int minimumSeparation = Math.Max(1, (int)Math.Round(0.090 * AnalysisSampleRate / HopSize));
        int lastFrame = -minimumSeparation;
        for (int frame = 2; frame < frames - 2; frame++)
        {
            float strength = residual[frame];
            if (strength < globalThreshold || strength < residual[frame - 1] || strength <= residual[frame + 1]) continue;
            if (frame - lastFrame < minimumSeparation) continue;
            BandEnergy b = bands[frame];
            // FFT windows are left-aligned (not centered). Convert the window index to
            // its center timestamp so detected attacks are not systematically early.
            double windowCenterMs = (frame * (double)HopSize + FftSize / 2.0) * 1000.0 / AnalysisSampleRate;
            events.Add(new Event(frame, (int)Math.Round(windowCenterMs), strength, b));
            lastFrame = frame;
        }

        // Spectral-flux peak picking can under-detect heavily compressed, ambient,
        // or transient-light tracks. Fall back to the independent time-domain PCM
        // detector rather than rejecting audio that still contains usable attacks.
        if (events.Count < 8)
        {
            List<ChartNote> fallbackNotes = PcmOnsetFallback.Analyze(samples, AnalysisSampleRate);
            if (fallbackNotes.Count > events.Count)
            {
                events = fallbackNotes.Select(note =>
                {
                    int lane = Math.Clamp(note.Lane, 0, 3);
                    float accent = Math.Max(0.05f, note.Accent);
                    BandEnergy laneBands = new(
                        lane == 0 ? accent : 0.0f,
                        lane == 1 ? accent : 0.0f,
                        lane == 2 ? accent : 0.0f,
                        lane == 3 ? accent : 0.0f);
                    int frame = Math.Max(0, (int)Math.Round(
                        (note.TimeMs * AnalysisSampleRate / 1000.0 - FftSize / 2.0) / HopSize));
                    return new Event(frame, (int)note.TimeMs, Math.Max(0.05f, note.Accent), laneBands);
                }).ToList();
            }
        }

        (double bpm, double confidence, int phase) = EstimateTempo(residual);
        int phaseMs = (int)Math.Round((phase * (double)HopSize + FftSize / 2.0) * 1000.0 / AnalysisSampleRate);
        return new Analysis(events, bpm, confidence, phaseMs, samples.Length);
    }

    private static int[][] BuildBandBins()
    {
        (double Low, double High)[] ranges = { (35, 150), (150, 500), (500, 2000), (2000, 9000) };
        int[][] result = new int[4][];
        for (int b = 0; b < ranges.Length; b++)
        {
            List<int> bins = new();
            for (int k = 1; k <= FftSize / 2; k++)
            {
                double hz = k * AnalysisSampleRate / (double)FftSize;
                if (hz >= ranges[b].Low && hz < ranges[b].High) bins.Add(k);
            }
            result[b] = bins.ToArray();
        }
        return result;
    }

    private static float[] LocalMedianResidual(float[] values, int radius)
    {
        float[] residual = new float[values.Length];
        float[] scratch = new float[radius * 2 + 1];
        for (int i = 0; i < values.Length; i++)
        {
            int count = 0;
            for (int k = Math.Max(0, i - radius); k <= Math.Min(values.Length - 1, i + radius); k++) scratch[count++] = values[k];
            Array.Sort(scratch, 0, count);
            float median = scratch[count / 2];
            residual[i] = Math.Max(0, values[i] - median * 1.28f);
        }
        return residual;
    }

    private static (double Bpm, double Confidence, int PhaseFrame) EstimateTempo(float[] envelope)
    {
        double frameRate = AnalysisSampleRate / (double)HopSize;
        int minLag = Math.Max(1, (int)Math.Floor(frameRate * 60 / 240));
        int maxLag = Math.Min(envelope.Length / 3, (int)Math.Ceiling(frameRate * 60 / 40));
        if (maxLag <= minLag) return (0, 0, 0);
        double mean = envelope.Average();
        double[] centered = envelope.Select(v => v - mean).ToArray();
        double[] scores = new double[maxLag + 1];
        int bestLag = minLag;
        double best = double.NegativeInfinity;
        for (int lag = minLag; lag <= maxLag; lag++)
        {
            double cross = 0, left = 0, right = 0;
            for (int i = lag; i < centered.Length; i++)
            {
                double a = centered[i], b = centered[i - lag];
                cross += a * b; left += a * a; right += b * b;
            }
            double score = cross / Math.Sqrt(Math.Max(1e-12, left * right));
            scores[lag] = score;
            if (score > best) { best = score; bestLag = lag; }
        }
        int phaseBest = 0;
        double phaseScoreBest = double.NegativeInfinity;
        for (int phase = 0; phase < bestLag; phase++)
        {
            double score = 0;
            for (int beat = phase; beat < envelope.Length; beat += bestLag)
            {
                float local = 0;
                for (int d = -2; d <= 2; d++)
                {
                    int at = beat + d;
                    if ((uint)at < envelope.Length) local = Math.Max(local, envelope[at]);
                }
                score += local;
            }
            if (score > phaseScoreBest) { phaseScoreBest = score; phaseBest = phase; }
        }
        double average = scores.Skip(minLag).Take(maxLag - minLag + 1).Average();
        double confidence = Math.Clamp((best - average) / Math.Max(0.03, 1.0 - average), 0.0, 1.0);
        double bpm = Math.Clamp(60.0 * frameRate / bestLag, 40.0, 240.0);
        return (Math.Round(bpm, 2), confidence, phaseBest);
    }

    private static ChartDocument BuildChart(string id, string title, string artist, string audioPath,
        string coverPath, long durationMs, Analysis analysis)
    {
        Event[] events = analysis.Events.OrderBy(e => e.TimeMs).ToArray();
        float[] strengths = events.Select(e => e.Strength).OrderBy(v => v).ToArray();
        var profiles = new (string Name, double Quantile, int GapMs, int Level)[]
        {
            ("Easy", 0.78, 310, 2),
            ("Normal", 0.56, 215, 5),
            ("Hard", 0.32, 145, 9),
            ("Forge", 0.12, 100, 12)
        };
        float strengthReference = Math.Max(1e-5f, Quantile(strengths, 0.95));
        Dictionary<string, DifficultyChart> difficulties = new(StringComparer.Ordinal);
        foreach (var profile in profiles)
        {
            float threshold = Quantile(strengths, profile.Quantile);
            List<ChartNote> notes = new();
            long lastTime = -100000;
            int lastLane = -1;
            int[] laneCounts = new int[4];
            foreach (Event onset in events)
            {
                if (onset.Strength < threshold || onset.TimeMs - lastTime < profile.GapMs || onset.TimeMs > durationMs - 180) continue;
                int lane = SelectLane(onset.Bands, laneCounts, lastLane);
                float accent = Math.Clamp(onset.Strength / strengthReference, 0.12f, 1.0f);
                notes.Add(new ChartNote { TimeMs = onset.TimeMs, Lane = lane, Type = "tap", EndMs = onset.TimeMs, Accent = accent });
                lastTime = onset.TimeMs;
                lastLane = lane;
                laneCounts[lane]++;
                if (profile.Name == "Forge" && accent >= 0.90f)
                {
                    int secondLane = SelectLane(onset.Bands, laneCounts, lane);
                    if (secondLane != lane)
                    {
                        notes.Add(new ChartNote { TimeMs = onset.TimeMs, Lane = secondLane, Type = "tap", EndMs = onset.TimeMs, Accent = accent * 0.92f });
                        laneCounts[secondLane]++;
                    }
                }
            }

            if (notes.Count < 8)
            {
                notes.Clear();
                Array.Clear(laneCounts);
                lastLane = -1;
                lastTime = -100000;
                int stride = profile.Name == "Easy" ? 4 : profile.Name == "Normal" ? 3 : profile.Name == "Hard" ? 2 : 1;
                for (int i = 0; i < events.Length; i += stride)
                {
                    Event onset = events[i];
                    if (onset.TimeMs > durationMs - 180 || onset.TimeMs - lastTime < profile.GapMs) continue;
                    int lane = SelectLane(onset.Bands, laneCounts, lastLane);
                    notes.Add(new ChartNote { TimeMs = onset.TimeMs, Lane = lane, Type = "tap", EndMs = onset.TimeMs,
                        Accent = Math.Clamp(onset.Strength / Math.Max(1e-5f, Quantile(strengths, 0.95)), 0.12f, 1.0f) });
                    lastLane = lane;
                    lastTime = onset.TimeMs;
                    laneCounts[lane]++;
                }
            }
            notes = notes.OrderBy(n => n.TimeMs).ThenBy(n => n.Lane).ToList();
            HashSet<(long, int)> seen = new();
            notes = notes.Where(n => seen.Add((n.TimeMs, n.Lane))).ToList();
            if (notes.Count == 0) throw new InvalidDataException($"O gerador não conseguiu criar notas para {profile.Name}.");
            difficulties[profile.Name] = new DifficultyChart { Level = profile.Level, Notes = notes };
        }

        string noteText = $"Análise automática em {AnalysisSampleRate} Hz. BPM estimado: {analysis.Bpm.ToString("0.00", CultureInfo.InvariantCulture)}; confiança relativa do autocorrelograma: {analysis.Confidence:P0}; fase estimada: {analysis.PhaseMs} ms. Notas geradas por ataques espectrais; mapa ainda não revisado por pessoa. Calibre no aparelho e use editor/revisão para músicas com mudanças de andamento, swing ou compassos irregulares.";
        return new ChartDocument
        {
            Track = new ChartTrack
            {
                TrackId = id, Title = title, Artist = artist, Bpm = analysis.Bpm, AudioOffsetMs = 0,
                PreviewStartMs = Math.Min(8000, durationMs / 8), DurationMs = durationMs,
                CoverArt = coverPath, AudioPath = audioPath
            },
            Analysis = new ChartAnalysis
            {
                Method = "NLayer/NVorbis PCM decode + 2048-point spectral flux + local median baseline + autocorrelation tempo/phase + adaptive peak picking",
                SampleRateHz = AnalysisSampleRate, AutomaticChart = true, ManuallyVerified = false,
                TempoConfidence = analysis.Confidence, PhaseOffsetMs = analysis.PhaseMs, Note = noteText
            },
            Difficulties = difficulties
        };
    }

    private static int SelectLane(BandEnergy bandEnergy, int[] laneCounts, int previousLane)
    {
        int[] order = Enumerable.Range(0, 4).OrderByDescending(i => bandEnergy[i]).ToArray();
        int preferred = order[0] != previousLane ? order[0] : order.First(i => i != previousLane);
        int total = laneCounts.Sum();
        if (total >= 6)
        {
            int leastUsed = Enumerable.Range(0, 4).OrderBy(i => laneCounts[i]).ThenBy(i => i).First();
            double preferredShare = laneCounts[preferred] / (double)total;
            double leastShare = laneCounts[leastUsed] / (double)total;
            // Preserve spectral preference until it becomes dominant. Then deliberately
            // route some attacks to underused lanes so every column remains playable.
            if (leastUsed != preferred && preferredShare >= 0.36 && leastShare < 0.18)
                return leastUsed;
        }
        return preferred;
    }

    private static float Quantile(float[] sortedValues, double q)
    {
        if (sortedValues.Length == 0) return 0;
        int index = Math.Clamp((int)Math.Round((sortedValues.Length - 1) * q), 0, sortedValues.Length - 1);
        return sortedValues[index];
    }

    private static void Fft(double[] real, double[] imag)
    {
        int n = real.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (real[i], real[j]) = (real[j], real[i]); (imag[i], imag[j]) = (imag[j], imag[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2.0 * Math.PI / len;
            double wLenR = Math.Cos(angle), wLenI = Math.Sin(angle);
            for (int i = 0; i < n; i += len)
            {
                double wr = 1, wi = 0;
                for (int j = 0; j < len / 2; j++)
                {
                    int u = i + j, v = i + j + len / 2;
                    double vr = real[v] * wr - imag[v] * wi;
                    double vi = real[v] * wi + imag[v] * wr;
                    real[v] = real[u] - vr; imag[v] = imag[u] - vi;
                    real[u] += vr; imag[u] += vi;
                    double nextWr = wr * wLenR - wi * wLenI;
                    wi = wr * wLenI + wi * wLenR; wr = nextWr;
                }
            }
        }
    }
}
