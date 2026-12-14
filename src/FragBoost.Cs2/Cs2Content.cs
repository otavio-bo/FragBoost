using System.Globalization;
using FragBoost.Core.Cs2;

namespace FragBoost.Cs2;

/// <summary>Arquivos do CS2 que o FragBoost edita. Nenhum é arquivo do jogo (VPK ou binário).</summary>
public static class Cs2Paths
{
    /// <summary>Bloco do CS2 (app 730) no localconfig.vdf, onde a Steam guarda as opções de inicialização.</summary>
    public static readonly IReadOnlyList<string> LaunchOptionsBlock = ["UserLocalConfigStore", "Software", "Valve", "Steam", "apps", "730"];

    public const string LaunchOptionsKey = "LaunchOptions";

    /// <summary>game\csgo\cfg\autoexec.cfg dentro da pasta do CS2.</summary>
    public static string Autoexec(Cs2Installation install) =>
        Path.Combine(install.InstallDirectory, "game", "csgo", "cfg", "autoexec.cfg");

    /// <summary>Configurações de vídeo por conta: Steam\userdata\&lt;conta&gt;\730\local\cfg\cs2_video.txt.</summary>
    public static string VideoConfig(Cs2Installation install, string accountId) =>
        Path.Combine(install.SteamPath, "userdata", accountId, "730", "local", "cfg", "cs2_video.txt");

    /// <summary>Configurações da Steam por conta, com as opções de inicialização.</summary>
    public static string LocalConfig(Cs2Installation install, string accountId) =>
        Path.Combine(install.SteamPath, "userdata", accountId, "config", "localconfig.vdf");
}

/// <summary>Conta Steam encontrada em userdata, com o nome de loginusers.vdf quando disponível.</summary>
public sealed record SteamAccount(string AccountId, string? PersonaName, bool MostRecent)
{
    public string DisplayName => PersonaName is null ? $"Conta {AccountId}" : $"{PersonaName} ({AccountId})";
}

/// <summary>Um comando "cvar valor" do autoexec com explicação para o editor visual.</summary>
public sealed record AutoexecSetting(string Cvar, string Label, string Explanation, string DefaultValue);

/// <summary>
/// Texto do autoexec.cfg com leitura e escrita de comandos "cvar valor". Linhas que o editor
/// visual não conhece (binds, comentários) ficam como estão.
/// </summary>
public sealed class AutoexecDocument
{
    public static readonly IReadOnlyList<AutoexecSetting> KnownSettings =
    [
        new("fps_max", "Limite de FPS no jogo", "0 = sem limite. Um limite um pouco acima do que o PC sustenta deixa o frametime mais estável.", "0"),
        new("fps_max_ui", "Limite de FPS nos menus", "Menus não precisam de FPS alto; 120 poupa a placa de vídeo.", "120"),
        new("rate", "Taxa de dados da rede (bytes/s)", "Quanto o jogo pode receber do servidor. Para internet acima de 10 Mbps, use 1000000.", "786432"),
        new("volume", "Volume geral", "De 0 a 1.", "0.5"),
        new("snd_voipvolume", "Volume do chat de voz", "De 0 a 1.", "0.5"),
        new("snd_mute_losefocus", "Mudo fora do jogo", "1 = silencia o jogo quando você troca de janela.", "1"),
        new("cl_showfps", "Mostrar FPS", "1 = mostra o contador de FPS no canto da tela.", "0"),
    ];

    private readonly List<string> _lines;
    private readonly string _newLine;

