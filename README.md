# FragBoost

Otimizador de Windows 10 e 11 para Counter-Strike 2, em português do Brasil.

- **Diagnóstico** do PC com nota de 0 a 100 e explicação de cada problema.
- **Ajustes do Windows** em cartões com risco, evidência (Comprovado, Situacional, Experimental) e o que muda. Tudo pode ser desfeito.
- **CS2:** autoexec, opções de inicialização e presets de vídeo, sem tocar nos arquivos do jogo.
- **Game Booster:** ativa quando o CS2 abre e desfaz tudo quando ele fecha.
- **Benchmark A/B** com PresentMon: FPS médio, 1% low e frametime, avisando quando a diferença está na margem de erro.
- **Rede** (ping, oscilação e perda) e **Limpeza** (temporários e cache de shader, sempre para a Lixeira).

## Segurança

- Nunca lê nem escreve na memória do `cs2.exe`, não injeta código, não usa overlay e não altera arquivos do jogo.
- Não desliga Defender, firewall, Windows Update nem mitigações de CPU, e não instala drivers.
- Snapshot dos valores originais antes de cada mudança, histórico de tudo e modo **Simular**.
- Nenhum dado sai do PC: sem telemetria, sem conta, sem servidor. A busca por atualização é opcional e vem desligada.

## Como compilar

Requer o SDK do .NET 10 no Windows.

```powershell
dotnet build FragBoost.slnx
dotnet test FragBoost.slnx
dotnet run --project src/FragBoost.App   # pede o UAC: o app roda como administrador
.\build\Build-Installer.ps1              # instalador em artifacts\ (precisa do Inno Setup 6)
```

A especificação está em [docs/PROJECT.md](docs/PROJECT.md) e as regras de desenvolvimento em [CLAUDE.md](CLAUDE.md).

## Licença

MIT. O PresentMon (Intel) incluído em `tools/presentmon` também é MIT.
