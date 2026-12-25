namespace BunnyTail.DependencyInjection.Generator.Models;

using SourceGenerateHelper;

internal sealed record ConventionRegistrationModel(
    FactoryModel Factory,
    string Lifetime,
    string? ServiceType,
    string? AsTypeName,
    EquatableArray<TypeNameModel> Interfaces,
    NameScopeModel? Scope);
