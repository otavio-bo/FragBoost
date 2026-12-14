using FluentAssertions;
using FragBoost.Windows.Registry;
using Microsoft.Win32;

namespace FragBoost.Tests.Windows;

public sealed class RegistryValueCodecTests
{
    public static TheoryData<object, RegistryValueKind> Values => new()
    {
        { 0, RegistryValueKind.DWord },
        { -1, RegistryValueKind.DWord },
        { 1L << 40, RegistryValueKind.QWord },
        { "texto: com dois pontos", RegistryValueKind.String },
        { "%SystemRoot%\\x", RegistryValueKind.ExpandString },
        { new[] { "a", "b" }, RegistryValueKind.MultiString },
        { new byte[] { 1, 2, 255 }, RegistryValueKind.Binary },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void Ida_e_volta_preserva_dado_e_tipo(object data, RegistryValueKind kind)
    {
        var original = new RegistryValue(data, kind);

        var decoded = RegistryValueCodec.Decode(RegistryValueCodec.Encode(original));

        decoded!.Kind.Should().Be(kind);
        decoded.Data.Should().BeEquivalentTo(data);
    }

    [Fact]
    public void Valor_inexistente_vira_nulo()
    {
        RegistryValueCodec.Encode(null).Should().BeNull();
        RegistryValueCodec.Decode(null).Should().BeNull();
    }
}
