#if NETFRAMEWORK
namespace System.Runtime.CompilerServices
{
    // C# 9 record 的 init-only setter 在 .NET Framework 上需要此标记类型。
    internal static class IsExternalInit { }
}
#endif
