using FragBoost.Core.Tweaks;
using FragBoost.Windows.Processes;

namespace FragBoost.Cs2;

/// <summary>
/// Ajuste sob demanda que grava um arquivo de configuração de texto. O snapshot guarda o conteúdo
/// original inteiro (ou que o arquivo não existia), e desfazer devolve o arquivo exatamente como era.
/// </summary>
public abstract class TextFileTweak : IOnDemandTweak
{
    private const string KeyPrefix = "file:";

    /// <summary>Arquivo e conteúdo que serão gravados no próximo ApplyAsync.</summary>
    public (string Path, string Content)? Pending { get; set; }

    public abstract string Id { get; }

    public abstract string Name { get; }

    public abstract string Description { get; }

    public abstract string WhatChanges { get; }

    public TweakCategory Category => TweakCategory.Cs2;

    public RiskLevel Risk => RiskLevel.Baixo;

    public Evidence Evidence => Evidence.Comprovado;

    public bool RequiresReboot => false;

    /// <summary>Motivo para não mexer no arquivo agora (por exemplo, o jogo aberto); <c>null</c> se pode.</summary>
    protected virtual string? BlockReason() => null;

    public Task<TweakState> DetectAsync()
    {
        if (Pending is not { } pending)
        {
            return Task.FromResult(TweakState.NaoSuportado);
        }

        return Task.FromResult(AtomicFile.ReadOrNull(pending.Path) == pending.Content ? TweakState.Aplicado : TweakState.NaoAplicado);
    }

    public Task<Snapshot> CaptureAsync() =>
        CaptureAsync([KeyPrefix + (Pending?.Path ?? throw new InvalidOperationException("Nenhum arquivo escolhido."))]);

    public Task<Snapshot> CaptureAsync(IReadOnlyCollection<string> keys) =>
        Task.FromResult(new Snapshot(Id, keys.ToDictionary(k => k, k => AtomicFile.ReadOrNull(k[KeyPrefix.Length..]))));

    public Task ApplyAsync()
    {
        ThrowIfBlocked();
        var pending = Pending ?? throw new InvalidOperationException("Nenhum arquivo escolhido.");
        AtomicFile.WriteAllText(pending.Path, pending.Content);
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync() =>
        Task.FromResult(Pending is { } p && AtomicFile.ReadOrNull(p.Path) == p.Content);

    public Task RevertAsync(Snapshot original)
    {
        ArgumentNullException.ThrowIfNull(original);
        ThrowIfBlocked();
        foreach (var (key, content) in original.Values)
        {
            var path = key[KeyPrefix.Length..];
            if (content is null)
            {
                File.Delete(path); // não existia antes do FragBoost
            }
            else
            {
                AtomicFile.WriteAllText(path, content);
            }
        }

        return Task.CompletedTask;
    }

    private void ThrowIfBlocked()
    {
        if (BlockReason() is { } reason)
        {
            throw new InvalidOperationException(reason);
        }
    }
}

/// <summary>Cria ou edita o autoexec.cfg (game\csgo\cfg). É um arquivo de configuração, não do jogo.</summary>
public sealed class AutoexecTweak : TextFileTweak
{
    public override string Id => KnownTweakIds.Cs2Autoexec;

    public override string Name => "Autoexec do CS2";

    public override string Description => "Comandos que o CS2 executa ao abrir: limite de FPS, rede, áudio e o que mais você escrever.";

    public override string WhatChanges => "Grava game\\csgo\\cfg\\autoexec.cfg na pasta do CS2. O conteúdo anterior fica no backup.";
}

/// <summary>Aplica um preset de vídeo no cs2_video.txt da conta. Só com o CS2 fechado (o jogo regrava o arquivo ao sair).</summary>
public sealed class VideoConfigTweak(IProcessControl processes) : TextFileTweak
{
    public override string Id => KnownTweakIds.Cs2VideoPreset;

    public override string Name => "Preset de vídeo do CS2";

    public override string Description => "Troca as configurações de vídeo do CS2 de uma vez, mantendo resolução e monitor.";

