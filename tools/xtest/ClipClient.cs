using System.Runtime.InteropServices;
using System.Text;

namespace XtestProbe;

/// <summary>
/// An independent X client for the CLIPBOARD selection: it asks another application for
/// its text, and it owns the selection itself when asked to. Used to check Acrux's
/// clipboard from the outside — a second process is the only proof that the X selection
/// serving and requesting both work.
/// </summary>
internal static unsafe class ClipClient
{
    private const string LibX11 = "libX11.so.6";
    private const int SelectionNotify = 29;

    public static int Run(IntPtr dpy, string[] args)
    {
        nint clipboard = XInternAtom(dpy, "CLIPBOARD", 0);
        nint utf8 = XInternAtom(dpy, "UTF8_STRING", 0);
        nint targets = XInternAtom(dpy, "TARGETS", 0);
        nint timestamp = XInternAtom(dpy, "TIMESTAMP", 0);
        ulong root = XRootWindow(dpy, XDefaultScreen(dpy));
        ulong win = XCreateSimpleWindow(dpy, root, 0, 0, 1, 1, 0, 0, 0);

        string mode = args.Length > 1 ? args[1] : "get";
        ulong owner = XGetSelectionOwner(dpy, clipboard);
        Console.WriteLine($"CLIPBOARD owner = 0x{owner:x}");
        if (owner == 0) { Console.WriteLine("(no owner)"); return 1; }

        if (mode == "set")
        {
            byte[] payload = Encoding.UTF8.GetBytes(args.Length > 2 ? args[2] : "xtest-clip");
            _owned = payload;
            XSetSelectionOwner(dpy, clipboard, win, 0);
            XSync(dpy, 0);
            Console.WriteLine($"claimed; serving {payload.Length} bytes for {(args.Length > 3 ? int.Parse(args[3]) : 8)}s");
            long deadline = Environment.TickCount64 + (args.Length > 3 ? int.Parse(args[3]) : 8) * 1000;
            while (Environment.TickCount64 < deadline)
            {
                if (XPending(dpy) <= 0) { Thread.Sleep(20); continue; }
                byte* ev = (byte*)Marshal.AllocHGlobal(192);
                XNextEvent(dpy, (nint)ev);
                Serve(dpy, ev, clipboard, utf8);
                Marshal.FreeHGlobal((nint)ev);
            }
            return 0;
        }

        nint ask = targets;
        if (mode == "text" || mode == "get") ask = utf8;
        if (mode == "stamp") ask = timestamp;
        XConvertSelection(dpy, clipboard, ask, clipboard, win, 0);
        XSync(dpy, 0);

        long deadlineMs = Environment.TickCount64 + 2000;
        while (Environment.TickCount64 < deadlineMs)
        {
            if (XPending(dpy) <= 0) { Thread.Sleep(20); continue; }
            byte* ev = (byte*)Marshal.AllocHGlobal(192);
            XNextEvent(dpy, (nint)ev);
            if (*(int*)ev == SelectionNotify && *(ulong*)(ev + 32) == win)
            {
                nint property = *(nint*)(ev + 56);
                int rc = XGetWindowProperty(dpy, win, clipboard, 0, 0x7FFFFFFF, 1, 0,
                    out nint actualType, out int format, out nint nitems, out _, out nint data);
                Console.WriteLine($"notify property=0x{property:x} type=0x{actualType:x} format={format} nitems={nitems} rc={rc}");
                if (data != 0)
                {
                    int bytes = (int)(nitems * (format / 8));
                    if (actualType == timestamp && bytes >= 4)
                        Console.WriteLine($"TIMESTAMP = {*(uint*)data}");
                    else if (actualType == targets)
                        Console.WriteLine("TARGETS = " + string.Join(", ", AtomNames(dpy, data, bytes / 8)));
                    else
                        Console.WriteLine("text = " + Encoding.UTF8.GetString(new ReadOnlySpan<byte>((void*)data, bytes)));
                    XFree(data);
                }
                Marshal.FreeHGlobal((nint)ev);
                return 0;
            }
            Marshal.FreeHGlobal((nint)ev);
        }
        Console.WriteLine("no SelectionNotify within 2s — the owner is not answering");
        return 1;
    }

