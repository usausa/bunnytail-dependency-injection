namespace BunnyTail.DependencyInjection.Generator.Models;

internal sealed record OpenGenericModel(
    string ServiceDefinitionKey,
    string ServiceName,
    ushort ServiceArity,
    string ImplementationMetadataName,
    string FilePath,
    int SpanStart,
    bool IsTryAdd);
