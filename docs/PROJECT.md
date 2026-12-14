# Projeto: Otimizador CS2 + PC

Dec 14, 2026 · otavio

## Visão geral

O app é um otimizador para Windows que diagnostica o PC, aplica ajustes reversíveis e **prova com benchmark** se cada ajuste melhorou o CS2. Nome provisório: **FragBoost**. Público: jogadores de CS2 em Windows 10/11, interface em português.

### Objetivos

- Aumentar FPS médio e, principalmente, o **1% low** (estabilidade de frametime) no CS2.
- Reduzir input lag e travadas causadas por processos em segundo plano.
- Deixar o usuário entender o PC: o que está gargalando (CPU, GPU, RAM, configuração).
- Medir antes/depois de forma objetiva, sem promessas de "+200 FPS".

### Princípios inegociáveis

1. **Zero risco de VAC.** O app nunca toca na memória do `cs2.exe`, nunca injeta DLL e nunca altera arquivos do jogo (VPKs). Só mexe em arquivos de configuração que o próprio jogador poderia editar (`autoexec.cfg`, opções de inicialização, `cs2_video.txt`).
2. **Tudo é reversível.** Antes de qualquer mudança, o app salva o valor original e cria um ponto de restauração do Windows. Existe um botão "Desfazer tudo".
3. **Medido, não placebo.** Cada ajuste tem um nível de evidência (Comprovado, Situacional, Experimental). Experimentais ficam ocultos por padrão e só são recomendados se o benchmark mostrar ganho.
4. **Segurança do Windows intacta.** O app não desativa Defender, Windows Update, firewall nem mitigações de CPU.
5. **Transparência.** Cada ajuste mostra o que muda, por que, o risco e se precisa reiniciar.

## Stack e arquitetura

Stack escolhida: **C# / .NET 10 (LTS) + WPF** (a versão original citava .NET 8, cujo suporte acabou em 10/11/2026), porque é a forma mais direta de mexer em registro, WMI, serviços, energia e processos do Windows, sem camadas extras.

| Camada | Tecnologia | Motivo |
|---|---|---|
| Interface | WPF + biblioteca WPF-UI (visual Fluent) + CommunityToolkit.Mvvm | Visual moderno, tema escuro, MVVM simples |
| Lógica | .NET 10, injeção de dependência (Microsoft.Extensions.Hosting) | Testável e modular |
| Sistema | Microsoft.Win32.Registry, System.Management (WMI), P/Invoke | Acesso nativo ao Windows |
| FPS e frametime | PresentMon (Intel, código aberto, via ETW) | Mede sem injetar nada no jogo |
| Sensores | LibreHardwareMonitorLib (versão sem driver WinRing0) ou NVAPI/ADLX | Temperaturas e clocks |
| Dados | SQLite (Microsoft.Data.Sqlite) + Serilog | Histórico e logs locais |
| Gráficos | Desenho próprio em WPF (`FrametimeChart`) | Frametime e comparações. O LiveCharts2 2.2 foi descartado em 14/12/2026: depende de pacotes só para .NET Framework (OpenTK 3, SkiaSharp.Views.WPF 3) |
| Testes | xUnit + FluentAssertions | Motor de ajustes testado |
| Instalador | Inno Setup ou MSIX, binário assinado | Distribuição |

O app roda como administrador (manifesto `requireAdministrator`), pois quase todo ajuste exige isso. Numa versão futura, a interface pode rodar sem privilégio e falar com um serviço elevado por named pipe.

### Arquitetura · 5 projetos, 1 motor central

**A interface nunca toca o sistema: tudo passa pelo motor de ajustes.**

