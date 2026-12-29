# BEATFORGE 10.0 — jogo musical nativo para Android

Projeto de jogo de ritmo em **Godot 4.4.1 .NET + C# (.NET 8) + GDExtension C++17**. A solução `BeatForge.sln` fica na raiz, junto ao `project.godot` e `BeatForge.csproj`, e é necessária para o exportador Android incluir a assembly C#. Não é jogo web: não usa HTML, JavaScript, Canvas ou WebView. A partida e a biblioteca funcionam localmente depois da instalação, sem login, API ou conexão obrigatória.

## Versão 10.0.0

A identidade .NET está alinhada explicitamente em `project.godot` (`dotnet/project/assembly_name=BeatForge`), `BeatForge.csproj`, `BeatForge.sln` e `BeatForge.dll`. A cena principal inicia por `Scripts/StartupGuard.gd`: se a assembly não carregar, aparece uma tela de diagnóstico e tentativa de recuperação em vez de deixar o jogo em branco. O CI exige a assembly Debug antes do smoke test e exige `BeatForge.dll` mais os metadados .NET dentro do APK.

As três músicas enviadas receberam capas vetoriais originais individuais. Nenhum MP3 foi reencodificado e nenhum chart foi descartado.

## O que está nesta revisão

- **5 músicas no catálogo:** as duas faixas que já estavam no projeto e as três novas músicas enviadas nesta conversa.
- **20 charts:** quatro dificuldades por faixa (Easy, Normal, Hard e Forge), com 4.133 eventos de nota no total.
- **Importação local no Android:** seletor nativo de arquivos (SAF), com suporte planejado/implementado no projeto para MP3, WAV PCM e OGG Vorbis. O áudio selecionado e o chart gerado são copiados para `user://songs/`, indexados localmente e recarregados ao abrir o jogo.
- **Análise offline:** decodificação MP3 por NLayer e OGG Vorbis por NVorbis; decoder próprio de WAV PCM/float; conversão para mono 22.050 Hz; FFT Hann de 2048 pontos, hop de 256, fluxo espectral positivo, baseline por mediana local, detecção adaptativa de ataques e autocorrelação para estimar BPM/fase numa faixa de 40–240 BPM.
- **Dificuldades automáticas:** a densidade e intervalo mínimo mudam por dificuldade. O balanceamento suave tenta evitar colunas vazias sem ignorar completamente a energia espectral.
- **Seleção de músicas paginada:** três faixas por página, favoritos, preview, iniciar, calibrar, configurações e importar. O layout não tenta desenhar todas as músicas em cima dos botões.
- **Validação:** checks de integridade/duração, charts, DSP C++ e testes xUnit adicionados para MP3, OGG Vorbis e WAV PCM/float; ainda não executados sem .NET SDK neste ambiente.

## As três músicas novas

Os nomes/ artistas não foram inventados porque os arquivos não continham tags confiáveis de título/artista. O catálogo usa nomes neutros.

| Música | Duração medida | BPM estimado | Easy | Normal | Hard | Forge |
|---|---:|---:|---:|---:|---:|---:|
| Música enviada 01 | 00:45,14 | 112,35 | 34 | 57 | 80 | 106 |
| Música enviada 02 | 00:26,33 | 161,50 | 28 | 48 | 62 | 81 |
| Música enviada 03 | 00:32,44 | 120,19 | 31 | 53 | 74 | 108 |

Os três MP3 foram adicionados byte a byte. O verificador comparou tamanho, duração com `ffprobe` e SHA-256 contra o manifesto. Nenhum áudio foi reencodificado.

## Importar uma música no jogo

1. Abra a seleção de músicas e toque em **+ IMPORTAR**.
2. Escolha um arquivo `.mp3`, `.wav` ou `.ogg` no seletor nativo do Android.
3. O jogo lê o arquivo, analisa em segundo plano e mostra o BPM estimado e a confiança relativa da pulsação.
4. Quando a análise termina, o áudio e o chart são salvos em `user://songs/`, adicionados ao catálogo e ficam disponíveis após reiniciar o jogo.

