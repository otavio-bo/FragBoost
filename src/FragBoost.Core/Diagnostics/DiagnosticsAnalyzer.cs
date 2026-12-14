using System.Globalization;
using FragBoost.Core.Tweaks;

namespace FragBoost.Core.Diagnostics;

/// <summary>
/// Transforma os dados lidos do PC em problemas explicados em linguagem simples e numa nota de 0 a 100.
/// Não toca no sistema: é uma função pura, testada com dados de exemplo.
/// Nota = 100 − (20 por crítico, 10 por importante, 5 por aviso), mínimo 0.
/// </summary>
public static class DiagnosticsAnalyzer
{
    public const int DriverMaxAgeDays = 180;
    private const long GiB = 1024L * 1024 * 1024;

    public static (int Score, IReadOnlyList<DiagnosticIssue> Issues) Analyze(SystemFacts facts, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var issues = new List<DiagnosticIssue>();

        AnalyzeDisplays(facts, issues);
        AnalyzeTweaks(facts, issues);
        AnalyzeMemory(facts, issues);
        AnalyzeStorage(facts, issues);
        AnalyzeDrivers(facts, now, issues);
        AnalyzeWindows(facts, issues);

        var ordered = issues.OrderByDescending(i => i.Severity).ToList();
        var score = Math.Max(0, 100 - ordered.Sum(i => i.Penalty));
        return (score, ordered);
    }

    private static void AnalyzeDisplays(SystemFacts facts, List<DiagnosticIssue> issues)
    {
        var several = facts.Displays.Count > 1;
        foreach (var d in facts.Displays.Where(d => d.CurrentHz > 0 && d.CurrentHz < d.MaxHz))
        {
            var which = several ? $" ({d.FriendlyName})" : string.Empty;
            issues.Add(new DiagnosticIssue(
                $"monitor.hz.{d.DeviceName}",
                $"Seu monitor{which} suporta {d.MaxHz} Hz, mas está em {d.CurrentHz} Hz",
                $"Você está vendo no máximo {d.CurrentHz} quadros por segundo, mesmo que o jogo rode a mais. "
                + $"Em {d.MaxHz} Hz a imagem fica mais fluida e com menos atraso.",
                IssueSeverity.Critico,
                KnownTweakIds.MaxRefreshRate));
        }
    }

    private static void AnalyzeTweaks(SystemFacts facts, List<DiagnosticIssue> issues)
    {
        TweakState? State(string id) => facts.TweakStates.TryGetValue(id, out var s) ? s : null;

        var plan = facts.Windows?.ActivePowerPlan;
        switch (State(KnownTweakIds.PowerHighPerformance))
        {
            case TweakState.NaoAplicado:
                issues.Add(new DiagnosticIssue(
                    "power.plan",
                    plan is null ? "O plano de energia economiza energia durante o jogo" : $"O plano de energia está em \"{plan}\"",
                    "Nesse plano o processador reduz a velocidade para economizar energia, o que causa quedas de FPS no meio da partida.",
                    IssueSeverity.Importante,
                    KnownTweakIds.PowerHighPerformance));
                break;
            case TweakState.NaoSuportado:
                issues.Add(new DiagnosticIssue(
                    "power.plan.unavailable",
                    "Este PC não tem o plano de energia \"Alto desempenho\"",
                    "Comum em notebooks modernos. Use Configurações > Sistema > Energia > Modo de energia > \"Melhor desempenho\" na tomada.",
                    IssueSeverity.Info));
                break;
        }

        if (State(KnownTweakIds.GameDvrOff) == TweakState.NaoAplicado)
        {
            issues.Add(new DiagnosticIssue(
                "gamedvr",
                "A gravação de jogos do Windows (Game DVR) está ligada",
                "Ela pode ficar capturando o jogo em segundo plano e piorar o 1% low. Se você não grava clipes pela Xbox Game Bar, desligue.",
                IssueSeverity.Importante,
                KnownTweakIds.GameDvrOff));
        }

        if (State(KnownTweakIds.Cs2GpuPreference) == TweakState.NaoAplicado)
        {
            issues.Add(new DiagnosticIssue(
                "gpu.cs2",
                "O CS2 pode estar rodando na placa de vídeo integrada",
                "Este PC tem duas placas de vídeo e o Windows não está obrigando o CS2 a usar a mais forte.",
                IssueSeverity.Importante,
                KnownTweakIds.Cs2GpuPreference));
        }

        if (State(KnownTweakIds.GameMode) == TweakState.NaoAplicado)
        {
            issues.Add(new DiagnosticIssue(
                "gamemode",
                "O Modo de Jogo do Windows está desligado",
                "Com ele ligado, o Windows dá prioridade ao jogo e não instala atualizações de driver durante a partida.",
                IssueSeverity.Aviso,
                KnownTweakIds.GameMode));
        }

        if (State(KnownTweakIds.PointerPrecisionOff) == TweakState.NaoAplicado)
        {
            issues.Add(new DiagnosticIssue(
                "mouse.accel",
                "A aceleração do mouse (\"Aumentar precisão do ponteiro\") está ligada",
                "Ela faz o mesmo movimento do mouse virar distâncias diferentes na tela. Desligar deixa a mira mais consistente.",
                IssueSeverity.Aviso,
                KnownTweakIds.PointerPrecisionOff));
        }
    }

