using System.Runtime.InteropServices;
using System.Text;

namespace XtestProbe;

/// <summary>
/// Live XIM experiment: opens the input method named by XMODIFIERS (or one given on the
/// command line), creates an input context, then injects a real key through XTEST and
/// reports what XFilterEvent and Xutf8LookupString say about it. This is the only way to
/// tell a working input method from a stale XIM_SERVERS entry that eats every keystroke.
/// </summary>
internal static unsafe class XimLiveProbe
{
    private const string LibX11 = "libX11.so.6";
    private const string LibXtst = "libXtst.so.6";
    private const int KeyPress = 2, KeyRelease = 3;

    public static int Run(IntPtr dpy, string im)
    {
        setlocale(0, Empty);
        Console.WriteLine($"XSetLocaleModifiers({im}) -> {Str(XSetLocaleModifiers(Marshal.StringToHGlobalAnsi(im)))}");

        ulong root = XRootWindow(dpy, XDefaultScreen(dpy));
        ulong win = XCreateSimpleWindow(dpy, root, 50, 50, 240, 120, 1, 0, 0xFFFFFF);
        XSelectInput(dpy, win, 1L << 0 | 1L << 1);
        XMapWindow(dpy, win);
        // The window must be VIEWABLE before it can take input focus; pump until MapNotify.
        long mapDeadline = Environment.TickCount64 + 1000;
        while (XPending(dpy) == 0 && Environment.TickCount64 < mapDeadline) Thread.Sleep(10);
        while (XPending(dpy) > 0)
        {
            byte* pending = (byte*)Marshal.AllocHGlobal(192);
            XNextEvent(dpy, (nint)pending);
            Marshal.FreeHGlobal((nint)pending);
        }
        XSetInputFocus(dpy, win, 1, IntPtr.Zero);
        XSync(dpy, 0);

        IntPtr imh = XOpenIM(dpy, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Console.WriteLine($"XOpenIM -> {(imh == IntPtr.Zero ? "NULL" : "ok")}");
        if (imh == IntPtr.Zero) return 1;

        nint kStyle = Marshal.StringToHGlobalAnsi("inputStyle");
        nint kClient = Marshal.StringToHGlobalAnsi("clientWindow");
        nint kFocus = Marshal.StringToHGlobalAnsi("focusWindow");
        nint ic = XCreateIC(imh, kStyle, 0x0008 | 0x0400, kClient, (nint)win, kFocus, (nint)win, IntPtr.Zero);
        Console.WriteLine($"XCreateIC(PreeditNothing|StatusNothing) -> {(ic == IntPtr.Zero ? "NULL" : "ok")}");
        if (ic == IntPtr.Zero) return 1;
        Console.WriteLine($"XSetICFocus -> {XSetICFocus(ic)}");

        // Textbook XIM client duty: the IM tells us which events it needs on the window
        // for its own protocol traffic, and we must select them or its replies never arrive.
        nint kFilter = Marshal.StringToHGlobalAnsi("filterEvents");
        XGetICValues(ic, kFilter, out nint filterMask, IntPtr.Zero);
        Marshal.FreeHGlobal(kFilter);
        Console.WriteLine($"XNFilterEvents = 0x{filterMask:x}");
        if (filterMask != 0)
            XSelectInput(dpy, win, (long)(1L << 0 | 1L << 1) | filterMask);
        XSync(dpy, 0);

        uint keycode = XKeysymToKeycode(dpy, 'a');
        Console.WriteLine($"injecting 'a' (keycode {keycode}) …");
        XTestFakeKeyEvent(dpy, keycode, 1, 0);
        XTestFakeKeyEvent(dpy, keycode, 0, 0);
        XFlush(dpy);

        Span<byte> buf = stackalloc byte[64];
        long deadline = Environment.TickCount64 + 1500;
        int seen = 0;
        while (Environment.TickCount64 < deadline)
        {
            if (XPending(dpy) <= 0) { Thread.Sleep(20); continue; }
            byte* ev = (byte*)Marshal.AllocHGlobal(192);
            XNextEvent(dpy, (nint)ev);
            int type = *(int*)ev;
            if (type != KeyPress && type != KeyRelease) { Marshal.FreeHGlobal((nint)ev); continue; }
            int filtered = XFilterEvent((nint)ev, win);
            fixed (byte* b = buf)
            {
                int n = Xutf8LookupString(ic, (nint)ev, b, 64, out int keysym, out _);
                string text = n > 0 ? Encoding.UTF8.GetString(buf.Slice(0, n)) : "";
                Console.WriteLine($"  {(type == KeyPress ? "press" : "release")} send_event={*(int*)(ev + 16) != 0} " +
                                  $"filtered={filtered} lookup: n={n} keysym=0x{keysym:x} text='{text}'");
            }
            Marshal.FreeHGlobal((nint)ev);
            if (++seen >= 6) break;
        }
        Console.WriteLine(seen == 0 ? "no key events at all" : $"{seen} key events seen");
        return 0;
    }

    private static string Str(IntPtr p) => p == IntPtr.Zero ? "(null)" : Marshal.PtrToStringAnsi(p) ?? "(empty)";
    private static readonly IntPtr Empty = Marshal.StringToHGlobalAnsi("");

    [DllImport(LibX11)] static extern IntPtr setlocale(int category, IntPtr locale);
    [DllImport(LibX11)] static extern IntPtr XSetLocaleModifiers(IntPtr modifier);
    [DllImport(LibX11)] static extern IntPtr XOpenIM(IntPtr d, IntPtr db, IntPtr rn, IntPtr rc);
    [DllImport(LibX11)] static extern IntPtr XCreateIC(IntPtr im, nint k0, nint v0, nint k1, nint v1, nint k2, nint v2, nint end);
    [DllImport(LibX11)] static extern int XSetICFocus(IntPtr ic);
    [DllImport(LibX11)] static extern int XGetICValues(IntPtr ic, nint k0, out nint maskReturn, nint end);
    [DllImport(LibX11)] static extern int XFilterEvent(nint eventPtr, ulong window);
    [DllImport(LibX11)] static extern int Xutf8LookupString(IntPtr ic, nint ev, byte* buf, int len, out int keysym, out IntPtr status);
    [DllImport(LibX11)] static extern int XPending(IntPtr d);
    [DllImport(LibX11)] static extern int XNextEvent(IntPtr d, nint eventReturn);
    [DllImport(LibX11)] static extern int XFlush(IntPtr d);
    [DllImport(LibX11)] static extern int XSync(IntPtr d, int discard);
    [DllImport(LibX11)] static extern ulong XRootWindow(IntPtr d, int screen);
    [DllImport(LibX11)] static extern int XDefaultScreen(IntPtr d);
    [DllImport(LibX11)] static extern ulong XCreateSimpleWindow(IntPtr d, ulong parent, int x, int y, uint w, uint h, uint bw, ulong border, ulong bg);
    [DllImport(LibX11)] static extern int XSelectInput(IntPtr d, ulong w, long mask);
    [DllImport(LibX11)] static extern int XMapWindow(IntPtr d, ulong w);
    [DllImport(LibX11)] static extern int XSetInputFocus(IntPtr d, ulong w, int revert, IntPtr time);
    [DllImport(LibX11)] static extern uint XKeysymToKeycode(IntPtr d, nint keysym);
    [DllImport(LibXtst)] static extern int XTestFakeKeyEvent(IntPtr d, uint keycode, int isDown, ulong delay);
}
