using System.Diagnostics;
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

    // Hidden where it could only refuse, judged by the name alone (opening the
    // file here would slow every right-click): a file already in the target's
    // format, which would also be its own output
    public int GetState(IShellItemArray? psiItemArray, int fOkToBeSlow, out uint pCmdState)
    {
        string? path = AcruxCommand.FirstFileSystemPath(psiItemArray);
        pCmdState = path is not null && Path.GetExtension(path).Equals("." + target, StringComparison.OrdinalIgnoreCase)
            ? Ecs.Hidden
            : Ecs.Enabled;
        return HResult.S_OK;
    }

    // Starts the CLI and returns at once: the conversion runs in its own
    // process and console window, not in the Explorer's
    public int Invoke(IShellItemArray? psiItemArray, nint pbc)
    {
        // No exception may cross into native code: everything stays in the try
        try
        {
            string? path = AcruxCommand.FirstFileSystemPath(psiItemArray);
            if (path is null || ThisDll.Folder is null)
                return HResult.S_OK;

            // Same folder and name, the target's extension; never over a file
            // that is already there (convert would replace it)
            string output = Path.ChangeExtension(path, target);
            if (File.Exists(output))
            {
                Message.Show($"{Path.GetFileName(output)} already exists.");
                return HResult.S_OK;
            }

            // The CLI where the setup puts it, {app}\cli, next to this DLL.
            // One Add per argument: ArgumentList quotes each one whole.
            var psi = new ProcessStartInfo(Path.Combine(ThisDll.Folder, "cli", "acrux.exe")) { UseShellExecute = false };
            psi.ArgumentList.Add("convert");
            psi.ArgumentList.Add(path);
            psi.ArgumentList.Add("--to");
            psi.ArgumentList.Add(target);
            psi.ArgumentList.Add("--output");
            psi.ArgumentList.Add(output);
            using var _ = Process.Start(psi);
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
}

/// <summary>
/// The file in the window app, which sits next to this DLL as in the setup's
/// folder ({app}\Acrux.exe) and takes the file as its argument, like a double
/// click: "Open in Acrux" (the grid), or with <paramref name="option"/>
/// "--filter", "Filter..." (the filter window alone). The app is a window
/// program: no console.
/// </summary>
[GeneratedComClass]
internal sealed partial class OpenCommand(string title, string? option = null) : IExplorerCommand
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

    // Every type the menu shows on, the app opens
    public int GetState(IShellItemArray? psiItemArray, int fOkToBeSlow, out uint pCmdState)
    {
        pCmdState = Ecs.Enabled;
        return HResult.S_OK;
    }

    public int Invoke(IShellItemArray? psiItemArray, nint pbc)
    {
        // No exception may cross into native code: everything stays in the try
        try
        {
            string? path = AcruxCommand.FirstFileSystemPath(psiItemArray);
            if (path is null || ThisDll.Folder is null)
                return HResult.S_OK;

            string app = Path.Combine(ThisDll.Folder, "Acrux.exe");
            if (!File.Exists(app))
            {
                Message.Show($"The Acrux app isn't next to the menu's DLL: {app}");
                return HResult.S_OK;
            }

            var psi = new ProcessStartInfo(app) { UseShellExecute = false };
            if (option is not null)
                psi.ArgumentList.Add(option);
            psi.ArgumentList.Add(path);
            using var _ = Process.Start(psi);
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
}

/// <summary>
/// A message box. It holds the Explorer until it is closed, so it is only
/// for what the click can't go on without.
/// </summary>
internal static partial class Message
{
    public static void Show(string text) => MessageBoxW(0, text, "Acrux", 0);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint owner, string text, string caption, uint type);
}