    public override string WhatChanges => "Altera valores em Steam\\userdata\\<conta>\\730\\local\\cfg\\cs2_video.txt. O arquivo anterior fica no backup.";

    protected override string? BlockReason() =>
        processes.GetProcesses("cs2").Count > 0 ? "Feche o CS2 antes: o jogo regrava as configurações de vídeo quando fecha." : null;
}

/// <summary>
/// Opções de inicialização do CS2 no localconfig.vdf da conta. Só com a Steam fechada (ela regrava o
/// arquivo ao sair). Troca só o valor LaunchOptions do app 730; o resto do arquivo fica igual.
/// </summary>
public sealed class LaunchOptionsTweak(IProcessControl processes) : IOnDemandTweak
{
    private const string KeyPrefix = "launch:";

    /// <summary>localconfig.vdf e o texto das opções para o próximo ApplyAsync.</summary>
    public (string LocalConfigPath, string Value)? Pending { get; set; }

    public string Id => KnownTweakIds.Cs2LaunchOptions;

    public string Name => "Opções de inicialização do CS2";

    public string Description => "Opções que a Steam passa para o CS2 ao abrir, como +exec autoexec.";

    public string WhatChanges => "Altera \"Opções de inicialização\" do CS2 (Steam > Propriedades) no localconfig.vdf da sua conta. Uma cópia do arquivo é guardada antes.";

    public TweakCategory Category => TweakCategory.Cs2;

    public RiskLevel Risk => RiskLevel.Baixo;

    public Evidence Evidence => Evidence.Comprovado;

    public bool RequiresReboot => false;

    /// <summary>Lê as opções atuais; <c>null</c> se a conta nunca definiu.</summary>
    public static string? Read(string localConfigPath) =>
        AtomicFile.ReadOrNull(localConfigPath) is { } text
            ? VdfTextEditor.GetValue(text, Cs2Paths.LaunchOptionsBlock, Cs2Paths.LaunchOptionsKey)
            : null;

    public Task<TweakState> DetectAsync()
    {
        if (Pending is not { } pending || !File.Exists(pending.LocalConfigPath))
        {
            return Task.FromResult(TweakState.NaoSuportado);
        }

        return Task.FromResult((Read(pending.LocalConfigPath) ?? string.Empty) == pending.Value ? TweakState.Aplicado : TweakState.NaoAplicado);
    }

    public Task<Snapshot> CaptureAsync() =>
        CaptureAsync([KeyPrefix + (Pending?.LocalConfigPath ?? throw new InvalidOperationException("Nenhuma conta escolhida."))]);

    public Task<Snapshot> CaptureAsync(IReadOnlyCollection<string> keys) =>
        Task.FromResult(new Snapshot(Id, keys.ToDictionary(k => k, k => Read(k[KeyPrefix.Length..]))));

    public Task ApplyAsync()
    {
        var pending = Pending ?? throw new InvalidOperationException("Nenhuma conta escolhida.");
        Write(pending.LocalConfigPath, pending.Value);
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync() =>
        Task.FromResult(Pending is { } p && (Read(p.LocalConfigPath) ?? string.Empty) == p.Value);

    public Task RevertAsync(Snapshot original)
    {
        ArgumentNullException.ThrowIfNull(original);
        foreach (var (key, value) in original.Values)
        {
            Write(key[KeyPrefix.Length..], value);
        }

        return Task.CompletedTask;
    }

    private void Write(string path, string? value)
    {
        if (processes.GetProcesses("steam").Count > 0)
        {
            throw new InvalidOperationException("Feche a Steam antes: ela regrava as opções de inicialização quando fecha.");
        }

        var text = File.ReadAllText(path);
        if (VdfTextEditor.HasConditionals(text))
        {
            throw new InvalidOperationException("O localconfig.vdf desta conta tem um formato que o FragBoost não edita com segurança. Altere pela Steam.");
        }

        var backup = path + ".fragboost-backup";
        if (!File.Exists(backup))
        {
            File.Copy(path, backup);
        }

        AtomicFile.WriteAllText(path, VdfTextEditor.SetValue(text, Cs2Paths.LaunchOptionsBlock, Cs2Paths.LaunchOptionsKey, value));
    }
}