    public AutoexecDocument(string? text)
    {
        text ??= string.Empty;
        _newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        _lines = text.Length == 0 ? [] : [.. text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')];
        if (_lines.Count > 0 && _lines[^1].Length == 0)
        {
            _lines.RemoveAt(_lines.Count - 1);
        }
    }

    public string Text => _lines.Count == 0 ? string.Empty : string.Join(_newLine, _lines) + _newLine;

    /// <summary>Valor do último comando com esse nome (o jogo usa o último).</summary>
    public string? Get(string cvar)
    {
        for (var i = _lines.Count - 1; i >= 0; i--)
        {
            if (Parse(_lines[i]) is { } entry && entry.Cvar.Equals(cvar, StringComparison.OrdinalIgnoreCase))
            {
                return entry.Value;
            }
        }

        return null;
    }

    public void Set(string cvar, string value)
    {
        var line = Format(cvar, value);
        for (var i = _lines.Count - 1; i >= 0; i--)
        {
            if (Parse(_lines[i]) is { } entry && entry.Cvar.Equals(cvar, StringComparison.OrdinalIgnoreCase))
            {
                _lines[i] = line;
                return;
            }
        }

        _lines.Add(line);
    }

    public void Remove(string cvar) =>
        _lines.RemoveAll(l => Parse(l) is { } entry && entry.Cvar.Equals(cvar, StringComparison.OrdinalIgnoreCase));

    private static string Format(string cvar, string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? $"{cvar} {value}" : $"{cvar} \"{value}\"";

    private static (string Cvar, string Value)? Parse(string line)
    {
        var text = line.Trim();
        var comment = text.IndexOf("//", StringComparison.Ordinal);
        if (comment >= 0)
        {
            text = text[..comment].Trim();
        }

        if (text.Length == 0)
        {
            return null;
        }

        var space = text.IndexOfAny([' ', '\t']);
        if (space < 0)
        {
            return null;
        }

        var cvar = text[..space];
        var value = text[(space + 1)..].Trim().Trim('"');
        return cvar.Contains(';', StringComparison.Ordinal) ? null : (cvar, value);
    }
}

/// <summary>Uma opção de inicialização conhecida, com explicação em linguagem simples.</summary>
public sealed record LaunchOptionInfo(string Name, string? Argument, string Explanation, bool Recommended);

/// <summary>Opções de inicialização do CS2: "-console +exec autoexec -fullscreen".</summary>
public sealed class LaunchOptionsLine
{
    /// <summary>Opções que o FragBoost nunca grava (proibido pela regra de segurança).</summary>
    public static readonly IReadOnlyDictionary<string, string> Blocked = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["-insecure"] = "-insecure desliga o VAC: você não consegue entrar em servidores seguros.",
        ["-allow_third_party_software"] = "-allow_third_party_software reduz a confiança da sua conta no Trust Factor.",
    };

    public static readonly IReadOnlyList<LaunchOptionInfo> Known =
    [
        new("+exec", "autoexec", "Executa o seu autoexec.cfg ao abrir o jogo, garantindo que as configurações dele valham.", true),
        new("-console", null, "Abre o console do jogo ao iniciar.", false),
        new("-fullscreen", null, "Força tela cheia exclusiva, que costuma ter menos atraso que janela sem bordas.", false),
        new("-novid", null, "Pulava o vídeo de abertura no CS:GO. No CS2 atual não faz diferença, mas é inofensivo.", false),
        new("-vulkan", null, "Usa Vulkan em vez de DirectX 11. Em alguns PCs dá mais FPS, em outros menos: meça com o Benchmark.", false),
        new("-high", null, "Prioridade alta para o jogo. Não recomendado: se o jogo travar, o PC inteiro fica lento. Prefira a opção do Game Booster.", false),
    ];

    private readonly List<(string Name, string? Argument)> _options = [];

    public LaunchOptionsLine(string? text)
    {
        var tokens = (text ?? string.Empty).Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens)
        {
            if (token[0] is '-' or '+' || _options.Count == 0)
            {
                _options.Add((token, null));
            }
            else
            {
                var last = _options[^1];
                _options[^1] = (last.Name, last.Argument is null ? token : $"{last.Argument} {token}");
            }
        }
    }

    public IReadOnlyList<(string Name, string? Argument)> Options => _options;

    public string Text => string.Join(' ', _options.Select(o => o.Argument is null ? o.Name : $"{o.Name} {o.Argument}"));