```
┌──────────────────────────────────────────────────────────────────────────┐
│ FragBoost.App (WPF + MVVM)                                               │
│ Telas: Painel, Diagnóstico, CS2, Windows, Game Booster, Benchmark,       │
│        Rede, Backups                                                     │
└──────────────────────────────────┬───────────────────────────────────────┘
                                   ▼
┌──────────────────────────────────────────────────────────────────────────┐
│ FragBoost.Core: motor de ajustes                                         │
│ Detect, Apply, Verify, Revert para cada ajuste; grava snapshot antes de  │
│ mudar qualquer coisa                                                     │
└──────────┬───────────────────────────┬───────────────────────────┬───────┘
           ▼                           ▼                           ▼
┌──────────────────────┐ ┌──────────────────────────┐ ┌──────────────────────┐
│ FragBoost.Windows    │ │ FragBoost.Cs2            │ │ FragBoost.Telemetry  │
│ Registro, energia,   │ │ Acha Steam e CS2, edita  │ │ PresentMon (FPS,     │
│ serviços,            │ │ autoexec, opções de      │ │ frametime), sensores │
│ processos,           │ │ início e cs2_video.txt   │ │ de temperatura, uso  │
│ inicialização, WMI,  │ │                          │ │ de CPU, GPU e RAM    │
│ pontos de restauração│ │                          │ │                      │
└──────────────────────┘ └────────────┬─────────────┘ └──────────────────────┘
                                      ▼
┌──────────────────────────────────────────────────────────────────────────┐
│ Armazenamento local (%AppData%\FragBoost)                                │
│ SQLite: snapshots, histórico de ajustes, sessões de benchmark · logs     │
│ Serilog                                                                  │
└──────────────────────────────────────────────────────────────────────────┘
```

A interface só conversa com o motor; o motor grava o snapshot no SQLite antes de chamar qualquer módulo que altere o sistema.

## Módulos e funcionalidades

São 9 módulos; o diferencial é o Benchmark A/B, que mostra em números se cada ajuste valeu a pena.

### 1. Diagnóstico do sistema

Varredura em menos de 10 segundos que gera uma **nota de 0 a 100** e uma lista de problemas com botão "Corrigir".

- **Hardware:** CPU, GPU, RAM (quantidade, canais, velocidade configurada vs. nominal para detectar XMP/EXPO desligado), disco onde o CS2 está (SSD ou HD).
- **Monitor:** resolução e taxa de atualização atual vs. máxima suportada (pega o caso comum de monitor 144/240 Hz rodando a 60 Hz).
- **Drivers:** versão do driver de vídeo e idade; link para a página oficial da NVIDIA, AMD ou Intel.
- **Windows:** versão, plano de energia, Modo de Jogo, HAGS, Game DVR, Integridade da Memória (VBS), apps na inicialização, uso de RAM em repouso.
- **Gargalo:** durante uma sessão de jogo, compara uso de CPU por núcleo e uso de GPU para dizer se o limite é CPU ou GPU.

### 2. CS2

- **Detecção automática:** lê o caminho da Steam no registro, depois `libraryfolders.vdf` para achar a pasta do CS2 e as contas em `userdata`.
- **Gerenciador de autoexec:** cria e edita `game/csgo/cfg/autoexec.cfg` com editor visual (fps_max, rede, áudio) e modo texto. Garante `+exec autoexec` nas opções de inicialização.
- **Opções de inicialização:** editor com explicação de cada opção; grava em `localconfig.vdf` somente com a Steam fechada (o app avisa e oferece fechar).
- **Presets de vídeo:** perfis "FPS máximo", "Competitivo equilibrado" e "Qualidade", aplicados em `cs2_video.txt`, com backup do original.
- **Limpeza de cache de shader** (opcional, com aviso de que as primeiras partidas podem travar enquanto o cache é refeito).

### 3. Otimização do Windows

Catálogo de ajustes, cada um com Detectar, Aplicar, Verificar e Reverter.

| Ajuste | Evidência | Reinicia? |
|---|---|---|
| Plano de energia Alto desempenho / Desempenho máximo | Comprovado | Não |
| Modo de Jogo ligado | Comprovado | Não |
| Taxa de atualização do monitor no máximo | Comprovado | Não |
| GPU de alto desempenho para cs2.exe (notebooks híbridos) | Comprovado | Não |
| Desligar gravação em segundo plano (Game DVR) | Comprovado | Não |
| Desligar "Aumentar precisão do ponteiro" | Comprovado (mira) | Não |
| Gerenciador de apps na inicialização | Situacional | Sim |
| Agendamento de GPU acelerado por hardware (HAGS) | Situacional | Sim |
| Desativar otimizações de tela cheia no cs2.exe | Situacional | Não |
| Efeitos visuais do Windows no mínimo | Situacional | Não |
| Desligar Integridade da Memória (VBS) | Situacional, reduz segurança: exige confirmação dupla | Sim |
| Ajustes de rede (Nagle, NetworkThrottlingIndex) | Experimental | Sim |

