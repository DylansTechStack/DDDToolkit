using System.Text.Json;
using DTS.DDD.Abstractions.Attributes;
using DTS.DDD.BaseTypes;
using DTS.DDD.ExampleLibrary.Common.ValueObjects;
using DTS.DDD.NewtonSoft.Json;
using DTS.DDD.Serialization;
using FluentAssertions;
using Newtonsoft.Json;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace DTS.DDD.Tests.Serialization.SystemTextJson;

/// <summary>A class as a package declares it, with a property that not every application uses.</summary>
public abstract class LanternTemplate(TicketId id) : AggregateRoot<TicketId>(id)
{
    public string Colour { get; } = "green";

    public string Supplier { get; } = "Harbor Works";
}

[Internal(nameof(Supplier))]
public sealed class Lantern(TicketId id) : LanternTemplate(id);

public sealed class LanternWithSupplier(TicketId id) : LanternTemplate(id);

/// <summary>The members with <c>[Internal]</c>, such as <c>IsValidated</c>, are no part of the JSON.</summary>
[Collection(NewtonSoft.NewtonsoftGlobalState.Name)]
public class InternalMemberTests
{
    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions().AddDDDToolkitConverters();

    [Fact]
    public void A_value_object_with_two_members_gives_the_same_JSON_before_and_after_the_validation()
    {
        var name = new PersonName("Ada", "Harbor");
        var before = JsonSerializer.Serialize(name, Options);

        name.IsValid.Should().BeTrue();

        JsonSerializer.Serialize(name, Options).Should().Be(before);
        before.Should().Contain("Ada").And.Contain("Harbor").And.NotContain("IsValid").And.NotContain("Errors");
        JsonSerializer.Deserialize<PersonName>(before, Options).Should().Be(name);
    }

    [Fact]
    public void A_class_outside_the_domain_keeps_its_members()
        => JsonSerializer.Serialize(new { IsValidated = true }, Options).Should().Be("""{"IsValidated":true}""");

    [Fact]
    public void A_class_leaves_out_the_inherited_members_that_it_names()
    {
        var lantern = new Lantern(TicketId.CreateUnique());

        JsonSerializer.Serialize(lantern, Options).Should().Contain("Colour").And.NotContain("Supplier");
        JsonConvert.SerializeObject(lantern, new JsonSerializerSettings().AddDDDToolkitConverters()).Should().Contain("Colour").And.NotContain("Supplier");
        JsonSerializer.Serialize(new LanternWithSupplier(TicketId.CreateUnique()), Options).Should().Contain("Supplier");
    }

    [Fact]
    public void A_second_registration_keeps_the_resolver()
    {
        var options = new JsonSerializerOptions().AddDDDToolkitConverters();
        var resolver = options.TypeInfoResolver;

        options.AddDDDToolkitConverters().TypeInfoResolver.Should().BeSameAs(resolver);
    }
}
