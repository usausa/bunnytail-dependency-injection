namespace BunnyTail.DependencyInjection.Generator.Models;

using SourceGenerateHelper;

internal sealed record NameScopeModel(
    string? Namespace,
    string ClassName,
    EquatableArray<UsingInfo> Usings);
