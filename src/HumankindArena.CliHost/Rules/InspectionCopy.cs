using System.Runtime.CompilerServices;

namespace HumankindArena.CliHost;

// A one-request overlay shares read-only fields with the observation. Each
// caller replaces the collection it edits. No copying API is exported by DTOs.
internal static class InspectionCopy
{
    [UnsafeAccessor(UnsafeAccessorKind.Method,Name="MemberwiseClone")]
    private static extern object Copy(object source);

    internal static T ShallowCopy<T>(this T source) where T : class => (T)Copy(source);
}