### 4. Game Booster

Ativa sozinho quando detecta `cs2.exe` (evento de início de processo via WMI) e desfaz tudo quando o jogo fecha.

- Fecha ou suspende apps escolhidos pelo usuário (lista branca e negra).
- Troca para o plano de energia de jogo e volta ao original depois.
- Prioridade do processo do CS2 em "Acima do normal" (opcional).
- Limpa a lista de memória standby quando passa de um limite (como o ISLC).
- Pausa tarefas pesadas: OneDrive, indexação e atualizações de apps, quando possível.

### 5. Monitor de desempenho

- FPS médio, 1% low, 0,1% low e gráfico de frametime via PresentMon.
- Temperatura e clock de CPU e GPU, uso de RAM e VRAM.
- **Sem overlay dentro do jogo** (overlay exige injeção). Os dados aparecem numa janela compacta "sempre no topo" para segundo monitor e num relatório ao fim da sessão.

### 6. Benchmark A/B (diferencial)

1. Usuário abre um mapa de benchmark da Oficina e aperta "Gravar" (ou atalho global).
2. O app grava 60 a 120 segundos com PresentMon.
3. Aplica os ajustes, repete o teste.
4. Mostra antes vs. depois: FPS médio, 1% low, variação de frametime, com aviso se a diferença está dentro da margem de erro (rodar 3 vezes e usar a mediana).

### 7. Rede

- Teste de ping, jitter e perda de pacotes contra servidores de referência.
- Leitura do adaptador (cabo ou Wi-Fi, velocidade do link) com dicas; mudanças no adaptador só como Experimental.

### 8. Limpeza

Arquivos temporários do Windows e do usuário, cache de shaders (opcional), logs antigos de drivers. Sempre mostra o tamanho antes de apagar e manda para a Lixeira quando possível.

### 9. Backups e restauração

- Ponto de restauração do Windows antes do primeiro ajuste de cada sessão.
- Snapshot em JSON de todo valor alterado (chave, valor antigo, valor novo, data).
- Tela com histórico e botões "Desfazer este" e "Desfazer tudo".
- Exportar e importar perfis completos.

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

## Estrutura de pastas e modelo de dados

Uma solução .NET com 6 projetos; cada ajuste é uma classe que implementa a mesma interface `ITweak`.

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
├─ docs/PROJECT.md           # este documento
└─ CLAUDE.md                 # regras para o Claude Code
```

### Contrato de um ajuste

```csharp
public interface ITweak
{
    string Id { get; }                  // "windows.power.highperf"
    string Name { get; }                // texto em PT-BR
    string Description { get; }
    TweakCategory Category { get; }     // Windows, Cs2, Rede, Limpeza
    RiskLevel Risk { get; }             // Baixo, Medio, Alto
    Evidence Evidence { get; }          // Comprovado, Situacional, Experimental
    bool RequiresReboot { get; }

