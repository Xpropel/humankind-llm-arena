using System;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// Marks a non-nullable numeric DTO property or interop boundary whose default value (typically -1)
    /// represents an explicit native engine invalid/unknown sentinel retained for wire compatibility.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class NativeSentinelAttribute : Attribute
    {
        public string Meaning { get; }

        public NativeSentinelAttribute(string meaning)
        {
            if (string.IsNullOrWhiteSpace(meaning))
                throw new ArgumentException("NativeSentinel meaning must be non-empty.", nameof(meaning));
            Meaning = meaning;
        }
    }
}
