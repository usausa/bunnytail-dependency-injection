namespace BunnyTail.DependencyInjection.Internal;

using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static class ParameterDefaults
{
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "RuntimeHelpers.GetUninitializedObject is called only for value types, and it does not run a constructor.")]
    public static bool TryGetDefaultValue(ParameterInfo parameter, out object? defaultValue)
    {
        defaultValue = null;
        if (!parameter.HasDefaultValue)
        {
            return false;
        }

        var value = parameter.DefaultValue;
        var parameterType = parameter.ParameterType;
        var underlyingType = Nullable.GetUnderlyingType(parameterType);

        if (value is null)
        {
            if (parameterType.IsValueType && (underlyingType is null))
            {
                defaultValue = RuntimeHelpers.GetUninitializedObject(parameterType);
                return true;
            }

            defaultValue = null;
            return true;
        }

        var valueType = underlyingType ?? parameterType;
        if (valueType.IsEnum && (value.GetType() != valueType))
        {
            defaultValue = Enum.ToObject(valueType, value);
            return true;
        }

        defaultValue = value;
        return true;
    }
}