    private static List<string> AtomNames(IntPtr dpy, nint data, int count)
    {
        var names = new List<string>();
        for (int i = 0; i < count; i++)
        {
            nint atom = *(nint*)((byte*)data + i * 8);
            IntPtr name = XGetAtomName(dpy, atom);
            names.Add(name == IntPtr.Zero ? atom.ToString("x") : Marshal.PtrToStringAnsi(name) ?? atom.ToString("x"));
            if (name != IntPtr.Zero) XFree(name);
        }
        return names;
    }

    private static byte[]? _owned;

    private static void Serve(IntPtr dpy, byte* ev, nint clipboard, nint utf8)
    {
        int type = *(int*)ev;
        if (type != 30) return;   // SelectionRequest
        ulong requestor = *(ulong*)(ev + 40);
        nint target = *(nint*)(ev + 56);
        nint property = *(nint*)(ev + 64);
        Console.WriteLine($"serving request target=0x{target:x} property=0x{property:x}");
        byte[] payload = _owned ?? Array.Empty<byte>();
        if (property != 0 && (target == utf8 || target == 0))
        {
            fixed (byte* b = payload)
                XChangeProperty(dpy, requestor, property, utf8, 8, 0, b, payload.Length);
        }
        Span<byte> note = stackalloc byte[192];
        fixed (byte* n = note)
        {
            *(int*)(n + 0) = SelectionNotify;
            *(int*)(n + 16) = 1;
            *(IntPtr*)(n + 24) = dpy;
            *(ulong*)(n + 32) = requestor;
            *(nint*)(n + 40) = clipboard;
            *(nint*)(n + 48) = target;
            *(nint*)(n + 56) = property != 0 && payload.Length > 0 ? property : 0;
            XSendEvent(dpy, requestor, 0, 0, (nint)n);
        }
        XFlush(dpy);
    }

    [DllImport(LibX11)] static extern nint XInternAtom(IntPtr d, [MarshalAs(UnmanagedType.LPStr)] string name, int onlyIf);
    [DllImport(LibX11)] static extern ulong XRootWindow(IntPtr d, int screen);
    [DllImport(LibX11)] static extern int XDefaultScreen(IntPtr d);
    [DllImport(LibX11)] static extern ulong XCreateSimpleWindow(IntPtr d, ulong parent, int x, int y, uint w, uint h, uint bw, ulong border, ulong bg);
    [DllImport(LibX11)] static extern ulong XGetSelectionOwner(IntPtr d, nint selection);
    [DllImport(LibX11)] static extern int XSetSelectionOwner(IntPtr d, nint selection, ulong window, ulong time);
    [DllImport(LibX11)] static extern int XConvertSelection(IntPtr d, nint selection, nint target, nint property, ulong requestor, ulong time);
    [DllImport(LibX11)] static extern int XGetWindowProperty(IntPtr d, ulong w, nint property, nint offset, nint length,
        int del, nint reqType, out nint actualType, out int format, out nint nitems, out nint bytesAfter, out nint data);
    [DllImport(LibX11)] static extern int XChangeProperty(IntPtr d, ulong w, nint property, nint type, int format, int mode, byte* data, int nelements);
    [DllImport(LibX11)] static extern int XSendEvent(IntPtr d, ulong w, int propagate, long mask, nint ev);
    [DllImport(LibX11)] static extern IntPtr XGetAtomName(IntPtr d, nint atom);
    [DllImport(LibX11)] static extern int XPending(IntPtr d);
    [DllImport(LibX11)] static extern int XNextEvent(IntPtr d, nint ev);
    [DllImport(LibX11)] static extern int XFlush(IntPtr d);
    [DllImport(LibX11)] static extern int XSync(IntPtr d, int discard);
    [DllImport(LibX11)] static extern int XFree(IntPtr data);
}
