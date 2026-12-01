using System.Runtime.InteropServices;
using System.Text;

namespace XtestProbe;

/// <summary>
/// XIM diagnostics: what the input method offers and which input-context attributes it
/// accepts. Prints the style list and tries the combinations one by one, because Xlib
/// reports a rejected attribute by returning NULL from XCreateIC with no reason at all.
/// </summary>
internal static unsafe class XimProbe
{
    private const string LibX11 = "libX11.so.6";
    private const int LC_CTYPE = 0;
    private static string args_im = "";

    public static int Run(IntPtr dpy, string imOverride)
    {
        args_im = string.IsNullOrEmpty(imOverride) ? "@im=ibus" : imOverride;
        Console.WriteLine($"locale set -> {Str(setlocale(LC_CTYPE, Empty))}");
        foreach (string candidate in Candidates(dpy))
        {
            Console.WriteLine($"--- trying XSetLocaleModifiers(\"{candidate}\")");
            Console.WriteLine($"   -> {Str(XSetLocaleModifiers(Marshal.StringToHGlobalAnsi(candidate)))}");
            IntPtr imTry = XOpenIM(dpy, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (imTry == IntPtr.Zero) { Console.WriteLine("   XOpenIM -> NULL"); continue; }
            nint q = Marshal.StringToHGlobalAnsi("queryInputStyle");
            IntPtr qrc = XGetIMValues(imTry, q, out nint sp, IntPtr.Zero);
            Console.WriteLine($"   XOpenIM ok; QueryInputStyle {(qrc == IntPtr.Zero ? "supported" : "unsupported")}");
            Marshal.FreeHGlobal(q);
            XCloseIM(imTry);
        }
        Console.WriteLine($"XMODIFIERS env = {Environment.GetEnvironmentVariable("XMODIFIERS")}");

        XSetLocaleModifiers(Marshal.StringToHGlobalAnsi(args_im));
        IntPtr im = XOpenIM(dpy, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Console.WriteLine($"XOpenIM -> 0x{im.ToInt64():x}");
        if (im == IntPtr.Zero) return 1;

        nint queryKey = Marshal.StringToHGlobalAnsi("queryInputStyle");
        if (XGetIMValues(im, queryKey, out nint stylesPtr, IntPtr.Zero) == IntPtr.Zero && stylesPtr != 0)
        {
            int count = *(ushort*)stylesPtr;
            nint array = *(nint*)((byte*)stylesPtr + 8);
            Console.WriteLine($"supported styles: {count}");
            for (int i = 0; i < count; i++)
                Console.WriteLine($"  [{i}] 0x{*(uint*)(array + i * 4):x8}");
        }
        else
        {
            Console.WriteLine("XGetIMValues(QueryInputStyle) failed");
        }
        Marshal.FreeHGlobal(queryKey);

        ulong root = XRootWindow(dpy, XDefaultScreen(dpy));
        ulong win = XCreateSimpleWindow(dpy, root, 0, 0, 200, 120, 1, 0, 0xFFFFFF);
        XSelectInput(dpy, win, 1L << 0 | 1L << 1);
        XMapWindow(dpy, win);
        XSync(dpy, 0);

        Try(dpy, im, win, "PreeditNothing|StatusNothing 0x408", 0x0008 | 0x0400);
        Try(dpy, im, win, "old 0x05|0x15", 0x05 | 0x15);
        Try(dpy, im, win, "Callbacks|StatusNothing", 0x0002 | 0x0400);
        Try(dpy, im, win, "callbacks/none", 0x01 | 0x15);
        Try(dpy, im, win, "none style (0)", 0);
        return 0;
    }

    /// <summary>The input methods the X server advertises on the root window.</summary>
    private static List<string> Candidates(IntPtr dpy)
    {
        var names = new List<string>();
        nint prop = XInternAtom(dpy, "XIM_SERVERS", 0);
        if (XGetWindowProperty(dpy, XRootWindow(dpy, XDefaultScreen(dpy)), prop, 0, 16, 0, 0,
                out _, out _, out nint nitems, out _, out nint data) != 0 || data == 0)
        {
            names.Add("@im=ibus");
            return names;
        }
        for (int i = 0; i < (int)nitems; i++)
        {
            nint atom = *(nint*)((byte*)data + i * 8);
            IntPtr name = XGetAtomName(dpy, atom);
            string text = name == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(name) ?? "";
            if (name != IntPtr.Zero) XFree(name);
            // Names look like "@server=fcitx"; the modifier string wants "@im=fcitx".
            int eq = text.IndexOf('=');
            if (eq >= 0) names.Add("@im=" + text[(eq + 1)..]);
        }
        XFree(data);
        if (names.Count == 0) names.Add("@im=ibus");
        return names;
    }

    private static unsafe void Try(IntPtr dpy, IntPtr im, ulong win, string label, nint style)
    {
        nint kStyle = Marshal.StringToHGlobalAnsi("inputStyle");
        nint kClient = Marshal.StringToHGlobalAnsi("clientWindow");
        nint kFocus = Marshal.StringToHGlobalAnsi("focusWindow");
        nint ic = XCreateIC(im, kStyle, style, kClient, (nint)win, kFocus, (nint)win, IntPtr.Zero);
        Console.WriteLine($"XCreateIC {label,-18} -> {(ic == IntPtr.Zero ? "NULL" : "0x" + ic.ToInt64().ToString("x"))}");
        if (ic != IntPtr.Zero)
        {
            Console.WriteLine($"  XSetICFocus -> {XSetICFocus(ic)}");
            nint kSpot = Marshal.StringToHGlobalAnsi("spotLocation");
            nint kPreedit = Marshal.StringToHGlobalAnsi("preeditAttributes");
            int* pt = stackalloc int[1];
            pt[0] = (20 << 16) | 40;   // XPoint{40,20} little endian
            nint list = XVaCreateNestedList(0, kSpot, (nint)pt, IntPtr.Zero);
            IntPtr bad = XSetICValues(ic, kPreedit, list, IntPtr.Zero);
            Console.WriteLine($"  nested list -> 0x{list.ToInt64():x}, XSetICValues(preeditAttributes) -> " +
                              (bad == IntPtr.Zero ? "ok" : "failed at " + (Marshal.PtrToStringAnsi(bad) ?? "?")));
            XFree(list);
            Marshal.FreeHGlobal(kSpot);
            Marshal.FreeHGlobal(kPreedit);
            XDestroyIC(ic);
        }
        Marshal.FreeHGlobal(kStyle);
        Marshal.FreeHGlobal(kClient);
        Marshal.FreeHGlobal(kFocus);
    }

    private static string Str(IntPtr p) => p == IntPtr.Zero ? "(null)" : Marshal.PtrToStringAnsi(p) ?? "(empty)";

    private static readonly IntPtr Empty = Marshal.StringToHGlobalAnsi("");

    [DllImport(LibX11)] static extern IntPtr setlocale(int category, IntPtr locale);
    [DllImport(LibX11)] static extern IntPtr XSetLocaleModifiers(IntPtr modifier);
    [DllImport(LibX11)] static extern IntPtr XOpenIM(IntPtr display, IntPtr db, IntPtr resName, IntPtr resClass);
    [DllImport(LibX11)] static extern IntPtr XGetIMValues(IntPtr im, nint k0, out nint stylesReturn, nint end);
    [DllImport(LibX11)] static extern IntPtr XCreateIC(IntPtr im, nint k0, nint v0, nint k1, nint v1, nint k2, nint v2, nint end);
    [DllImport(LibX11)] static extern int XDestroyIC(IntPtr ic);
    [DllImport(LibX11)] static extern int XCloseIM(IntPtr im);
    [DllImport(LibX11)] static extern int XSetICFocus(IntPtr ic);
    [DllImport(LibX11)] static extern IntPtr XSetICValues(IntPtr ic, nint k0, nint v0, nint end);
    [DllImport(LibX11)] static extern nint XVaCreateNestedList(int dummy, nint k0, nint v0, nint end);
    [DllImport(LibX11)] static extern int XFree(IntPtr data);
    [DllImport(LibX11)] static extern nint XInternAtom(IntPtr d, [MarshalAs(UnmanagedType.LPStr)] string name, int onlyIf);
    [DllImport(LibX11)] static extern IntPtr XGetAtomName(IntPtr d, nint atom);
    [DllImport(LibX11)] static extern int XGetWindowProperty(IntPtr d, ulong w, nint property,
        nint offset, nint length, int del, nint reqType, out nint actualType, out int format,
        out nint nitems, out nint bytesAfter, out nint data);
    [DllImport(LibX11)] static extern ulong XRootWindow(IntPtr d, int screen);
    [DllImport(LibX11)] static extern int XDefaultScreen(IntPtr d);
    [DllImport(LibX11)] static extern ulong XCreateSimpleWindow(IntPtr d, ulong parent, int x, int y, uint w, uint h, uint bw, ulong border, ulong bg);
    [DllImport(LibX11)] static extern int XSelectInput(IntPtr d, ulong w, long mask);
    [DllImport(LibX11)] static extern int XMapWindow(IntPtr d, ulong w);
    [DllImport(LibX11)] static extern int XSync(IntPtr d, int discard);
}
