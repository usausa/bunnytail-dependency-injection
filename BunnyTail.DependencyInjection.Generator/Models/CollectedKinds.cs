namespace BunnyTail.DependencyInjection.Generator.Models;

internal static class CollectedKinds
{
    public const byte Direct = 0;
    public const byte FactoryOnly = 1;
    public const byte Keyed = 2;
    public const byte ActivationOnly = 3;
    public const byte ServiceOnly = 4;
    public const byte AnalysisOnly = 5;
}