    public bool Has(string name, string? argument = null) =>
        _options.Any(o => o.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                          && (argument is null || string.Equals(Normalize(o.Argument), Normalize(argument), StringComparison.OrdinalIgnoreCase)));

    public void Add(string name, string? argument = null)
    {
        if (!Has(name, argument))
        {
            _options.Add((name, argument));
        }
    }

    public void Remove(string name, string? argument = null) =>
        _options.RemoveAll(o => o.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                                && (argument is null || string.Equals(Normalize(o.Argument), Normalize(argument), StringComparison.OrdinalIgnoreCase)));

    /// <summary>Motivos para recusar a gravação; vazio se puder gravar.</summary>
    public IReadOnlyList<string> Problems() =>
        _options.Where(o => Blocked.ContainsKey(o.Name)).Select(o => Blocked[o.Name]).Distinct().ToList();

    /// <summary>"autoexec.cfg" e "autoexec" são o mesmo arquivo para o +exec.</summary>
    private static string? Normalize(string? argument) =>
        argument is not null && argument.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase) ? argument[..^4] : argument;
}

/// <summary>Preset de vídeo: valores para chaves do cs2_video.txt.</summary>
public sealed record VideoPreset(string Id, string Name, string Description, IReadOnlyDictionary<string, string> Settings);

/// <summary>Uma mudança que o preset faria no cs2_video.txt.</summary>
public sealed record VideoChange(string Key, string Label, string From, string To);

public static class VideoPresets
{
    private static readonly IReadOnlyList<string> Block = ["video.cfg"];

    /// <summary>Nomes legíveis das chaves (as mesmas do menu de vídeo do jogo).</summary>
    public static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>
    {
        ["setting.msaa_samples"] = "Antisserrilhamento (MSAA)",
        ["setting.r_csgo_cmaa_enable"] = "CMAA2",
        ["setting.videocfg_shadow_quality"] = "Qualidade das sombras",
        ["setting.videocfg_dynamic_shadows"] = "Sombras dinâmicas",
        ["setting.videocfg_texture_detail"] = "Detalhe das texturas",
        ["setting.r_texturefilteringquality"] = "Filtragem de texturas",
        ["setting.shaderquality"] = "Qualidade dos shaders",
        ["setting.videocfg_particle_detail"] = "Detalhe das partículas",
        ["setting.videocfg_ao_detail"] = "Oclusão de ambiente",
        ["setting.videocfg_hdr_detail"] = "Alta faixa dinâmica (HDR)",
        ["setting.videocfg_fsr_detail"] = "FidelityFX Super Resolution",
        ["setting.r_low_latency"] = "NVIDIA Reflex",
        ["setting.mat_vsync"] = "Sincronização vertical (V-Sync)",
    };

