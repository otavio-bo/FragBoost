# FragBoost — regras para o Claude Code

Otimizador de Windows para CS2. A especificação completa está em `docs/PROJECT.md`; leia antes de implementar qualquer fase.
Pedido padrão de trabalho: "Implemente a Fase N do docs/PROJECT.md seguindo o CLAUDE.md". Implemente uma fase por vez.

## Stack

| Camada | Tecnologia |
|---|---|
| Interface | WPF + WPF-UI (visual Fluent) + CommunityToolkit.Mvvm |
| Lógica | .NET 10 (LTS), injeção de dependência (Microsoft.Extensions.Hosting) |
| Sistema | Microsoft.Win32.Registry, System.Management (WMI), P/Invoke |
| FPS e frametime | PresentMon (Intel, código aberto, via ETW) |
| Sensores | LibreHardwareMonitorLib 0.9.6 (sem driver WinRing0; nunca instala driver) |
| Dados | SQLite (Microsoft.Data.Sqlite) + Serilog |
| Gráficos | Desenho próprio em WPF (`FrametimeChart`); LiveCharts2 descartado por depender de pacotes .NET Framework |
| Testes | xUnit + FluentAssertions 7.x (fixado: a 8.x tem licença comercial) |
| Instalador | Inno Setup 6 (`installer/FragBoost.iss`), self-contained; assinatura opcional com signtool |

- Alvo `net10.0-windows` para todos os projetos (definido em `Directory.Build.props`, com warnings tratados como erro). Pacotes Microsoft.* na linha 10.0.x.
- Decisão de 14/12/2026: .NET 10 LTS em vez do .NET 8 da especificação, porque o suporte do .NET 8 acabou em 10/11/2026.
- Textos da interface em português do Brasil.
- O app roda como administrador (manifesto `requireAdministrator`).
- A interface nunca toca o sistema: tudo passa pelo `TweakEngine` em `FragBoost.Core`, que grava o snapshot no SQLite antes de chamar qualquer módulo que altere o sistema.
- Todo ajuste implementa `ITweak` (contrato em `docs/PROJECT.md`) e tem teste unitário de aplicar, verificar e reverter.
- Dados locais em `%AppData%\FragBoost` (SQLite + logs Serilog).

## Comandos

```powershell
dotnet build FragBoost.slnx
dotnet test FragBoost.slnx
dotnet run --project src/FragBoost.App   # abre o prompt do UAC (requireAdministrator)
.\build\Build-Installer.ps1 [-UpdateRepository dono/nome]   # gera artifacts\FragBoost-Setup-x.y.z.exe
```

## Convenções do motor

