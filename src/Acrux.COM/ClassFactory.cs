using System.Runtime.InteropServices.Marshalling;

namespace Acrux;

/// <summary>
/// COM has no "new": whoever uses the object asks the DLL for a factory
/// (IClassFactory), and the factory makes the instance. This one makes the
/// AcruxCommand.
/// </summary>
[GeneratedComClass]
internal sealed partial class ClassFactory : IClassFactory
{
    public int CreateInstance(nint pUnkOuter, in Guid riid, out nint ppvObject)
    {
        ppvObject = 0;

        // COM aggregation: an old feature almost no server supports
        if (pUnkOuter != 0)
            return HResult.CLASS_E_NOAGGREGATION;

        return Exports.QueryInterface(new AcruxCommand(), riid, out ppvObject);
    }

    // Only matters to a DLL that can be unloaded, and an AOT one never is
    public int LockServer(int fLock) => HResult.S_OK;
}
