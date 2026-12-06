using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Acrux;
// The values of EXPCMDSTATE and EXPCMDFLAGS (shobjidl_core.h)
internal static class Ecs
{
    public const uint Enabled = 0x0;
    public const uint Disabled = 0x1;   // shown grayed out
    public const uint Hidden = 0x2;
}

internal static class Ecf
{
    public const uint Default = 0x0;
    public const uint HasSubCommands = 0x1;
}

// The interface IDs handed to QueryInterface; the same as the [Guid]s below
internal static class Iid
{
    public static readonly Guid ExplorerCommand = new("a08ce4d0-fa25-44ab-b57c-c7b1c323e0b9");
    public static readonly Guid EnumExplorerCommand = new("a88826f8-186f-4987-aade-ea0cef8fbfe8");
}


// The list of a submenu's items. Next fills an array of pointers, so it is
// declared with pointers, as in C.
[GeneratedComInterface]
[Guid("a88826f8-186f-4987-aade-ea0cef8fbfe8")]
internal unsafe partial interface IEnumExplorerCommand
{
    [PreserveSig] int Next(uint celt, nint* pUICommand, uint* pceltFetched);
    [PreserveSig] int Skip(uint celt);
    [PreserveSig] int Reset();
    [PreserveSig] int Clone(out nint ppenum);
}
// The COM return codes this project uses
internal static class HResult
{
    public const int S_OK = 0;
    public const int S_FALSE = 1;
    public const int E_NOTIMPL = unchecked((int)0x80004001);
    public const int E_POINTER = unchecked((int)0x80004003);
    public const int CLASS_E_NOAGGREGATION = unchecked((int)0x80040110);
    public const int CLASS_E_CLASSNOTAVAILABLE = unchecked((int)0x80040111);
}

// ---------------------------------------------------------------------------
// Windows COM interfaces, declared again in C#.
//
// A COM interface is a table of function pointers (vtable) reached by
// POSITION: the methods here must be in the order of the SDK header
// (shobjidl_core.h). Their names don't matter; their order does.
//
// [PreserveSig]: the method returns the raw HRESULT (int). Without it, the
// generator would turn HRESULTs into exceptions, thrown each time the menu
// opens, and would hide the COM protocol.
// ---------------------------------------------------------------------------

[GeneratedComInterface]
[Guid("a08ce4d0-fa25-44ab-b57c-c7b1c323e0b9")]
internal partial interface IExplorerCommand
{
    // Output strings (LPWSTR*) go out as nint: the Explorer frees them with
    // CoTaskMemFree, so they are allocated with CoTaskMemAlloc
    // (Marshal.StringToCoTaskMemUni). Done by hand, the contract stays visible.
    [PreserveSig] int GetTitle(IShellItemArray? psiItemArray, out nint ppszName);
    [PreserveSig] int GetIcon(IShellItemArray? psiItemArray, out nint ppszIcon);
    [PreserveSig] int GetToolTip(IShellItemArray? psiItemArray, out nint ppszInfotip);
    [PreserveSig] int GetCanonicalName(out Guid pguidCommandName);
    [PreserveSig] int GetState(IShellItemArray? psiItemArray, int fOkToBeSlow, out uint pCmdState);
    [PreserveSig] int Invoke(IShellItemArray? psiItemArray, nint pbc);
    [PreserveSig] int GetFlags(out uint pFlags);
    [PreserveSig] int EnumSubCommands(out nint ppEnum);
}

[GeneratedComInterface]
[Guid("b63ea76d-1f85-456f-a19c-48159efa858b")]
internal partial interface IShellItemArray
{
    // The first four are never called, but must exist so GetCount and
    // GetItemAt land on their places in the vtable (simplified to nint)
    [PreserveSig] int BindToHandler(nint pbc, nint bhid, nint riid, nint ppvOut);
    [PreserveSig] int GetPropertyStore(int flags, nint riid, nint ppv);
    [PreserveSig] int GetPropertyDescriptionList(nint keyType, nint riid, nint ppv);
    [PreserveSig] int GetAttributes(int attribFlags, uint sfgaoMask, nint psfgaoAttribs);
    [PreserveSig] int GetCount(out uint pdwNumItems);
    [PreserveSig] int GetItemAt(uint dwIndex, out IShellItem ppsi);
    // EnumItems comes next: methods at the END of a vtable can be left out
}

[GeneratedComInterface]
[Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
internal partial interface IShellItem
{
    [PreserveSig] int BindToHandler(nint pbc, nint bhid, nint riid, nint ppv);
    [PreserveSig] int GetParent(nint ppsi);
    [PreserveSig] int GetDisplayName(uint sigdnName, out nint ppszName);
}

[GeneratedComInterface]
[Guid("00000001-0000-0000-C000-000000000046")]
internal partial interface IClassFactory
{
    [PreserveSig] int CreateInstance(nint pUnkOuter, in Guid riid, out nint ppvObject);
    [PreserveSig] int LockServer(int fLock);
}
