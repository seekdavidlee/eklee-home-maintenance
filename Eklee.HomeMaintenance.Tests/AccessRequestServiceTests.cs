using Eklee.HomeMaintenance.Services;

namespace Eklee.HomeMaintenance.Tests;

public sealed class AccessRequestServiceTests : IDisposable
{
    private readonly SqliteFixture fixture = new();

    [Fact]
    public async Task DuplicateRequestsAndDeclineApprovalRevocationFollowIdentity()
    {
        var service = new AccessRequestService(fixture.Database);
        var tenant = Guid.NewGuid();
        var user = Guid.NewGuid();
        var admin = Guid.NewGuid();
        using var gate = new Barrier(4);
        var requests = await Task.WhenAll(Enumerable.Range(0, 4)
            .Select(_ => Task.Run(async () =>
            {
                Assert.True(gate.SignalAndWait(TimeSpan.FromSeconds(10)));
                return await service.SubmitAsync(tenant, user, null, null);
            })));
        Assert.Single(requests.Select(request => request.Id).Distinct());
        var request = requests[0];
        await service.ChangeStatusAsync(request.Id, "decline", tenant, admin);
        await SqliteFixture.ErrorAsync(409, () => service.SubmitAsync(tenant, user, null, null));
        Assert.Equal("Declined", (await service.FindAsync(tenant, user))!.Status);
        await service.ChangeStatusAsync(request.Id, "approve", tenant, admin);
        Assert.Equal("Approved", (await service.FindAsync(tenant, user))!.Status);
        Assert.Null(await service.FindAsync(tenant, Guid.NewGuid()));
        await service.ChangeStatusAsync(request.Id, "revoke", tenant, admin);
        Assert.Equal("Revoked", (await service.FindAsync(tenant, user))!.Status);
        Assert.Equal("Pending", (await service.SubmitAsync(tenant, user, null, null)).Status);
    }

    [Fact]
    public async Task AdminIdentityCannotBeChangedEvenIfAnUnexpectedRequestExists()
    {
        var service = new AccessRequestService(fixture.Database);
        var tenant = Guid.NewGuid();
        var admin = Guid.NewGuid();
        var request = await service.SubmitAsync(tenant, admin, null, null);
        await SqliteFixture.ErrorAsync(409, () => service.ChangeStatusAsync(request.Id, "approve", tenant, admin));
        Assert.Equal("Pending", (await service.FindAsync(tenant, admin))!.Status);
    }

    public void Dispose() => fixture.Dispose();
}