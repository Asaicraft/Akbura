using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Akbura;

/// <summary>
/// Keeps Avalonia's reflection-based conversions available to untrimmed applications.
/// Trimmed applications use the types and conversions known to the compiler.
/// </summary>
internal static class ReflectionConversions
{
    private const string SwitchName = "Akbura.EnableReflectionConversions";

    [FeatureSwitchDefinition(SwitchName)]
    [FeatureGuard(typeof(RequiresUnreferencedCodeAttribute))]
    [UnconditionalSuppressMessage("Trimming", "IL4000",
        Justification = "Akbura.targets substitutes false for trimmed applications. Native AOT also disables dynamic code.")]
    public static bool IsEnabled => RuntimeFeature.IsDynamicCodeSupported &&
        (!AppContext.TryGetSwitch(SwitchName, out var enabled) || enabled);
}
