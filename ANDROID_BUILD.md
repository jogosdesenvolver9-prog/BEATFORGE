# Build Android ARM64 — BEATFORGE

O projeto Godot fica na raiz do repositório: `project.godot`, `BeatForge.sln`, `BeatForge.csproj`, `Assets/`, `Scenes/`, `Scripts/`, `Native/`, `tests/` e `tools/`. Não mova esses diretórios para um subprojeto.

## SDK e NDK Android

O SDK/NDK **não é copiado para o repositório**. Eles ocupam muito espaço, dependem do sistema operacional e são instalados de forma reproduzível no runner do GitHub Actions. A workflow fixa:

- JDK 17
- Android Platform 34
- Android Build Tools 34.0.0
- Android NDK 23.2.8568313
- CMake 3.10.2.4988404
- Godot 4.4.1 .NET / .NET SDK 8
- godot-cpp branch `godot-4.4-stable`

Isso evita colocar centenas de megabytes/GB de ferramentas no histórico Git. Para desenvolvimento local, instale as mesmas versões no Android Studio/SDK Manager e configure o caminho no EditorSettings do Godot.

## Exportação .NET

O arquivo `BEATFORGE.sln` precisa permanecer ao lado de `project.godot` e `BeatForge.csproj`. O plugin de exportação C# do Godot procura essa solução; sem ela, o APK pode ser criado contendo os arquivos `.cs` como texto, mas sem a assembly executável do jogo. O CI valida a solução e exige `assets/.godot/mono/publish/arm64/BeatForge.dll` com assinatura PE/CLI dentro do APK.

O preset `Android ARM64` usa os templates Mono .NET pré-compilados do mesmo Godot 4.4.1. O workflow normaliza os APKs `android_monoDebug.apk` e `android_monoRelease.apk` para os nomes padrão que o exportador procura (`android_debug.apk` e `android_release.apk`). O Gradle Build fica desativado para esse caminho de templates prontos; não configure os overrides de min/target SDK exclusivos de Gradle.

O preset da versão 10.0.0 usa versionCode 1000. O APK de CI é assinado com uma chave debug efêmera e serve apenas para teste. Não use essa chave para publicar na Play Store. Uma publicação real exige uma chave de release privada e configuração de assinatura protegida por GitHub Secrets.

## Verificações antes do APK

A workflow verifica explicitamente `dotnet/project/assembly_name=BeatForge`, `BeatForge.sln`, `BeatForge.csproj` e a classe `BeatForge.GameRoot`. Ela compila Debug/Release, valida o DLL PE/CLI gerado, executa a cena com o bootstrap GDScript e exige os marcadores `BEATFORGE_BOOTSTRAP_READY` e `BEATFORGE_RUNTIME_READY`. A workflow valida catálogo/manifesto/charts, executa teste DSP nativo e testes C#, compila a GDExtension Android ARM64, importa o projeto Godot, compila C#, executa um smoke test headless e então exporta/inspeciona o APK. O APK só é considerado gerado quando o artefato `BEATFORGE-10.0-Android-arm64-debug.apk` aparece no job e passa em `tools/verify_apk.py`.

## Acesso ao artefato

Abra o repositório no GitHub → Actions → selecione a execução `BEATFORGE Android ARM64` concluída com sucesso → seção Artifacts → baixe `BEATFORGE-Android-arm64-debug-and-logs`.

## Artefatos completos do CI

Uma execução aprovada publica:
- `BEATFORGE-10.0-Android-arm64-debug.apk`: APK Android ARM64 para teste.
- `BEATFORGE-10.0-content.pck`: PCK Godot separado para inspeção/atualizações de conteúdo. O APK ainda incorpora sua própria cópia dos recursos sob `assets/`.
- `BEATFORGE-10.0-source.zip`: árvore-fonte completa, mantendo projeto, cinco MP3s e os cinco charts no diretório raiz esperado.

O CI gera `Assets/AudioAlignment.json` a partir dos MP3s reais, procurando uma correção global de fase por faixa contra picos espectrais. O processo é conservador: correções com baixa confiança são descartadas e os arquivos .bfchart originais não são regravados. A calibração no dispositivo continua necessária, especialmente com Bluetooth.
