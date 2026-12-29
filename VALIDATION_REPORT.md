# BEATFORGE — relatório de implementação e validação

Data: 29/12/2026. Projeto de origem: revisão anterior `BEATFORGE_REFINED_SOURCE.zip`. Esta rodada adiciona três MP3 enviados pelo usuário, importação de áudio local no runtime, analisador offline e validação de todos os charts.

## 1. Resumo verificável

| Item | Resultado desta revisão |
|---|---:|
| Faixas no catálogo empacotado | 5 (2 existentes + 3 enviadas agora) |
| Charts | 5 arquivos `.bfchart` |
| Dificuldades | 20 (Easy, Normal, Hard, Forge por faixa) |
| Eventos de nota | 4.133 |
| Formatos de importação do código | MP3, OGG Vorbis, WAV PCM/IEEE float |
| Persistência de faixas importadas | `user://songs/` + `index.json` local |
| Limites do importador | 50 MB e 8 minutos por arquivo |
| APK compilado nesta sessão | Não |
| Build Godot/.NET validado nesta sessão | Não |

Esta é uma atualização de código-fonte com verificações locais parciais. Ainda não é uma versão final de produção validada em Android.

## 2. Novas músicas recebidas

Os arquivos não continham metadados confiáveis de título/artista. O catálogo mantém nomes neutros, sem inventar artista ou gênero.

| Nome no jogo | Arquivo recebido | Bytes | Duração medida | BPM estimado |
|---|---|---:|---:|---:|
| Música enviada 01 | `ssstik.io_1798517502934.mp3` | 722.695 | 45,139592 s | 112,35 |
| Música enviada 02 | `ssstik.io_1798517487830.mp3` | 421.347 | 26,331375 s | 161,50 |
| Música enviada 03 | `ssstik.io_1798517468477.mp3` | 519.567 | 32,444082 s | 120,19 |

Os três MP3 foram copiados sem reencodificação para `Assets/Audio/imported_001.mp3`, `imported_002.mp3` e `imported_003.mp3`. O `ffprobe` confirmou duração e stream de áudio. Os SHA-256 registrados no manifesto são:

- `imported_001.mp3`: `17724853545295f76cd156936ef52b015824181fd59898cf36553b8b4e6d0790`
- `imported_002.mp3`: `62c8959eb0aa712aae5a8d3720d3b9e7d27bbb5db0d374ed0035349796b2019c`
- `imported_003.mp3`: `bb898f6562c74dc4360e669bf6f724d77396c14f4a294f488e515d84f1dda85f`

O BPM indicado acima é a estimativa que foi usada no catálogo e nos mapas empacotados. O novo analisador C# faz sua própria estimativa quando o jogador importa outra música durante a partida; resultados entre implementações podem divergir, principalmente por BPM em metade/dobro.

## 3. Charts empacotados

| Faixa | Easy | Normal | Hard | Forge | Total |
|---|---:|---:|---:|---:|---:|
| Faixa 01 | 290 | 579 | 789 | 860 | 2.518 |
| Faixa 02 | 88 | 176 | 274 | 315 | 853 |
| Música enviada 01 | 34 | 57 | 80 | 106 | 277 |
| Música enviada 02 | 28 | 48 | 62 | 81 | 219 |
| Música enviada 03 | 31 | 53 | 74 | 108 | 266 |
| **Total** | **471** | **883** | **1.279** | **1.470** | **4.133** |

O validador agora examina todos os `.bfchart` da pasta, não apenas arquivos `track_*.bfchart`. Nesta execução, os 5 charts e suas 20 dificuldades passaram por validação estrutural: JSON, ordem temporal, lanes 0–3, tipos permitidos, limite de duração, colisões de mesma lane/tempo, validade de Holds e margem final mínima de 130 ms. O balanceamento de pistas da Faixa 02 foi corrigido; os três charts novos também distribuem as notas entre as quatro pistas.

