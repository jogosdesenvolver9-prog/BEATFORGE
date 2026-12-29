# Música, importação e sincronização — BEATFORGE

## Escopo do formato

O importador recebe bytes de uma seleção feita pelo FileDialog nativo do Android. A extensão serve apenas para sugerir o filtro; o formato é validado pela assinatura:

- MP3: ID3 ou cabeçalho MPEG; decodificado por NLayer.
- OGG: contêiner Ogg; decodificado por NVorbis (Vorbis). OGG Opus e OGG Theora são recusados pelo decoder de Vorbis.
- WAV: RIFF/WAVE PCM (8, 16, 24 ou 32-bit) ou IEEE float32, mono/estéreo.

Limites atuais: 50 MB por arquivo, 8 minutos por faixa, 8–192 kHz no decoder comprimido e 8–192 kHz no caminho WAV. Mais canais que estéreo, WAV comprimido, formatos AAC/M4A/FLAC/Opus ou metadados de duração inválidos são rejeitados com mensagem de erro. Arquivos analisados são guardados localmente em `user://songs/`; não há upload.

## Pipeline de análise

1. Conferir bytes, assinatura e limite de tamanho.
2. Decodificar para PCM float, misturar estéreo para mono e reamostrar para 22.050 Hz. O reamostrador linear mantém a posição fracionária da fonte.
3. Aplicar janela Hann de 2048 amostras e FFT a cada 256 amostras.
4. Calcular fluxo espectral positivo, reduzir a linha de base com mediana local e escolher picos com limiar adaptativo e distância mínima.
5. Calcular hipótese de tempo global por autocorrelação do envelope, restringida a 40–240 BPM, e uma fase provável.
6. Criar quatro densidades de chart, preservar os timestamps dos ataques e balancear suavemente a ocupação das quatro pistas.
7. Marcar o arquivo com `automatic_chart=true`, `manually_verified=false`, BPM/confiança/fase e nota explícita de revisão.
8. Salvar o MP3/WAV/OGG original e o chart no armazenamento do app; reabrir o stream via `AudioStreamMP3/AudioStreamWAV/AudioStreamOggVorbis.LoadFromBuffer` e validar novamente o chart com `ChartParser` antes de inserir no catálogo.

A FFT do importador C# usa janelas left-aligned; o timestamp do evento acrescenta metade da janela para representar o centro temporal, evitando o erro sistemático de usar o início da janela como se fosse o instante do ataque.

## Por que não usar só BPM

BPM global não descreve uma canção inteira em caso de mudanças de andamento ou subdivisões variáveis. Por isso as notas são colocadas nos picos de ataque observados. Autocorrelação é usada como hipótese de andamento e fase, não como grade infalível. Essa abordagem melhora a aderência em música com transientes claros, mas não identifica perfeitamente compassos, síncopes, intenção musical ou instrumento responsável por cada ataque.

O algoritmo não promete sincronização perfeita em qualquer áudio. A confiança armazenada é uma pontuação relativa à estrutura do envelope dentro da faixa analisada, não uma acurácia validada. A calibração no dispositivo continua importante e o chart precisa de revisão auditiva para ranqueamento.

## Caminho de reprodução

O Godot `AudioStreamPlayer` continua como autoridade de reprodução e o `AudioConductor` deriva o tempo de gameplay da posição de playback/mix e latência estimada. Oboe/AAudio não é um segundo player. A documentação do Oboe descreve uma camada para saída de áudio Android de baixa latência, mas essa integração exigiria controle do caminho de reprodução, não apenas análise de PCM. Não seria seguro declarar sample-accurate sem backend integrado e teste físico.

## Verificação e testes

- `tools/verify_assets.py`: catálogo, manifesto, tamanho/hash/duração de cada recurso de áudio, referências aos charts e SFX.
- `tools/validate_charts.py`: todas as dificuldades de todos os `.bfchart`, timestamps, lanes, duplicatas, tipos, holds, margem final, densidade e equilíbrio de lanes.
- `tests/BeatForge.Tests/MusicImportTests.cs`: casos xUnit para os três MP3 recebidos, um OGG Vorbis sintético e WAV PCM16/float32 gerado no teste; verifica decodificação, duração e geração de dificuldades. Execução ainda depende do CI/.NET SDK.
- `tests/run_dsp_core_test.sh`: testes nativos de buffers curtos, silêncio, clipping e NaN/Inf.

## Próximas etapas para produção

- Executar o teste xUnit de importação e o build Godot .NET no GitHub Actions.
- Instalar APK Android ARM64 e testar os três MP3, WAV PCM e OGG Vorbis em aparelhos reais.
- Medir erro de onset por transientes sintéticos conhecidos, clique de metrônomo, swing, mudanças de BPM, silêncio, ruído e música polifônica.
- Criar editor visual/auditivo de charts e rever Hold/Flick/Slide; manter mapas automáticos como não verificados até aprovação.
- Avaliar um backend de áudio nativo integrado ao driver Godot apenas se testes mostrarem que o clock e a latência atuais são insuficientes.
