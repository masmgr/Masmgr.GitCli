#if NETSTANDARD2_0
namespace System.Diagnostics.CodeAnalysis
{
    // Nullable flow annotation for consumers targeting .NET Framework.
    [AttributeUsage(AttributeTargets.Parameter)]
    internal sealed class NotNullWhenAttribute : Attribute
    {
        public NotNullWhenAttribute(bool returnValue) => ReturnValue = returnValue;

        public bool ReturnValue { get; }
    }
}
#endif