    Task<TweakState> DetectAsync();     // Aplicado, NaoAplicado, NaoSuportado
    Task<Snapshot> CaptureAsync();      // valores originais
    Task ApplyAsync();
    Task<bool> VerifyAsync();
    Task RevertAsync(Snapshot original);
}
```

### Tabelas SQLite

| Tabela | Campos principais |
|---|---|
| snapshots | id, tweak_id, valores_originais (JSON), criado_em |
| historico | id, tweak_id, acao (aplicar/reverter), resultado, criado_em |
| sessoes_benchmark | id, rotulo, fps_medio, low_1, low_01, frametime_p99, csv_path, criado_em |
| perfis | id, nome, lista_de_tweaks (JSON), autoexec, preset_video |
| config | chave, valor |

## Interface

Tema escuro com destaque laranja, menu lateral fixo e um fluxo principal de um clique: **Analisar → Revisar → Aplicar → Medir**.

| Tela | O que mostra |
|---|---|
| Painel | Nota do PC (0 a 100), gargalo atual, últimos FPS médio e 1% low, botão grande "Otimizar" |
| Diagnóstico | Problemas encontrados, cada um com explicação e "Corrigir" |
| CS2 | Conta Steam detectada, editor de autoexec, opções de inicialização, presets de vídeo |
| Windows | Catálogo de ajustes em cartões com chave liga/desliga, selos de risco e evidência, filtro por categoria |
| Game Booster | Liga/desliga automático, lista de apps para fechar, plano de energia de jogo |
| Benchmark | Botão Gravar, lista de sessões, gráfico de frametime, comparador A/B lado a lado |
| Rede | Teste de ping, jitter e perda, dados do adaptador |
| Limpeza | Tamanho de cada grupo de arquivos e envio para a Lixeira (tela acrescentada na Fase 5) |
| Backups | Histórico de mudanças, Desfazer este, Desfazer tudo, exportar perfil |
| Configurações | Idioma, iniciar com o Windows, atalho de gravação, modo Simular, mostrar Experimentais |

### Regras de UX

- Linguagem simples: "Seu monitor suporta 165 Hz, mas está em 60 Hz" em vez de jargão.
- Todo ajuste mostra antes da aplicação: o que muda, risco, se reinicia.
- Nenhuma ação destrutiva sem confirmação; nada é aplicado ao abrir o app.
- Ícone na bandeja do sistema com status do Game Booster.

## Roadmap

Cinco fases em sequência; cada uma só começa quando os critérios de aceite da anterior passam.

1. **Fundação:** solução, DI, tema escuro, navegação, SQLite, Serilog, `ITweak`, `TweakEngine`, `SnapshotService`, ponto de restauração.
   - [x] App abre como admin e navega entre todas as telas (vazias)
   - [x] Um ajuste de exemplo aplica, verifica e reverte com teste unitário passando
2. **Diagnóstico + ajustes do Windows:** scanner completo, nota do PC, os 6 ajustes "Comprovado" da tabela, tela Backups.
   - [x] Scanner roda em menos de 10 s e detecta monitor em Hz abaixo do máximo
   - [x] "Desfazer tudo" restaura todos os valores originais
3. **CS2:** detecção Steam/CS2, autoexec, opções de inicialização, presets de vídeo, Game Booster.
   - [x] Acha o CS2 em biblioteca fora do disco C:
   - [x] Game Booster ativa ao abrir o cs2.exe e desfaz ao fechar
4. **Telemetria e Benchmark A/B:** PresentMon, sensores, janela compacta, comparador.
   - [ ] FPS médio e 1% low batem com o CapFrameX ou o PresentMon puro (diferença < 2%). Os números saem do próprio CSV do PresentMon (coluna MsBetweenPresents) e as fórmulas têm teste; falta a conferência com uma gravação real do CS2 importada no CapFrameX.
   - [x] Comparador avisa quando a diferença está na margem de erro
5. **Rede, limpeza e lançamento:** módulos Rede e Limpeza, ajustes Situacionais e Experimentais, instalador assinado, atualização automática.
   - [ ] Instalador funciona em Windows 10 22H2 e Windows 11 limpos. O instalador é gerado (`build\Build-Installer.ps1`, self-contained, exige Windows 10 22H2 ou mais novo); falta instalar numa máquina virtual limpa de cada sistema.
   - [x] Nenhum alerta do Defender no instalador (verificação do `MpCmdRun` feita pelo próprio script de build). O instalador ainda sai sem assinatura digital: o SmartScreen avisa "editor desconhecido" até haver um certificado.

## Observações em aberto

**Antes de começar, confirme:** o caminho exato do `cs2_video.txt` e se o CS2 ainda executa `autoexec.cfg` sem `+exec` (isso muda com atualizações do jogo). Validar na máquina do usuário na Fase 3.

**Validado em 14/12/2026 (Fase 3), na máquina do usuário:**

- `cs2_video.txt` fica em `Steam\userdata\<conta>\730\local\cfg\cs2_video.txt` (não existe em `game\csgo\cfg`). As chaves conferem com as dos presets (`setting.msaa_samples`, `setting.videocfg_shadow_quality`, `setting.r_low_latency` etc.).
- `autoexec.cfg` fica em `game\csgo\cfg\autoexec.cfg` dentro da pasta do CS2.
- Se o CS2 executa o autoexec sem `+exec` não dá para confirmar sem abrir o jogo; o app segue a especificação e oferece `+exec autoexec` nas opções de inicialização.
- Limpeza do cache de shader e limpeza da memória standby ficaram para a Fase 5 (módulo Limpeza).

**Fase 4 (14/12/2026):**

- PresentMon 2.6.1 oficial (release de 04/12/2026), assinado pela Intel, em `tools/presentmon` com o SHA-256 publicado pelo GitHub; o app confere o hash antes de cada execução. Roda com `--no_track_input` (não rastreia teclado nem mouse).
- O PresentMon só grava com o app como administrador; sem isso ele não gera o CSV. A validação do formato do CSV foi feita pela documentação oficial da 2.6.1, porque a sessão de desenvolvimento não roda elevada.
- Definições: FPS médio = quadros ÷ tempo total; 1% low e 0,1% low = FPS médio do 1% e do 0,1% de quadros mais lentos; frametime p99; variação = desvio padrão do frametime. Margem de erro = a maior entre a variação das gravações de cada lado e um mínimo por métrica (3% no FPS médio, 5% no 1% low, 10% no 0,1% low e na variação).
- Sensores: LibreHardwareMonitorLib 0.9.6, que não traz o WinRing0 nem instala driver. Só CPU, placa de vídeo e memória são lidas. A temperatura e o clock da CPU ficam indisponíveis se o PawnIO não estiver instalado (o app não instala).
- Atalho global do benchmark: Ctrl+Shift+F9 (RegisterHotKey, não é hook de teclado).

**Fase 5 (14/12/2026):**

- Ajustes novos: HAGS, otimizações de tela cheia do cs2.exe, efeitos visuais no mínimo, Integridade da Memória (VBS) e apps na inicialização (Situacionais); Nagle e NetworkThrottlingIndex (Experimentais, só aparecem com a opção ligada).
- VBS: o motor recusa aplicar sem a segunda confirmação (`ISecurityReducingTweak`), a tela explica o risco e avisa que FACEIT e Vanguard podem exigir a opção ligada. Se a opção estiver travada pelo UEFI ou por política, o ajuste aparece como "não se aplica".
- Apps na inicialização usam o mesmo mecanismo do Gerenciador de Tarefas (`StartupApproved`): a entrada do programa nunca é apagada. Programas de segurança, do Windows e anti-cheats não são desligados; a Steam pode ser.
- Game Booster: pausa da indexação (só o serviço `WSearch`, numa lista fechada; Defender, firewall e Windows Update nunca) e liberação da memória em espera com os limites do ISLC (mais de 1 GB em espera e menos de 1 GB livre, conferido a cada 5 s). As duas opções vêm desligadas. A pausa do OneDrive é feita pela lista de apps para fechar; a pausa de atualizações de apps não foi feita.
- Rede: 30 pings por endereço (roteador, 1.1.1.1, 8.8.8.8 e um endereço opcional), com média, mínimo e máximo, oscilação (média da diferença entre respostas seguidas) e perda. O Wi-Fi é lido do `netsh wlan show interfaces` sem guardar o nome da rede.
- Limpeza: não passa pelo `TweakEngine` porque não há valor para restaurar; o desfazer é a Lixeira. Itens mexidos nas últimas 24 horas ficam, e o cache de shader só é limpo com o CS2 fechado. Os "logs antigos de drivers" viraram as sobras dos instaladores da AMD e da NVIDIA.
- Iniciar com o Windows: tarefa do Agendador de Tarefas (abre como administrador sem o UAC a cada login), com `--minimized`. O desinstalador apaga a tarefa.
- Atualização: opcional e desligada por padrão. Consulta só `api.github.com/repos/<repositório>/releases/latest`, no máximo uma vez por dia; baixar e instalar sempre pede confirmação; o instalador só abre se o SHA-256 conferir (campo `digest` da release ou arquivo `.sha256`). O repositório é definido no build (`-UpdateRepository dono/nome`); sem ele, o app diz que a atualização não está configurada.
- Instalador: Inno Setup 6.7.3, self-contained (não precisa instalar o .NET), em português. Assinatura com `signtool` só quando `FRAGBOOST_CERT_THUMBPRINT` está definida.
- Não feito nesta fase: exportar e importar perfis (tela Backups).