    public static readonly IReadOnlyList<VideoPreset> All =
    [
        new("fps", "FPS máximo",
            "Tudo no mínimo para o maior FPS possível. As sombras dinâmicas ficam desligadas, o que esconde algumas sombras de jogadores.",
            new Dictionary<string, string>
            {
                ["setting.msaa_samples"] = "0",
                ["setting.r_csgo_cmaa_enable"] = "0",
                ["setting.videocfg_shadow_quality"] = "0",
                ["setting.videocfg_dynamic_shadows"] = "0",
                ["setting.videocfg_texture_detail"] = "0",
                ["setting.r_texturefilteringquality"] = "0",
                ["setting.shaderquality"] = "0",
                ["setting.videocfg_particle_detail"] = "0",
                ["setting.videocfg_ao_detail"] = "0",
                ["setting.videocfg_hdr_detail"] = "3",
                ["setting.videocfg_fsr_detail"] = "0",
                ["setting.r_low_latency"] = "1",
                ["setting.mat_vsync"] = "0",
            }),
        new("competitivo", "Competitivo equilibrado",
            "O que a maioria dos jogadores competitivos usa: sombras de jogadores visíveis, imagem nítida e FPS alto.",
            new Dictionary<string, string>
            {
                ["setting.msaa_samples"] = "4",
                ["setting.r_csgo_cmaa_enable"] = "0",
                ["setting.videocfg_shadow_quality"] = "2",
                ["setting.videocfg_dynamic_shadows"] = "1",
                ["setting.videocfg_texture_detail"] = "1",
                ["setting.r_texturefilteringquality"] = "3",
                ["setting.shaderquality"] = "0",
                ["setting.videocfg_particle_detail"] = "0",
                ["setting.videocfg_ao_detail"] = "0",
                ["setting.videocfg_hdr_detail"] = "3",
                ["setting.videocfg_fsr_detail"] = "0",
                ["setting.r_low_latency"] = "1",
                ["setting.mat_vsync"] = "0",
            }),
        new("qualidade", "Qualidade",
            "Imagem mais bonita, para PCs com folga. Espere menos FPS.",
            new Dictionary<string, string>
            {
                ["setting.msaa_samples"] = "8",
                ["setting.r_csgo_cmaa_enable"] = "0",
                ["setting.videocfg_shadow_quality"] = "3",
                ["setting.videocfg_dynamic_shadows"] = "1",
                ["setting.videocfg_texture_detail"] = "2",
                ["setting.r_texturefilteringquality"] = "5",
                ["setting.shaderquality"] = "1",
                ["setting.videocfg_particle_detail"] = "3",
                ["setting.videocfg_ao_detail"] = "2",
                ["setting.videocfg_hdr_detail"] = "-1",
                ["setting.videocfg_fsr_detail"] = "0",
                ["setting.r_low_latency"] = "1",
                ["setting.mat_vsync"] = "0",
            }),
    ];

    /// <summary>
    /// Aplica o preset ao texto do cs2_video.txt. Só troca chaves que já existem no arquivo (o jogo
    /// cria todas na primeira vez que abre); o resto do arquivo fica como está.
    /// </summary>
    public static (string Text, IReadOnlyList<VideoChange> Changes) Apply(string text, VideoPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var changes = new List<VideoChange>();
        foreach (var (key, value) in preset.Settings)
        {
            var current = VdfTextEditor.GetValue(text, Block, key);
            if (current is null || current == value)
            {
                continue;
            }

            text = VdfTextEditor.SetValue(text, Block, key, value);
            changes.Add(new VideoChange(key, Labels.GetValueOrDefault(key, key), current, value));
        }

        return (text, changes);
    }
}

/// <summary>Leitura de loginusers.vdf para mostrar o nome das contas.</summary>
public static class SteamAccounts
{
    private const ulong SteamId64Base = 76561197960265728UL;

    public static IReadOnlyList<SteamAccount> Read(string steamPath, IEnumerable<string> accountIds)
    {
        var names = new Dictionary<string, (string? Name, bool Recent)>(StringComparer.Ordinal);
        var file = Path.Combine(steamPath, "config", "loginusers.vdf");
        if (File.Exists(file))
        {
            try
            {
                foreach (var (steamId, node) in VdfParser.ParseFile(file).GetNode("users")?.Children ?? [])
                {
                    if (ulong.TryParse(steamId, NumberStyles.None, CultureInfo.InvariantCulture, out var id64) && id64 > SteamId64Base)
                    {
                        names[(id64 - SteamId64Base).ToString(CultureInfo.InvariantCulture)] =
                            (node.GetString("PersonaName"), node.GetString("MostRecent") == "1");
                    }
                }
            }
            catch (Exception ex) when (ex is FormatException or IOException)
            {
                // sem nomes; as contas aparecem pelo número
            }
        }

        return accountIds
            .Select(id => names.TryGetValue(id, out var n) ? new SteamAccount(id, n.Name, n.Recent) : new SteamAccount(id, null, false))
            .OrderByDescending(a => a.MostRecent)
            .ThenBy(a => a.AccountId, StringComparer.Ordinal)
            .ToList();
    }
}
