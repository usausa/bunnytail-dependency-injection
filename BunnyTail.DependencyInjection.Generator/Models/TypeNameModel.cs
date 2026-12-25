namespace BunnyTail.DependencyInjection.Generator.Models;

internal sealed record TypeNameModel(
    string Key,
    string Name,
    bool IsReferable,
    bool IsUncertain);
