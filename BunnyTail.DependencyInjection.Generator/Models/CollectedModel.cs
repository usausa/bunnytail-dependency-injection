namespace BunnyTail.DependencyInjection.Generator.Models;

using SourceGenerateHelper;

internal sealed record CollectedModel(
    FactoryModel? Factory,
    string ServiceType,
    string? ServiceTypeName,
    string? Lifetime,
    int Kind,
    EquatableArray<ReflectedMemberModel> ReflectedMembers);
