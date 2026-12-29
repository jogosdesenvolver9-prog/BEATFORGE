# BEATFORGE 10.0.0

## Correções críticas
- Identidade .NET alinhada explicitamente em ProjectSettings, solução, csproj e DLL com o nome exato `BeatForge`.
- Novo bootstrap GDScript com tela de diagnóstico e retry se o runtime C# não carregar.
- Proteções no início, atualização e input do GameRoot para trocar exceções não tratadas por estado de erro visível.
- Build exige assembly Debug válida; o APK precisa conter BeatForge.dll e metadados do runtime.

## Upgrade visual e de conteúdo
- Cinco faixas locais preservadas byte a byte.
- Cinco charts / vinte dificuldades mantidos; nenhum evento de nota foi reescrito.
- Capas vetoriais originais e individuais para as três músicas enviadas.
- Fundo aurora redesenhado com camadas de energia, grade e pulso.

## Build
- Godot 4.4.1 .NET, .NET 8, GDExtension C++17 e Android ARM64.
- SDK/NDK instalados no runner CI em versões fixadas; ferramentas não são copiadas para o APK.
- Artefatos: APK, PCK e ZIP fonte 10.0.

## Limites
- Charts continuam automáticos, não revisados manualmente e Tap-only.
- A sincronização usa relógio AudioServer/Godot, offsets por faixa e calibração do dispositivo; não promete precisão sample-accurate em todo hardware.
- Instalação e teste em aparelho Android ainda são necessários para validar latência, safe area, temperatura e reprodução.
