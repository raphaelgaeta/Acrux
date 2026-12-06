using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Acrux;

/// <summary>
/// The two functions every COM server DLL exports. Under Native AOT,
/// [UnmanagedCallersOnly(EntryPoint = ...)] becomes a real export of the DLL,
/// like __declspec(dllexport) in C++.
/// </summary>
public static unsafe class Exports
{
    // .NET objects to COM pointers without reflection, which AOT doesn't have
    private static readonly StrategyBasedComWrappers ComWrappers = new();

    // COM calls it with the CLSID it read from the package manifest
    [UnmanagedCallersOnly(EntryPoint = "DllGetClassObject")]
    public static int DllGetClassObject(Guid* rclsid, Guid* riid, nint* ppv)
    {
        if (ppv is null)
            return HResult.E_POINTER;
        *ppv = 0;

        if (*rclsid != AcruxCommand.Clsid)
            return HResult.CLASS_E_CLASSNOTAVAILABLE;

        return QueryInterface(new ClassFactory(), *riid, out *ppv);
    }

    // A Native AOT DLL can't be unloaded: the answer is always no
    [UnmanagedCallersOnly(EntryPoint = "DllCanUnloadNow")]
    public static int DllCanUnloadNow() => HResult.S_FALSE;

    // Wraps a .NET object in a COM pointer and asks it for the caller's interface
    internal static int QueryInterface(object instance, Guid iid, out nint ppv)
    {
        nint unknown = ComWrappers.GetOrCreateComInterfaceForObject(instance, CreateComInterfaceFlags.None);
        try
        {
            return Marshal.QueryInterface(unknown, in iid, out ppv);
        }
        finally
        {
            // GetOrCreate... added a reference and QueryInterface another, which
            // is the caller's: dropping ours keeps the count right
            Marshal.Release(unknown);
        }
    }
}
