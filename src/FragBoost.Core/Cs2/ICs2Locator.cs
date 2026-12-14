namespace FragBoost.Core.Cs2;

/// <summary>Instalação do CS2 encontrada no PC. Apenas leitura: o app nunca altera arquivos do jogo.</summary>
/// <param name="SteamPath">Pasta da Steam.</param>
/// <param name="LibraryPath">Biblioteca da Steam onde o CS2 está (pode ser fora do C:).</param>
/// <param name="InstallDirectory">Pasta do jogo.</param>
/// <param name="ExecutablePath">Caminho completo do cs2.exe.</param>
/// <param name="SteamAccountIds">Pastas de contas em Steam\userdata.</param>
public sealed record Cs2Installation(
    string SteamPath,
    string LibraryPath,
    string InstallDirectory,
    string ExecutablePath,
    IReadOnlyList<string> SteamAccountIds);

public interface ICs2Locator
{
    /// <summary>Procura o CS2; <c>null</c> se a Steam ou o jogo não forem encontrados.</summary>
    Cs2Installation? Locate();
}
