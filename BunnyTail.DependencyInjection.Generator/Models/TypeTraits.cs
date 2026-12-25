namespace BunnyTail.DependencyInjection.Generator.Models;

using System;

[Flags]
internal enum TypeTraits
{
    None = 0,
    NullableReference = 1,
    NullableValue = 2,
    Unverified = 4,
    ObsoleteError = 8,
    UnresolvedName = 16
}
