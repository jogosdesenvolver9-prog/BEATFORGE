# Native DSP GDExtension

`DspBeatAnalyzer` é uma GDExtension C++17 opcional registrada no Godot. Ela recebe PCM mono float e executa FFT Hann de 2048 pontos, hop de 512 amostras, fluxo espectral positivo e análise de energia. O workflow tenta compilá-la para Linux e Android ARM64 usando `godot-cpp` 4.4 estável.

## Relação com o importador atual

O importador de músicas em `Scripts/Import/MusicAnalysisEngine.cs` usa NLayer/NVorbis para decodificar MP3/OGG e um decoder próprio para WAV PCM/float, depois faz a análise espectral em C#. **O importador runtime atual não chama esta GDExtension**. A extensão é um módulo DSP separado/experimental; ela não é necessária para importar músicas e não é a fonte do relógio de gameplay.

## Compilação

O projeto usa Godot 4.4.1 .NET; a extensão é construída contra `godot-cpp` 4.4 estável para manter as versões alinhadas.

```bash
git clone --depth 1 --branch godot-4.4-stable https://github.com/godotengine/godot-cpp.git Native/godot-cpp
cd Native
scons platform=linux target=template_debug arch=x86_64
scons platform=linux target=template_release arch=x86_64
scons platform=android target=template_release arch=arm64
```

## Limite do caminho de áudio

Esta extensão é um analisador DSP, não um driver de áudio Android. Ela não substitui o driver de saída do `AudioServer`. A reprodução em gameplay continua no `AudioStreamPlayer` do Godot e o relógio usa posição de playback, tempo desde o último mix e latência de saída. A integração de Oboe/AAudio exigiria um driver Android integrado ao caminho de reprodução, com uma única fonte de clock e testes no aparelho; não é feita por adicionar uma segunda biblioteca/player em paralelo.