- `ITweak` tem, além do contrato da especificação, `WhatChanges` (texto em linguagem simples do que é alterado, mostrado no cartão do ajuste). `Description` explica por que o ajuste ajuda.
- Ajustes de valores DWORD no registro herdam de `RegistryDwordTweak` (FragBoost.Windows/Tweaks), declaram a lista `Settings` (`RegistryDwordSetting`: hive, chave, valor, valor desejado e como tratar valor ausente) e acessam o registro só por `IRegistryAccess`.
- Ajustes que mexem em outra coisa usam uma interface de sistema com fake nos testes: `IPowerPlanService`, `IDisplayService`, `IMouseSettings`, `IGpuAdapterInfo`, `ICs2Locator`. Fakes em `tests/FragBoost.Tests/Fakes/SystemFakes.cs`; os 6 ajustes reais montados sobre fakes em `Phase2Tweaks`.
- IDs de ajustes usados pelo diagnóstico ficam em `KnownTweakIds` (Core). Regras de diagnóstico ficam no `DiagnosticsAnalyzer` (puro, testado com `SystemFacts` montados à mão); o `SystemScanner` só coleta dados, em paralelo e com tempo limite por parte.
- Ajustes sob demanda (alvo escolhido na hora: arquivo de uma conta Steam, lista de apps, processo do jogo) implementam `IOnDemandTweak`: ficam fora do catálogo da tela Windows e o motor desfaz capturando as mesmas chaves do snapshot. São registrados com `AddOnDemandTweak<T>` em `App.ConfigureServices`. Exemplos: `AutoexecTweak`, `VideoConfigTweak`, `LaunchOptionsTweak` (FragBoost.Cs2) e os ajustes do Game Booster (FragBoost.Windows/Tweaks/BoosterTweaks.cs).
- O Game Booster guarda o id dos snapshots que ele aplicou (`TweakResult.SnapshotId`) e desfaz só esses com `TweakEngine.RevertChangeAsync`; nunca desfaz uma mudança permanente do usuário.
- Processos: só `IProcessControl`/`IProcessWatcher`. Abrir processos só com PROCESS_QUERY_LIMITED_INFORMATION, PROCESS_SET_INFORMATION ou PROCESS_TERMINATE; nunca permissão de leitura ou escrita de memória, e nunca `Process.MainModule`. `ProtectedProcesses` lista o que nunca é fechado (Windows, segurança, Steam, cs2, anti-cheats).
- Arquivos da Steam: o `localconfig.vdf` é editado só pelo `VdfTextEditor` (troca um valor, o resto do arquivo fica igual), com a Steam fechada e cópia `.fragboost-backup` antes da primeira mudança. `cs2_video.txt` só com o CS2 fechado. Presets só trocam chaves que já existem no arquivo.
- Testes que mexem com arquivos da Steam usam pasta temporária; testes de processo real usam uma cópia do ping.exe com outro nome, nunca o cs2.exe.
- Telemetria (FragBoost.Telemetry): o PresentMon só roda pelo `PresentMonCapture`, que confere o SHA-256 (`PresentMonBinary`) antes de cada execução e passa `--no_track_input`. Para trocar de versão, atualize o binário em `tools/presentmon`, o `.sha256`, o README de lá e as constantes do `PresentMonBinary`. Testes usam `FakeFrameCapture` e `FakeSensorService` (Fakes/TelemetryFakes.cs), nunca o PresentMon real.
- Números de FPS só pelo `FrameAnalyzer` (fórmulas documentadas em docs/PROJECT.md) e comparação só pelo `BenchmarkComparer`. Gravações ficam em `%AppData%\FragBoost\benchmarks` e na tabela `sessoes_benchmark`; o rótulo da gravação é o grupo da comparação.
- Ajustes que reduzem a segurança implementam `ISecurityReducingTweak` (texto `SecurityWarning`). O motor devolve `PrecisaConfirmacao` se `ApplyAsync` não receber `securityRiskAccepted: true`; a tela pede a segunda confirmação.
- Interfaces de sistema da Fase 5, todas com fake em `Fakes/Phase5Fakes.cs`: `IVisualEffects`, `IServiceControl` (só os serviços de `AllowedServices`), `IMemoryLists`, `IAutoStart`, `IPinger`, `INetworkAdapterInfo`, `IRecycleBin`.
- Limpeza só pelo `CleanupService`: manda para a Lixeira, nunca apaga fora das pastas do alvo nem itens mexidos dentro do `MinimumAge`, e registra no histórico com o id `limpeza`. Testes usam pasta temporária e `FakeRecycleBin`.
- Rede só envia ping (ICMP) para os endereços da tela. Atualização só consulta as releases do repositório definido no build e é desligada por padrão. Fora isso, o app não acessa a internet.
- Instalador: `build\Build-Installer.ps1` (testes, publish self-contained numa pasta temporária curta, assinatura opcional, Inno Setup, SHA-256 e verificação no Defender). Saída em `artifacts\`.
- Mudança no banco: suba `FragBoostDatabase.SchemaVersion` e acrescente um passo de migração (nunca altere o script de uma versão já publicada); teste a migração a partir de um banco da versão anterior.
- A interface fala com o motor pelos ViewModels; nenhum ViewModel chama serviço de sistema direto (só o `ISystemScanner`, que é só leitura).
- Todo ajuste novo é registrado em `App.ConfigureServices` (`services.AddSingleton<ITweak, MeuAjuste>()`).
- Todo ajuste novo ganha um teste que chama `TweakContract.ApplyVerifyRevertAsync` sobre o `InMemoryRegistry` (nunca o registro real do PC). Testes no registro real só numa chave descartável em `HKCU\Software\FragBoost.Tests`.
- O ponto de restauração nos testes é sempre o `FakeRestorePointService`.
- Testes de interface ligam `App.IsUnderTest` antes de criar o `App`: o app não inicia de verdade (não toca em `%AppData%\FragBoost`) e erros de interface derrubam o teste em vez de abrir uma caixa de diálogo. Todo teste que abre janela usa `AppPaths` temporário com o banco inicializado.

## Estrutura de pastas

```
FragBoost/
├─ src/
│  ├─ FragBoost.App/         # WPF: Views, ViewModels, Themes, App.xaml
│  ├─ FragBoost.Core/        # ITweak, TweakEngine, SnapshotService, modelos
│  ├─ FragBoost.Windows/     # Tweaks/ (um arquivo por ajuste), Power, Registry, Processes, Wmi
│  ├─ FragBoost.Cs2/         # SteamLocator, VdfParser, AutoexecService, VideoPresetService
│  └─ FragBoost.Telemetry/   # PresentMonSession, SensorService, BenchmarkAnalyzer
├─ tests/
│  └─ FragBoost.Tests/
├─ tools/presentmon/         # binário oficial + hash SHA-256
├─ installer/                # FragBoost.iss (Inno Setup)
├─ build/                    # Build-Installer.ps1
├─ docs/PROJECT.md           # especificação
└─ CLAUDE.md                 # este arquivo
```

## Regras de segurança

O Claude Code deve tratar esta lista como requisito: qualquer funcionalidade que quebre uma regra fica fora do app.

### Proibido (risco de VAC ou de dano ao PC)

- Ler ou escrever na memória do `cs2.exe`, injetar DLL, usar hooks de DirectX/Vulkan ou overlay dentro do jogo.
- Alterar arquivos do jogo (VPK, binários) ou usar `-insecure` e `-allow_third_party_software` por padrão.
- Desativar Windows Defender, firewall, Windows Update ou mitigações de CPU (Spectre/Meltdown).
- Baixar e executar binários de sites de terceiros. Dependências vêm do NuGet ou de releases oficiais no GitHub, com hash verificado.
- Instalar drivers automaticamente. O app só indica o link oficial.
- Mexer no BIOS, overclock ou undervolt.

### Obrigatório

- Snapshot antes de cada mudança; revert testado para cada ajuste (teste unitário que aplica, verifica e reverte).
- Ajustes que reduzem segurança (VBS) pedem confirmação dupla e explicam o risco em linguagem simples.
- Modo "Simular": mostra tudo o que seria alterado sem aplicar.
- Log de cada ação com data, valor antigo e novo.
- Nenhum dado sai do PC. Sem telemetria, sem conta, sem servidor.

**Nunca implemente nada que leia ou escreva memória do cs2.exe, injete código ou altere arquivos do jogo.**
