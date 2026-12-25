namespace BunnyTail.DependencyInjection.Generator.Models;

using SourceGenerateHelper;

internal sealed record ConventionMethodModel(
    string? Namespace,
    string ClassName,
    string Signature,
    string ParameterName,
    EquatableArray<ConventionRegistrationModel> Registrations);
