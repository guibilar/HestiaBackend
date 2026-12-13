using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Hestia.Modules.Finance.Contracts;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>
/// Checks the input DTOs of the Finance endpoints before the endpoint runs: their data annotations
/// (<c>[Required]</c>, <c>[MaxLength]</c>, <c>[Cents]</c>, ...), <see cref="IValidatableObject"/>, and a null in a
/// property that cannot be null. A failure answers 400 with the messages by property, in the same shape as
/// <c>InvalidInputException</c>. (The controllers of the old finance service did this check; minimal APIs do not.)
/// </summary>
public sealed class InputValidationFilter : IEndpointFilter
{
    private static readonly Assembly Contracts = typeof(IFinanceQueries).Assembly;
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> NotNullProperties = new();

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        foreach (var argument in context.Arguments)
        {
            if (argument is not null && argument.GetType().Assembly == Contracts && Validate(argument) is { Count: > 0 } errors)
            {
                return TypedResults.ValidationProblem(errors);
            }
        }
        return await next(context);
    }

    /// <summary>The messages of an input DTO that is not valid, by property name. Empty when it is valid.</summary>
    public static Dictionary<string, string[]> Validate(object input)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(input, new ValidationContext(input), results, validateAllProperties: true);

        var errors = new Dictionary<string, List<string>>();
        foreach (var result in results)
        {
            var members = result.MemberNames.Any() ? result.MemberNames : [""];
            foreach (var member in members)
            {
                Add(errors, member, result.ErrorMessage ?? "The value is not valid.");
            }
        }
        // A property that cannot be null in C# (string Name) can still get null from JSON ("name": null).
        foreach (var property in NotNullProperties.GetOrAdd(input.GetType(), FindNotNullProperties))
        {
            if (property.GetValue(input) is null && !errors.ContainsKey(property.Name))
            {
                Add(errors, property.Name, $"The {property.Name} field is required.");
            }
        }
        return errors.ToDictionary(error => error.Key, error => error.Value.ToArray());
    }

    private static void Add(Dictionary<string, List<string>> errors, string member, string message)
    {
        if (!errors.TryGetValue(member, out var messages))
        {
            errors[member] = messages = [];
        }
        messages.Add(message);
    }

    private static PropertyInfo[] FindNotNullProperties(Type type)
    {
        var nullability = new NullabilityInfoContext();
        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.CanRead && property.GetIndexParameters().Length == 0 && !property.PropertyType.IsValueType
                && nullability.Create(property).ReadState == NullabilityState.NotNull)
            .ToArray();
    }
}