Limites atuais do importador: arquivo de até **50 MB**, duração de até **8 minutos**, áudio mono/estéreo; WAV PCM 8/16/24/32-bit ou float32; OGG Vorbis (não OGG Opus). FLAC, AAC/M4A, Opus, WAV comprimido e arquivos maiores/mais longos não são aceitos. A extensão é verificada pelo conteúdo real do arquivo, não apenas pelo nome.

## Como a sincronização funciona

O gerador procura **ataques reais no áudio**, não usa somente um BPM fixo para espalhar notas. Isso ajuda a seguir batidas, caixa, bumbo e mudanças de intensidade quando há transientes claros. O tempo de cada ataque é derivado do centro temporal da janela FFT, com resolução de 256 amostras (aprox. 11,6 ms a 22,05 kHz). O BPM e a fase são hipóteses globais obtidas por autocorrelação e são armazenadas com a confiança relativa.

**Limite importante:** nenhum analisador automático acerta perfeitamente toda música. Faixas com rubato, swing complexo, compassos irregulares, mudanças bruscas de andamento, introduções ambientes ou mixagens muito comprimidas podem exigir ajuste manual. A confiança exibida é uma medida interna do padrão de autocorrelação; não é uma porcentagem de acerto garantida. Os charts automáticos estão marcados como `automatic_chart=true` e `manually_verified=false`.

Os charts entregues agora são Tap-only. O runtime já contém julgamento/entrada para Tap, Hold, Flick e Slide em charts que tenham esses tipos, mas não inventei Holds/Flicks/Slides sem classificação musical confiável. Um editor de charts com auditoria visual/auditiva ainda é necessário para revisão profissional antes de classificar mapas como competitivos.

## Caminho de áudio e sincronismo

A música de jogo continua sendo reproduzida pelo `AudioStreamPlayer` do Godot, e o `AudioConductor` deriva o playhead da posição de playback/mix e compensação de latência. A biblioteca C++ existente é um analisador DSP, **não** um driver de saída. Oboe/AAudio não foi adicionado como segundo player paralelo: isso criaria outro relógio e risco de dessincronização. Um driver Oboe real exigiria substituir/integrar o caminho de saída de áudio do engine e deve ser feito como etapa separada, com testes no Android.

## Build e validação

Para abrir localmente, instale Godot **4.4.1 .NET** e .NET SDK **8**; abra `project.godot`, espere a importação e compile a solução C#. Para Android ARM64, o preset chama-se `Android ARM64`; o workflow de GitHub Actions prepara Godot .NET, SDK/NDK Android, compila a extensão, executa verificações e tenta exportar um APK de debug.

Comandos locais de validação:

```bash
python3 tools/verify_assets.py
python3 tools/validate_charts.py
bash tests/run_dsp_core_test.sh
dotnet test tests/BeatForge.Tests/BeatForge.Tests.csproj --configuration Release
dotnet build BeatForge.csproj --configuration Release
```

`tools/package_and_verify.py` faz uma cópia limpa do projeto num ZIP e repete os testes que não exigem Godot/.NET.

## O que ainda não pode ser chamado de pronto para produção

Esta entrega é um **upgrade substancial do código-fonte**, mas o APK só é aceito depois de passar pelo teste de inicialização C# e pela verificação do assembly gerenciado dentro do pacote. Ainda é necessário instalar e testar em aparelho Android real para atestar comportamento específico do dispositivo. Neste ambiente não há Godot .NET, .NET SDK, SCons ou Android SDK/NDK, portanto não foi possível compilar o projeto C#, importar a cena pela engine, compilar a GDExtension Android, executar o workflow GitHub nem exportar/instalar APK. Os testes xUnit do analisador MP3 estão adicionados ao CI, mas ainda não foram executados aqui.

Também não houve teste em aparelho Android. Ainda é necessário validar o seletor SAF em aparelhos reais, a reprodução de cada formato no dispositivo, Bluetooth/latência, interrupções do Android, multitouch, safe area, FPS e temperatura. O projeto tem oito estados/telas principais (título, seleção, gameplay, pausa, contagem, resultados, calibração e configurações); tutorial dedicado, perfil/estatísticas/conquistas e editor visual de charts ainda não estão implementados como sistemas completos.

Consulte `VALIDATION_REPORT.md` e `docs/MUSIC_ANALYSIS_AND_IMPORT.md` para os detalhes e limites.
