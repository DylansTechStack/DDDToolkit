using DTS.DDD.Abstractions.Attributes;
using DTS.DDD.Access;
using DTS.DDD.Mediator.Tests.Requests;
using DTS.DDD.Results;

[assembly: PermissionWithoutMarker(typeof(HoldsPermission), nameof(HoldsPermission.Of))]

namespace DTS.DDD.Mediator.Tests.Requests;

/// <summary>The permissions of the baskets.</summary>
public static class BasketPermissions
{
    /// <summary>Reads the baskets of another user.</summary>
    public const string Read = "baskets.read";

    /// <summary>Deletes the baskets of every user.</summary>
    public const string Delete = "baskets.delete";

    /// <summary>Changes the settings of the shop.</summary>
    public const string ManageSettings = "settings.manage";
}

/// <summary>The caller has a permission.</summary>
/// <param name="Permission">The permission, such as <c>baskets.read</c>.</param>
public sealed record HoldsPermission(string Permission) : AccessRequirement
{
    /// <summary>The requirement that <see cref="RequiresBasketPermissionAttribute"/> states.</summary>
    public static AccessRequirement Of(string permission) => new HoldsPermission(permission);
}

/// <summary>An attribute of a package that states a permission, so <c>[OrOwn]</c> pairs with the attribute.</summary>
[AttributeUsage(AttributeTargets.Class)]
[StatesRequirement(typeof(HoldsPermission), nameof(HoldsPermission.Of), IsPermission = true)]
public sealed class RequiresBasketPermissionAttribute(string permission) : Attribute
{
    /// <summary>The permission.</summary>
    public string Permission { get; } = permission;
}

/// <summary>Counts the baskets of one user. A caller reads their own count, and the count of another user with the permission.</summary>
[RequiresBasketPermission(BasketPermissions.Read)]
public sealed record CountBasketsQuery([OrOwn] Guid User) : IQuery<int>, IBasketRequest;

/// <summary>Handles <see cref="CountBasketsQuery"/>.</summary>
public sealed class CountBasketsHandler(StepLog steps) : IQueryHandler<CountBasketsQuery, int>
{
    public ValueTask<int> Handle(CountBasketsQuery query, CancellationToken cancellationToken)
    {
        steps.Add("handler");
        return ValueTask.FromResult(2);
    }
}

/// <summary>Deletes the baskets of every user. A caller needs both permissions.</summary>
[RequiresPermission(BasketPermissions.Delete)]
[RequiresPermission(BasketPermissions.ManageSettings)]
public sealed record DeleteBasketsCommand : ICommand<int>, IBasketRequest;

/// <summary>Handles <see cref="DeleteBasketsCommand"/>.</summary>
public sealed class DeleteBasketsHandler(StepLog steps) : ICommandHandler<DeleteBasketsCommand, int>
{
    public ValueTask<int> Handle(DeleteBasketsCommand command, CancellationToken cancellationToken)
    {
        steps.Add("handler");
        return ValueTask.FromResult(3);
    }
}

/// <summary>Decides <see cref="HoldsPermission"/> for a caller with the given permissions.</summary>
public sealed class PermissionCheck(CallerPermissions caller) : IAccessCheck
{
    /// <summary>The refusal code for a caller without the permission.</summary>
    public const string NotPermitted = "Baskets.Caller.NotPermitted";

    public bool Decides(AccessRequirement requirement) => requirement is HoldsPermission;

    public ValueTask RequireAsync(AccessRequirement requirement, IRequireAccess request, CancellationToken cancellationToken)
        => caller.Permissions.Contains(((HoldsPermission)requirement).Permission)
            ? ValueTask.CompletedTask
            : throw new NotPermittedError(NotPermitted, "The caller does not have the permission.").ToException();
}

/// <summary>The permissions of the caller of a test.</summary>
public sealed record CallerPermissions(params string[] Permissions);
