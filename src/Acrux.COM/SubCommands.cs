using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Acrux;

/// <summary>
/// The list the Explorer walks to build a submenu (IEnumExplorerCommand): it
/// asks Next for items until it gets fewer than it asked for.
/// </summary>
[GeneratedComClass]
internal sealed unsafe partial class SubCommandList(IExplorerCommand[] commands) : IEnumExplorerCommand
{
    private int next;

    public int Next(uint celt, nint* pUICommand, uint* pceltFetched)
    {
        uint fetched = 0;
        while (fetched < celt && next < commands.Length)
        {
            // each pointer goes out with a reference, which the Explorer releases
            int hr = Exports.QueryInterface(commands[next], Iid.ExplorerCommand, out pUICommand[fetched]);
            if (hr < 0)
                return hr;
            next++;
            fetched++;
        }
        if (pceltFetched != null)
            *pceltFetched = fetched;
        return fetched == celt ? HResult.S_OK : HResult.S_FALSE;
    }

    // "Not currently implemented" in Windows' own documentation
    public int Skip(uint celt) => HResult.E_NOTIMPL;

    public int Reset()
    {
        next = 0;
        return HResult.S_OK;
    }

    public int Clone(out nint ppenum)
    {
        ppenum = 0;
        return HResult.E_NOTIMPL;
    }
}

[GeneratedComClass]
internal sealed partial class ConvertCommand(string title, string target) : IExplorerCommand
{
    public int GetTitle(IShellItemArray? psiItemArray, out nint ppszName)
    {
        ppszName = Marshal.StringToCoTaskMemUni(title);
        return HResult.S_OK;
    }

    public int GetIcon(IShellItemArray? psiItemArray, out nint ppszIcon)
    {
        ppszIcon = 0;
        return HResult.E_NOTIMPL;
    }

    public int GetToolTip(IShellItemArray? psiItemArray, out nint ppszInfotip)
    {
        ppszInfotip = 0;
        return HResult.E_NOTIMPL;
    }

    public int GetCanonicalName(out Guid pguidCommandName)
    {
        pguidCommandName = Guid.Empty;
        return HResult.S_OK;
    }

    public int GetState(IShellItemArray? psiItemArray, int fOkToBeSlow, out uint pCmdState)
    {
        pCmdState = Ecs.Enabled;
        return HResult.S_OK;
    }

    // A demo: the message box holds the Explorer until it is closed. The real
    // one starts a program and returns at once.
    public int Invoke(IShellItemArray? psiItemArray, nint pbc)
    {
        try
        {
            string? path = AcruxCommand.FirstFileSystemPath(psiItemArray);
            MessageBoxW(0, $"{title}\n{path}\n(to {target})", "Acrux", 0);
            return HResult.S_OK;
        }
        catch (Exception ex)
        {
            return ex.HResult;
        }
    }

    public int GetFlags(out uint pFlags)
    {
        pFlags = Ecf.Default;
        return HResult.S_OK;
    }

    // Windows has no submenu inside a submenu
    public int EnumSubCommands(out nint ppEnum)
    {
        ppEnum = 0;
        return HResult.E_NOTIMPL;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint owner, string text, string caption, uint type);
}