**Limite mantido de propósito:** todos os 4.133 eventos entregues são Tap. O motor de gameplay contém tratamento para Tap, Hold, Flick e Slide em charts que definam esses tipos, mas não converti ataques genéricos em gestos sustentados/direcionais sem evidência musical confiável. Os mapas continuam `automatic_chart=true` e `manually_verified=false`.

## 4. Importador local adicionado

### Fluxo no jogo

- Botão `+ IMPORTAR` na tela de seleção abre `FileDialog` nativo do Android, usando `ACCESS_FILESYSTEM`/SAF e filtros de MP3/WAV/OGG.
- O caminho selecionado é lido como bytes. O formato é detectado pelo conteúdo, não apenas pela extensão.
- A análise pesada roda numa tarefa em segundo plano; o armazenamento em `user://` e a criação do `AudioStream` são feitos no fluxo principal do Godot.
- O áudio original e o chart são salvos localmente; um índice JSON permite recarregar as faixas em execuções futuras.
- O `AudioStream` é reaberto por `LoadFromBuffer`, o chart é carregado novamente pelo `ChartParser` e os metadados/duração são comparados antes de inserir na biblioteca.
- O importador evita duplicatas pelo SHA-256 e limita a biblioteca a 16 faixas nesta versão.

### Decoders e formatos

| Formato | Decoder de análise | Reprodutor |
|---|---|---|
| MP3 | NLayer 3.1.1 | Godot `AudioStreamMP3` |
| OGG Vorbis | NVorbis 0.10.5 | Godot `AudioStreamOggVorbis` |
| WAV PCM/float32 | Decoder PCM próprio | Godot `AudioStreamWav` |

WAV comprimido, FLAC, AAC/M4A, Opus, OGG que não seja Vorbis e arquivos com mais de dois canais não são aceitos pelo importador atual. Um arquivo `.ogg` contendo Opus não deve ser tratado automaticamente como Vorbis.

### Analisador

- Decodifica para mono float e reamostra para 22.050 Hz.
- Aplica FFT de 2048 pontos com janela Hann e hop de 256 amostras.
- Calcula fluxo espectral positivo e linha de base por mediana local.
- Detecta picos com limiar adaptativo e distância mínima entre ataques.
- Estima BPM/fase por autocorrelação em uma faixa de 40–240 BPM.
- Cria quatro níveis de densidade; a preferência espectral de pista é suavemente compensada para evitar lanes praticamente vazias.
- Corrige o timestamp para o centro da janela FFT (as janelas são alinhadas à esquerda).
- Salva a confiança relativa e fase estimada no chart, sempre com sinalização de mapa automático não verificado.

### Limites do sincronismo

O gerador usa os ataques espectrais detectados, não apenas um metrônomo fixo. Isso costuma responder melhor a batidas e transientes claros. Ainda assim, um algoritmo de BPM global não resolve sozinho música com rubato, swing complexo, compassos irregulares, mudanças bruscas de andamento, introduções ambientes ou mixagens muito comprimidas. A confiança relativa do autocorrelograma não é uma porcentagem de acerto garantida. A calibração no dispositivo e revisão auditiva continuam necessárias.

## 5. Interface e biblioteca

- A seleção passou a exibir três músicas por página, com anterior/próxima, favoritos e botões de dificuldade/iniciar fora da área de cards.
- O botão de importação indica estado de análise e bloqueia uma segunda importação simultânea.
- Ao importar, a tela informa BPM estimado e confiança relativa.
- O gameplay sinaliza `MAPA AUTOMÁTICO · NÃO REVISADO` quando o chart não passou por revisão humana.
- A biblioteca local tenta validar caminho, SHA-derived ID, chart e duração antes de carregar uma faixa importada.

Essas mudanças corrigem o problema prático de uma tela desenhada para duas músicas, mas não substituem uma revisão visual do jogo rodando na tela do aparelho. A interface continua desenhada em `GameRoot.cs` e ainda não foi renderizada/inspecionada pela engine nesta sessão.

## 6. Sincronismo e decisão sobre Oboe/AAudio

