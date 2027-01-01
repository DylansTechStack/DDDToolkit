using DTS.DDD.Access;
using DTS.DDD.Mediator.Tests.Infrastructure;
using DTS.DDD.Mediator.Tests.Requests;
using DTS.DDD.Results;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace DTS.DDD.Mediator.Tests;

/// <summary>The generated access behavior of a request with <c>[RequiresPermission]</c> twice.</summary>
public sealed class TwoPermissionsTests
{
    [Theory]
    [InlineData]
    [InlineData(BasketPermissions.Delete)]
    [InlineData(BasketPermissions.ManageSettings)]
    public async Task A_caller_without_one_of_the_permissions_gets_the_refusal(params string[] permissions)
    {
        using var host = Host(permissions);

        var send = () => SendAsync(host);

        (await send.Should().ThrowAsync<ErrorException>()).Which.Error.Code.Should().Be(PermissionCheck.NotPermitted);
        host.StepLog.InOrder.Should().Equal("listed");
    }

    [Fact]
    public async Task A_caller_with_both_permissions_passes()
    {
        using var host = Host(BasketPermissions.Delete, BasketPermissions.ManageSettings);

        (await SendAsync(host)).Should().Be(3);
    }

    private static TestHost Host(params string[] permissions) => new(register: services =>
    {
        services.AddSingleton(new CallerPermissions(permissions));
        services.AddAccessCheck<IBasketRequest, PermissionCheck>();
    });

    private static async Task<int> SendAsync(TestHost host)
    {
        using var scope = host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(new DeleteBasketsCommand(), TestContext.Current.CancellationToken);
    }
}
