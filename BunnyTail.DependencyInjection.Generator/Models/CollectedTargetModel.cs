namespace BunnyTail.DependencyInjection.Generator.Models;

using SourceGenerateHelper;

internal sealed record CollectedTargetModel(
    FactoryModel? Factory,
    string ServiceType,
    string? ServiceTypeName,
    string? Lifetime,
    int Kind,
    EquatableArray<ReflectedMemberModel> ReflectedMembers,
    string FilePath,
    int SpanStart);
