using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace PD.Platform.Windows;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct UiaRect(double Left, double Top, double Width, double Height)
{
    internal bool Contains(double x, double y) => Width > 0 && Height > 0 &&
        x >= Left && x < Left + Width && y >= Top && y < Top + Height;
}

[GeneratedComInterface, Guid("D6DD68D1-86FD-4332-8666-9ABEDEA2D24C")]
internal partial interface IUiaSimple
{
    [PreserveSig] int Options(out int options);
    [PreserveSig] int Pattern(int id, out nint provider);
    [PreserveSig] int Property(int id, nint variant);
    [PreserveSig] int Host(out nint provider);
}

[GeneratedComInterface, Guid("F7063DA8-8359-439C-9297-BBC5299A7D87")]
internal partial interface IUiaFragment
{
    [PreserveSig] int Navigate(int direction, out nint provider);
    [PreserveSig] int RuntimeId(out nint ids);
    [PreserveSig] int Bounds(out UiaRect bounds);
    [PreserveSig] int EmbeddedRoots(out nint roots);
    [PreserveSig] int SetFocus();
    [PreserveSig] int Root(out nint provider);
}

[GeneratedComInterface, Guid("620CE2A5-AB8F-40A9-86CB-DE3C75599B58")]
internal partial interface IUiaRoot
{
    [PreserveSig] int FromPoint(double x, double y, out nint provider);
    [PreserveSig] int Focused(out nint provider);
}

[GeneratedComInterface, Guid("54FCB24B-E18E-47A2-B4D3-ECCBE77599A2")]
internal partial interface IUiaInvoke { [PreserveSig] int Invoke(); }

[GeneratedComInterface, Guid("56D00BD0-C4F4-433C-A836-1A52A57E0892")]
internal partial interface IUiaToggle
{
    [PreserveSig] int Toggle();
    [PreserveSig] int ToggleState(out int state);
}

[GeneratedComInterface, Guid("FB8B03AF-3BDF-48D4-BD36-1A65793BE168")]
internal partial interface IUiaSelection
{
    [PreserveSig] int Selected(out nint items);
    [PreserveSig] int Multiple(out int enabled);
    [PreserveSig] int Required(out int required);
}

[GeneratedComInterface, Guid("2ACAD808-B2D4-452D-A407-91FF1AD167B2")]
internal partial interface IUiaSelectionItem
{
    [PreserveSig] int Select();
    [PreserveSig] int Add();
    [PreserveSig] int Remove();
    [PreserveSig] int IsSelected(out int selected);
    [PreserveSig] int Container(out nint provider);
}

[GeneratedComInterface, Guid("C7935180-6FB3-4201-B174-7DF73ADBF64A")]
internal partial interface IUiaValue
{
    [PreserveSig] int SetValue(nint value);
    [PreserveSig] int Value(out nint value);
    [PreserveSig] int ReadOnly(out int readOnly);
}

[GeneratedComInterface, Guid("36DC7AEF-33E6-4691-AFE1-2BE7274B3D33")]
internal partial interface IUiaRange
{
    [PreserveSig] int SetValue(double value);
    [PreserveSig] int Value(out double value);
    [PreserveSig] int ReadOnly(out int readOnly);
    [PreserveSig] int Maximum(out double value);
    [PreserveSig] int Minimum(out double value);
    [PreserveSig] int LargeChange(out double value);
    [PreserveSig] int SmallChange(out double value);
}

internal static partial class NativeMethods
{
    [LibraryImport("UIAutomationCore.dll")]
    internal static partial nint UiaReturnRawElementProvider(nint hwnd, nuint wParam, nint lParam, nint provider);
    [LibraryImport("UIAutomationCore.dll")]
    internal static partial int UiaHostProviderFromHwnd(nint hwnd, out nint provider);
    [LibraryImport("UIAutomationCore.dll")]
    internal static partial int UiaDisconnectProvider(nint provider);
    [LibraryImport("UIAutomationCore.dll")]
    internal static partial int UiaClientsAreListening();
    [LibraryImport("UIAutomationCore.dll")]
    internal static partial int UiaRaiseAutomationEvent(nint provider, int eventId);
    [LibraryImport("UIAutomationCore.dll")]
    internal static partial int UiaRaiseAutomationPropertyChangedEvent(nint provider, int property, UiaVariant oldValue, UiaVariant newValue);
    [LibraryImport("oleaut32.dll")]
    internal static partial nint SafeArrayCreateVector(ushort type, int lower, uint count);
    [LibraryImport("oleaut32.dll")]
    internal static partial int SafeArrayAccessData(nint array, out nint data);
    [LibraryImport("oleaut32.dll")]
    internal static partial int SafeArrayUnaccessData(nint array);
    [LibraryImport("oleaut32.dll")]
    internal static partial int SafeArrayDestroy(nint array);
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct UiaVariant
{
    private readonly ushort _type, _reserved1, _reserved2, _reserved3;
    private readonly nint _part1, _part2;

    // VARIANT's value union is 8 bytes on x86 and 16 on x64.
    internal UiaVariant(ushort type, nint part1)
    {
        _type = type;
        _part1 = part1;
    }
}
