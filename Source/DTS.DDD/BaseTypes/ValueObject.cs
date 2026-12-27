using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using DTS.DDD.Abstractions.Attributes;
using DTS.DDD.Abstractions.Interfaces;
using DTS.DDD.Exceptions;
using DTS.DDD.Validation;

namespace DTS.DDD.BaseTypes;
public abstract record ValueObject : IValueObject
{
    /// <summary>True once <see cref="IsValid"/> has been read and the verdict cached.</summary>
    [Internal]
    public bool IsValidated => _isValid != null || Volatile.Read(ref _validationErrors) != null;

    /// <summary>
    /// Whether the value satisfies its own rules. Computed on first read and cached for the lifetime of
    /// the instance, which is safe because a value object never changes after construction.
    /// <para>
    /// Several threads can read a value object at the same time. Two threads that read it first together may each run
    /// the rules. Both get the same verdict.
    /// </para>
    /// </summary>
    [Internal]
    public bool IsValid => _isValid ?? (Volatile.Read(ref _validationErrors) ?? RunValidation()).Count == 0;

    /// <summary>
    /// The verdict that a derived type sets in its constructor, such as the always-valid twin. It is null on every other
    /// instance, and then <see cref="IsValid"/> runs the rules. Set it only in a constructor. A <c>bool?</c> is two
    /// fields, so a thread that reads it during a write can see a verdict of <see langword="false"/>.
    /// </summary>
    protected bool? _isValid = null;

    /// <summary>
    /// The result of the rules. The field is null until validation has run, and empty when the value is valid. This reference is
    /// also the cached verdict, because a write of a reference is atomic.
    /// </summary>
    private IReadOnlyList<ValidationError>? _validationErrors;

