using FragBoost.Core.Engine;

namespace FragBoost.Tests.Fakes;

/// <summary>Nunca cria ponto de restauração de verdade nos testes.</summary>
public sealed class FakeRestorePointService(RestorePointStatus status = RestorePointStatus.Criado) : IRestorePointService
{
    public int Calls { get; private set; }

    public Task<RestorePointResult> CreateAsync(string description, CancellationToken cancellationToken = default)
    {
        Calls++;
        return Task.FromResult(new RestorePointResult(status, $"fake: {status}"));
    }
}
