namespace BunnyTail.DependencyInjection.Generator.Models;

internal sealed record ParameterModel(
    string ServiceType,
    string ServiceTypeName,
    string? TypeOfExpression,
    bool InCompilation,
    bool IsValueType,
    bool HasDefaultValue,
    int Kind,
    string? KeyLiteral);
