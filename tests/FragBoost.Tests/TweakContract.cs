using FluentAssertions;
using FragBoost.Core.Tweaks;

namespace FragBoost.Tests;

/// <summary>
/// Teste obrigatório de todo ajuste (CLAUDE.md): aplicar, verificar e reverter,
/// conferindo que os valores originais voltam exatamente como estavam.
/// </summary>
public static class TweakContract
{
    public static async Task ApplyVerifyRevertAsync(ITweak tweak)
    {
        var original = await tweak.CaptureAsync();
        original.Values.Should().NotBeEmpty("o snapshot precisa registrar o que o ajuste altera");

        await tweak.ApplyAsync();
        (await tweak.VerifyAsync()).Should().BeTrue("o ajuste deve estar aplicado depois de ApplyAsync");
        (await tweak.DetectAsync()).Should().Be(TweakState.Aplicado);

        await tweak.RevertAsync(original);
        var afterRevert = await tweak.CaptureAsync();
        afterRevert.Values.Should().BeEquivalentTo(original.Values, "reverter deve restaurar exatamente os valores originais");
    }
}