    private static void AnalyzeMemory(SystemFacts facts, List<DiagnosticIssue> issues)
    {
        if (facts.Memory is not { } memory)
        {
            return;
        }

        var totalGb = (int)Math.Round(memory.TotalBytes / (double)GiB);
        if (memory.TotalBytes > 0 && totalGb < 8)
        {
            issues.Add(new DiagnosticIssue("ram.size", $"Pouca memória RAM: {totalGb} GB",
                "O CS2 precisa de pelo menos 8 GB; com menos, o jogo trava ao carregar mapas e em lutas. O ideal são 16 GB.",
                IssueSeverity.Critico));
        }
        else if (memory.TotalBytes > 0 && totalGb < 15)
        {
            issues.Add(new DiagnosticIssue("ram.size", $"Memória RAM no limite: {totalGb} GB",
                "Com o Windows, o navegador e o Discord abertos, sobra pouco para o CS2. 16 GB é o recomendado.",
                IssueSeverity.Aviso));
        }

        if (memory.Modules.Count == 1)
        {
            issues.Add(new DiagnosticIssue("ram.channel", "A memória RAM está em canal único (1 pente)",
                "Com um pente só, a memória tem metade da velocidade de transferência. Dois pentes iguais (dual channel) costumam dar mais FPS no CS2.",
                IssueSeverity.Aviso));
        }

        var slow = memory.Modules.FirstOrDefault(m => m.RatedSpeedMhz > 0 && m.ConfiguredSpeedMhz > 0 && m.ConfiguredSpeedMhz < m.RatedSpeedMhz);
        if (slow is not null)
        {
            issues.Add(new DiagnosticIssue("ram.xmp",
                $"A memória RAM está rodando a {slow.ConfiguredSpeedMhz} MHz, mas suporta {slow.RatedSpeedMhz} MHz",
                "Provavelmente o perfil XMP (Intel) ou EXPO (AMD) está desligado na BIOS. O FragBoost não mexe na BIOS: "
                + "ative o perfil por lá, seguindo o manual da placa-mãe.",
                IssueSeverity.Importante));
        }

        if (memory.InUsePercent >= 70)
        {
            issues.Add(new DiagnosticIssue("ram.usage", $"{memory.InUsePercent}% da memória RAM já está em uso",
                "Sobra pouca memória para o jogo. Feche navegador e outros programas pesados antes de jogar.",
                IssueSeverity.Aviso));
        }
    }

