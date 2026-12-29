# Escopo técnico e limites de validação

## Conteúdo desta versão-fonte

- Projeto nativo Godot 4.4.1 .NET, C# / .NET 8, preparado para exportação Android ARM64.
- Gameplay, parser/validador de charts, dados locais, pontuação/julgamento, entrada multitouch, pool de notas, relógio de áudio, calibração, telemetria de resultados e interface portrait implementados em C#.
- Cinco faixas MP3 empacotadas: duas faixas existentes e três arquivos recebidos nesta rodada, copiados byte por byte.
- Quatro mapas de dificuldade por faixa (Easy, Normal, Hard, Forge), totalizando 20 charts empacotados.
- Importação de música local em runtime por seletor nativo do Android/SAF, com persistência em `user://songs/` e índice JSON.
- Decodificação de MP3 por NLayer 3.1.1, OGG Vorbis por NVorbis 0.10.5 e WAV PCM/IEEE float por decoder C# próprio.
- Analisador offline gerenciado: reamostragem mono 22.050 Hz, FFT de 2048 pontos, fluxo espectral positivo, baseline por mediana local, detecção de ataques e hipótese de BPM/fase por autocorrelação.
- GDExtension C++17 de DSP separada, não chamada pelo importador atual e não usada como driver de áudio.
- Manifesto de assets, workflow de GitHub Actions, preset Android, testes C# adicionados e testes nativos DSP.

## Limites importantes (não apresentados como concluídos)

1. Os mapas empacotados são gerados automaticamente e não foram revisados nota a nota por uma pessoa. Os três novos arquivos têm nomes neutros porque não havia metadados de título/artista confiáveis. O BPM pode ser ambíguo em metade/dobro e a fase pode mudar ao longo da música. A confiança do autocorrelograma é uma métrica relativa, não uma porcentagem garantida de acerto.
2. O importador aceita MP3, OGG Vorbis e WAV PCM/IEEE float de até dois canais, máximo de 50 MB e 8 minutos. Não aceita FLAC, AAC/M4A, Opus, OGG Opus, WAV comprimido, arquivos multicanal acima de estéreo ou codecs não reconhecidos. O arquivo deve ser decodificável pelo respectivo decoder e pelo reprodutor Godot.
3. As notas geradas durante a importação são Tap. O motor de gameplay possui tratamento para Tap, Hold, Flick e Slide quando esses tipos estiverem escritos em um chart, mas o importador não inventa Hold/Flick/Slide sem evidência musical suficiente. Um editor/auditor de chart e revisão humana ainda são necessários para mapas de qualidade competitiva.
4. A análise tenta detectar ataques e estima uma pulsação global numa faixa de 40–240 BPM; isso não garante alinhamento perfeito para qualquer música. Rubato, swing, compassos irregulares, mudanças bruscas de andamento, intros ambientes, transientes fracos e mixagens muito comprimidas podem exigir ajustes/revisão manual.
5. O playback continua no Godot `AudioStreamPlayer`/`AudioServer`, com posição de reprodução, tempo desde o último mix, estimativa de latência de saída e calibração do usuário. A GDExtension não é um driver de áudio e Oboe/AAudio não foi integrado. Não se afirma sincronização sample-accurate em hardware.
6. O projeto usa um limite de 16 músicas na biblioteca runtime; as faixas importadas são armazenadas localmente, mas não foram testadas no Android físico nesta sessão.
7. O workflow foi escrito para Godot 4.4.1 .NET, .NET 8, Android SDK/NDK e `godot-cpp` 4.4; ele ainda precisa executar em um repositório GitHub real. O projeto não foi compilado com Godot/.NET/Android nesta sessão.

## Modelo de tempo

O relógio runtime usa:

`AudioStreamPlayer.GetPlaybackPosition() + AudioServer.GetTimeSinceLastMix() - AudioServer.GetOutputLatency()`

A latência de saída é armazenada e atualizada periodicamente em vez de consultada a cada frame. A calibração armazena uma correção do usuário em milissegundos. O posicionamento de notas é derivado do relógio da música e do timestamp de cada chart; o delta de frame controla apenas atualização/renderização, não avança o tempo da música.

## Geração de charts

Os charts empacotados foram gerados offline com análise de batida e ataques. O importador em runtime decodifica o áudio para PCM mono, detecta picos de fluxo espectral e constrói quatro níveis de densidade a partir dos eventos observados. O BPM é uma hipótese de andamento e não é usado sozinho para distribuir todas as notas numa grade cega. A preferência de pista é baseada em energia espectral e recebe rebalanceamento suave. Todos os mapas automáticos continuam explicitamente não verificados.

## Validação ainda necessária

- Executar xUnit e compilar o projeto com Godot 4.4.1 .NET e os decoders NuGet.
- Importar MP3, WAV PCM/float e OGG Vorbis por SAF em Android físico e confirmar salvamento/reabertura após reiniciar o jogo.
- Verificar se o Godot consegue reproduzir exatamente os arquivos aceitos pelo analisador, incluindo codecs e contêineres reais.
- Testar transientes sintéticos conhecidos, clique/metrônomo, swing, mudanças de BPM, silêncio, ruído e música polifônica; medir desvio temporal e falsos positivos.
- Executar o workflow GitHub Actions, compilar a extensão Android ARM64 e exportar/inspecionar APK.
- Testar latência, Bluetooth, interrupções de áudio, rotação/ciclo de vida, multitouch, FPS sustentado e consumo de memória em aparelhos físicos.
- Criar um editor visual/auditivo de charts e revisar manualmente as notas antes de chamar mapas de competitivos.


## Startup/assembly identity — v10.0.0

The Godot .NET assembly identity is pinned to `BeatForge` in ProjectSettings. The root solution and project are `BeatForge.sln` and `BeatForge.csproj`, producing `BeatForge.dll`. The main scene is a GDScript startup guard that instantiates the C# gameplay root after the managed assembly is loaded. This leaves a diagnostic scene if managed startup fails. CI verifies the Debug PE/CLI assembly, runtime-ready marker, and the published Android ARM64 assembly inside the APK.
