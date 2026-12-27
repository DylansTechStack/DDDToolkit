using System.Reflection;

namespace DTS.DDD.Abstractions.Attributes;

/// <summary>
/// Marks a member as auxiliary. The toolkit does not store, serialize or publish the member.
/// </summary>
/// <remarks>
/// On a class, the attribute names inherited members, such as a property of a template that the application does not use:
/// <c>[Internal(nameof(Client.BillingAddress))]</c>. The attribute has no effect on equality there.
/// </remarks>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Method | AttributeTargets.Class)]
public class InternalAttribute : Attribute
{
    /// <summary>Marks the member that has the attribute.</summary>
    public InternalAttribute()
    {
    }

    /// <summary>Marks members of the class that has the attribute, also the members of its base classes.</summary>
    /// <param name="members">The names of the members.</param>
    public InternalAttribute(params string[] members) => Members = members;

    /// <summary>The names of the members, or an empty list for an attribute on the member itself.</summary>
    public IReadOnlyList<string> Members { get; } = [];

    /// <summary>Whether <paramref name="member"/> has the attribute, or <paramref name="owner"/> names the member in its attribute.</summary>
    /// <param name="member">The member.</param>
    /// <param name="owner">The class whose members are read. The class can be derived from the class that declares the member.</param>
    public static bool Marks(MemberInfo member, Type? owner)
    {
        if (member is null)
        {
            throw new ArgumentNullException(nameof(member));
        }

        return member.IsDefined(typeof(InternalAttribute), inherit: true)
            || owner?.GetCustomAttribute<InternalAttribute>(inherit: true)?.Members.Contains(member.Name, StringComparer.Ordinal) == true;
    }
}
