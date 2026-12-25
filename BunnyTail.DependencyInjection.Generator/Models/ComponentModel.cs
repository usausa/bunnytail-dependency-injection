namespace BunnyTail.DependencyInjection.Generator.Models;

using SourceGenerateHelper;

internal sealed record ComponentModel(
    FactoryModel Factory,
    string Lifetime,
    string? AsType,
    string? AsTypeName,
    string? KeyLiteral,
    bool IsKeyExpression,
    string? Tracking,
    bool WithInterfaces,
    EquatableArray<TypeNameModel> Interfaces,
    NameScopeModel? Scope);