O playback continua sob `AudioStreamPlayer` e `AudioConductor`, usando posição de playback, tempo desde o último mix e latência de saída, com calibração por usuário. A GDExtension C++ incluída é um analisador DSP, não um driver de áudio; não controla a saída do `AudioServer`.

Não foi adicionado um segundo player Oboe/AAudio em paralelo. Isso teria risco de duas linhas de tempo diferentes. Um backend Oboe real exigiria substituir/integrar o caminho de saída do Godot e só deve ser feito depois de estabelecer uma única fonte de clock e testar latência em Android. A atual revisão não afirma sincronização sample-accurate.

## 7. Testes realmente executados

| Verificação | Resultado | Evidência |
|---|---|---|
| `tools/verify_assets.py` | **PASSOU** | 5 faixas, 5 charts, catálogo, manifesto, duração/hash dos MP3 e SFX consistentes |
| `tools/validate_charts.py` | **PASSOU** | 5 charts / 20 dificuldades; timestamps, lanes, tipos, margens e ordem verificados |
| `bash tests/run_dsp_core_test.sh` | **PASSOU** | `DSP core test passed: 3 transient candidates; silence, short buffers, clipping and NaN/Inf guarded` |
| `python3 -m py_compile tools/*.py` | **PASSOU** | Todos os scripts Python compilam sintaticamente |
| Integridade dos três MP3 novos | **PASSOU** | `ffprobe`, tamanho e SHA-256 conferidos |
| xUnit de importação MP3 | **ADICIONADO, NÃO EXECUTADO AQUI** | `MusicImportTests.cs` inclui os três MP3 como fixtures e testes de decodificação/charts |
| Build C#/.NET principal | **PENDENTE** | .NET SDK não disponível neste ambiente |
| Importação/smoke test Godot | **PENDENTE** | Godot 4.4.1 .NET não disponível |
| GDExtension Android ARM64 | **PENDENTE** | SCons e Android NDK não disponíveis |
| APK Android | **NÃO GERADO** | Não houve exportação nem inspeção de APK |
| Teste em aparelho | **NÃO REALIZADO** | Não foi possível verificar SAF, reprodução, latência, Bluetooth, multitouch, FPS ou ciclo de vida Android |

## 8. Próximo bloqueio real

A pasta atual contém o workflow de GitHub Actions que prepara Godot 4.4.1 .NET, .NET 8, Android SDK/NDK e tenta exportar APK ARM64. A execução do workflow não foi feita nesta sessão: não havia repositório BEATFORGE acessível/remote configurado e não havia Godot/.NET/NDK local. Assim, não existe log de build nem APK para compartilhar.

Antes de declarar esta versão pronta para produção, é obrigatório executar o workflow, resolver erros reais de compilação, instalar o APK em Android físico e testar importação/reprodução/sincronismo com diferentes saídas de áudio. O editor visual de charts e a revisão manual das notas também permanecem como trabalho necessário.


## Revisão 10.0.0 — identidade C# e recuperação de inicialização

- Projeto declara explicitamente `dotnet/project/assembly_name="BeatForge"`, consistente com `BeatForge.csproj`, `BeatForge.sln` e `BeatForge.dll`.
- `Scenes/Main.tscn` usa `Scripts/StartupGuard.gd` para carregar dinamicamente `Scripts/GameRoot.cs`. Caso a assembly não esteja disponível, aparece um diagnóstico e botão de nova tentativa em vez de uma tela preta silenciosa.
- `GameRoot` protege inicialização, atualização e dispatch de input e converte exceções em estado de erro visível/logável.
- CI valida solução, assembly PE/CLI Debug, instanciação de `GameRoot`, marcador de inicialização, DLL publicado dentro do APK, cinco MP3s, charts e PCK.
- Versão Android: `10.0.0`, versionCode `1000`.

**Limite:** o sucesso do CI não substitui instalação e teste no aparelho Android real. Bluetooth, latência, permissões, safe area, temperatura e áudio físico precisam ser confirmados no dispositivo.
