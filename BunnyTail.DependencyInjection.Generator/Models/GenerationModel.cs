namespace BunnyTail.DependencyInjection.Generator.Models;

using SourceGenerateHelper;

internal sealed record GenerationModel(
    string AssemblyName,
    EquatableArray<ComponentModel> Components,
    EquatableArray<CollectedModel> Collected,
    EquatableArray<ConventionMethodModel> ConventionMethods,
    EquatableArray<string> SkippedClasses,
    EquatableArray<FactoryModel> ClosedGenericFactories,
    EquatableArray<FactoryModel> GenerateComponentFactoryTargets,
    EquatableArray<string> ReferencedModules);
