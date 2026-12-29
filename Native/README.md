# Native DSP GDExtension

`DspBeatAnalyzer` é a extensão C++17 do analisador espectral. Ela recebe PCM mono float, usa FFT Hann de 2048 pontos com hop de 256 amostras e detecta fluxo espectral positivo. Os buffers da janela FFT e da mediana local são reutilizados para evitar alocações por frame.

## Papel no projeto

O importador offline em `Scripts/Import/MusicAnalysisEngine.cs` decodifica MP3/OGG/WAV e executa a análise em C#. A GDExtension é opcional para a execução do importador atual; o `DspBeatAnalyzer` C# usa `PcmOnsetFallback` quando a classe nativa não está carregada. A extensão não é um driver de áudio e não cria uma segunda fonte de relógio.

## Compilar Android ARM64

O workflow instala SDK/NDK Android no runner, baixa `godot-cpp` 4.4 estável, compila as duas bibliotecas Linux para permitir o import/export no host e compila a biblioteca Android ARM64:

```bash
git clone --depth 1 --branch godot-4.4-stable https://github.com/godotengine/godot-cpp.git Native/godot-cpp
cd Native
scons -j2 platform=linux target=template_debug arch=x86_64
scons -j2 platform=linux target=template_release arch=x86_64
scons -j2 platform=android target=template_release arch=arm64
```

O binário esperado é `Native/bin/android/libbeatforge_dsp.android.template_release.arm64.so`. O `.gdextension` aponta debug e release para esse binário de teste.

## Relógio e saída de áudio

A reprodução continua no `AudioStreamPlayer` do Godot. `AudioConductor` calcula o tempo a partir do cursor de playback, do mix mais recente, da latência de saída e do offset do jogador; pausa/despausa preserva o tempo da sessão. Para uma precisão de nível competitivo, ainda é necessário medir o caminho de áudio e input em aparelhos Android reais, incluindo Bluetooth. Esta GDExtension sozinha não garante sincronização absoluta.
