namespace BunnyTail.DependencyInjection.Generator.Models;

using SourceGenerateHelper;

internal sealed record FactoryModel(
    string ImplementationType,
    string ImplementationTypeName,
    bool HasPublicConstructor,
    bool EligibleUnkeyed,
    bool EligibleKeyed,
    bool AmbiguousConstructor,
    bool Disposable,
    string? PostConstruct,
    bool InitializableInterface,
    bool InvalidPostConstruct,
    bool ConflictingPostConstruct,
    EquatableArray<ParameterModel> Parameters,
    EquatableArray<PropertyModel> InjectProperties,
    EquatableArray<string> InvalidInjectProperties,
    EquatableArray<ReflectedMemberModel> ReflectedMembers,
    NameScopeModel? Scope)
{
    public bool HasInitializer => (PostConstruct is not null) || InitializableInterface;

    public bool HasReflectedMember => (InjectProperties.Count > 0) || (ReflectedMembers.Count > 0) || ((PostConstruct is not null) && !InvalidPostConstruct);
}