    /// <summary>
    /// Why the value is invalid, in full. Empty when the value is valid. Reading this runs the rules if
    /// nothing has run them yet, exactly as reading <see cref="IsValid"/> does.
    /// <para>
    /// This is the failure model that does not throw. <c>DTS.DDD.FluentValidation</c> fills it from the
    /// generated validator's failures; without that package it is filled by
    /// <see cref="Validate(ValidationErrorBuilder)"/>, and a <see cref="Validate()"/> that returns
    /// <see langword="false"/> without describing itself produces one failure carrying
    /// <see cref="ValidationError.UnspecifiedCode"/>.
    /// </para>
    /// </summary>
    [Internal]
    [NotMapped]
    [JsonIgnore]
    public IReadOnlyList<ValidationError> ValidationErrors
    {
        get
        {
            _ = IsValid;
            return Volatile.Read(ref _validationErrors) ?? [];
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when the value passes the rules of the value object. The default returns
    /// <see langword="true"/> for every value. The generator overrides this method when the value object declares a
    /// nested <c>Validator</c> with rules. The generator also overrides this method when the value object has a
    /// property of another value object and no hand-written <see cref="Validate()"/> or
    /// <see cref="Validate(ValidationErrorBuilder)"/>. In a project that references <c>DTS.DDD.FluentValidation</c>,
    /// the generator of <c>DTS.DDD</c> writes no override.
    /// </summary>
    [Internal]
    protected virtual bool Validate() => true;

    /// <summary>
    /// Adds a failure for each rule that the value breaks. Override this method in place of <see cref="Validate()"/> when a
    /// caller needs the reason of a refusal.
    /// <para>
    /// Both overloads run. The value is valid when <see cref="Validate()"/> returns <see langword="true"/> and this method
    /// adds no failure. Most value objects override only one of the two. In a project that references
    /// <c>DTS.DDD.FluentValidation</c>, the generator writes this method. Then override neither
    /// overload and write rules instead.
    /// </para>
    /// </summary>
    /// <param name="errors">Collects this run's failures.</param>
    [Internal]
    protected virtual void Validate(ValidationErrorBuilder errors)
    {
    }

    /// <summary>
    /// True when <see cref="Validate(ValidationErrorBuilder)"/> adds nothing whenever <see cref="Validate()"/> returns
    /// <see langword="true"/>. The base then skips the <see cref="ValidationErrorBuilder"/> for a valid value, so a
    /// valid value allocates nothing. The default is <see langword="false"/>, so a hand-written
    /// <see cref="Validate(ValidationErrorBuilder)"/> always runs. When the generator writes both <c>Validate</c>
    /// overloads, the generator also overrides this property to return <see langword="true"/>, because both overloads run
    /// the same rules. With a hand-written <see cref="Validate()"/>, the generator leaves the property at
    /// <see langword="false"/>.
    /// </summary>
    [Internal]
    protected virtual bool CollectsFailuresOnlyWhenInvalid => false;

    /// <summary>
    /// Throws <see cref="InvalidValueObjectException"/> unless <see cref="IsValid"/>. The exception
    /// carries <see cref="ValidationErrors"/>, so even the throwing path says why.
    /// </summary>
    [Internal]
    public virtual void EnsureValidated()
    {
        if (!IsValid)
        {
            throw new InvalidValueObjectException(this.GetType(), ValidationErrors);
        }
    }

    /// <summary>
    /// Runs both halves of the rules once and records the failures. Called only from
    /// <see cref="IsValid"/>.
    /// </summary>
    private IReadOnlyList<ValidationError> RunValidation()
    {
        var verdict = Validate();

        if (verdict && CollectsFailuresOnlyWhenInvalid)
        {
            return Record([]);
        }

        var errors = new ValidationErrorBuilder();
        Validate(errors);

        if (!verdict && !errors.HasErrors)
        {
            // Validate() refused without saying why. Say the little that is known rather than hand the
            // caller an empty list that reads like a pass.
            errors.Add(
                new ValidationError($"{GetType().Name} is not valid.", code: ValidationError.UnspecifiedCode)
                    .With(ValidationError.ValueObjectArgument, GetType().Name));
        }

        return Record(errors.HasErrors ? errors.ToReadOnlyList() : []);
    }

    private IReadOnlyList<ValidationError> Record(IReadOnlyList<ValidationError> errors)
    {
        Volatile.Write(ref _validationErrors, errors);
        return errors;
    }

    [Internal]
    protected abstract IEnumerable<object?> GetEqualityComponents();


    /// <summary>
    /// The hash of <see cref="GetEqualityComponents"/>, for a value object the generator does not write. The
    /// generator writes a hash of its own, from the compared properties, without walking the components.
    /// </summary>
    public override int GetHashCode()
    {
        // A seed, so a value object without components has a hash. Aggregate without one threw on an empty
        // sequence.
        var hash = new HashCode();
        foreach (var component in GetEqualityComponents())
        {
            hash.Add(component);
        }

        return hash.ToHashCode();
    }

    protected ValueObject()
    {
    }

    /// <summary>
    /// Copy constructor used by <c>record with</c>. It deliberately does <b>not</b> copy the cached
    /// verdict: a copy differs from its source in at least one component, so the source's verdict says
    /// nothing about it. The copy revalidates the first time anything asks.
    /// </summary>
    protected ValueObject(ValueObject original)
    {
        ArgumentNullException.ThrowIfNull(original);
        _isValid = null;
        _validationErrors = null;
    }
}

//public abstract record ValueObject<TInterface> : IValueObject where TInterface : class, IValueObject<TInterface>
//{
//    [Internal]
//    public bool IsValidated => _isValid != null;
//    [Internal]
//    public bool IsValid => _isValid ??= Validate((this as TInterface)!);


//    protected bool? _isValid = null;

//    [Internal]
//    public virtual bool Validate(TInterface valueObject) => true;

//    [EditorBrowsable(EditorBrowsableState.Never)]
//    protected static bool ValidateRaw(TInterface valueObject)
//    {
//        return valueObject.Validate(valueObject);
//    }

//    [Internal]
//    public virtual void EnsureValidated()
//    {
//        if (!IsValid)
//        {
//            throw new InvalidValueObjectException(this.GetType());
//        }
//    }

//    [Internal]
//    public abstract IEnumerable<object?> GetEqualityComponents();


//    public override int GetHashCode()
//        => GetEqualityComponents()
//            .Select(x => x?.GetHashCode() ?? 0)
//            .Aggregate((x, y) => x ^ y);

//    protected ValueObject()
//    {
//    }
//}