    private static void AnalyzeStorage(SystemFacts facts, List<DiagnosticIssue> issues)
    {
        if (facts.Cs2Executable is null)
        {
            issues.Add(new DiagnosticIssue("cs2.notfound", "CS2 não encontrado",
                "Não achamos a Steam ou o CS2 neste PC. Algumas verificações (disco e placa de vídeo do jogo) foram puladas.",
                IssueSeverity.Info));
            return;
        }

        if (facts.Cs2Disk is { Kind: DiskKind.Hd } disk)
        {
            issues.Add(new DiagnosticIssue("cs2.hdd", $"O CS2 está instalado em um HD ({disk.Drive})",
                "HDs são lentos para carregar mapas e texturas, o que causa travadas. Mover o jogo para um SSD "
                + "(Steam > Propriedades > Arquivos instalados > Mover pasta) resolve.",
                IssueSeverity.Importante));
        }
    }

    private static void AnalyzeDrivers(SystemFacts facts, DateTimeOffset now, List<DiagnosticIssue> issues)
    {
        foreach (var gpu in facts.Gpus.Where(g => g.Vendor != GpuVendor.Outra && g.DriverDate is not null))
        {
            var ageDays = (now.Date - gpu.DriverDate!.Value.Date).TotalDays;
            if (ageDays <= DriverMaxAgeDays)
            {
                continue;
            }

            var months = (int)(ageDays / 30);
            var (url, site) = DriverPage(gpu.Vendor);
            issues.Add(new DiagnosticIssue(
                $"driver.{gpu.Vendor}",
                $"O driver da {gpu.Name} tem {months} meses",
                "Drivers novos costumam trazer correções e ganhos de desempenho para o CS2. Baixe sempre no site oficial; "
                + "o FragBoost não instala drivers.",
                IssueSeverity.Aviso,
                LinkUrl: url,
                LinkText: $"Abrir site oficial da {site}"));
        }
    }

    private static void AnalyzeWindows(SystemFacts facts, List<DiagnosticIssue> issues)
    {
        if (facts.Windows is not { } windows)
        {
            return;
        }

        if (windows.StartupAppsCount > 8)
        {
            issues.Add(new DiagnosticIssue("startup.apps", $"{windows.StartupAppsCount} programas abrem junto com o Windows",
                "Eles usam memória e processador o tempo todo. Desligue os que você não usa na tela Windows, seção Apps na inicialização (dá para religar depois).",
                IssueSeverity.Aviso));
        }

        if (windows.Build is > 0 and < 22000)
        {
            issues.Add(new DiagnosticIssue("windows.10", "Este PC usa Windows 10",
                "O Windows 10 não recebe mais atualizações gratuitas desde outubro de 2025. Se o PC for compatível, vale atualizar para o Windows 11.",
                IssueSeverity.Info));
        }

        if (windows.MemoryIntegrityEnabled == true)
        {
            issues.Add(new DiagnosticIssue("vbs.on", "A Integridade da Memória (VBS) está ligada",
                "Ela protege o PC contra ataques e pode custar um pouco de desempenho. Desligar reduz a segurança, "
                + "por isso o ajuste fica na tela Windows, pede confirmação dupla e explica o risco antes. Alguns anti-cheats (FACEIT, Vanguard) exigem que ela fique ligada.",
                IssueSeverity.Info));
        }
    }

    private static (string Url, string Site) DriverPage(GpuVendor vendor) => vendor switch
    {
        GpuVendor.Nvidia => ("https://www.nvidia.com/pt-br/drivers/", "NVIDIA"),
        GpuVendor.Amd => ("https://www.amd.com/pt/support/download/drivers.html", "AMD"),
        _ => ("https://www.intel.com.br/content/www/br/pt/download-center/home.html", "Intel"),
    };

    /// <summary>Texto curto da memória, por exemplo "16 GB".</summary>
    public static string FormatGb(long bytes) =>
        string.Create(CultureInfo.GetCultureInfo("pt-BR"), $"{Math.Round(bytes / (double)GiB):0} GB");
}
