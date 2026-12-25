namespace BunnyTail.DependencyInjection.Generator.Models;

using System.Collections.Immutable;

using SourceGenerateHelper;

internal sealed record GenerationInput(
    ImmutableArray<Result<ComponentTargetModel>> Singletons,
    ImmutableArray<Result<ComponentTargetModel>> Scopeds,
    ImmutableArray<Result<ComponentTargetModel>> Transients,
    ImmutableArray<Result<CollectedTargetModel>> Collected,
    ImmutableArray<Result<MethodModel>> Methods,
    EquatableArray<CandidateModel> Candidates,
    ImmutableArray<Result<FactoryModel>> GenerateComponentFactoryTargets,
    ExternalScanResult ExternalScan,
    ClosedGenericScanResult ClosedGenerics,
    string AssemblyName,
    EquatableArray<string> ReferencedModules,
    EquatableArray<string> IgnoreInterfaces);
