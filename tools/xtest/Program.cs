using XtestProbe;
using System.Runtime.InteropServices;
using System.Text;

// XTEST key/pointer injector used to drive the real Acrux window while checking the
// Linux input path. Not part of the solution; run with
//   dotnet run --project tools/xtest -- <command> [...]
if (args.Length == 0)
{
    Console.Error.WriteLine("usage: xtest <win|focus <id>|key <combo>|type <text>|click <x> <y> [btn]|move <x> <y>>");
    return 2;
}

IntPtr dpy = X11.XOpenDisplay(IntPtr.Zero);
if (dpy == IntPtr.Zero)
{
    Console.Error.WriteLine("cannot open display");
    return 1;
}

string command = args[0];
switch (command)
{
    case "xim":
        return XimProbe.Run(dpy, args.Length > 1 ? args[1] : "");

    case "ximlive":
        return XimLiveProbe.Run(dpy, args.Length > 1 ? args[1] : "");

    case "clip":
        return ClipClient.Run(dpy, args);

    case "bind":
    {
        // Point a spare keycode at a keysym no keyboard has, so an application can be
        // handed a non-ASCII character the way an input method hands over a commit.
        uint code = uint.Parse(args[1]);
        nint sym = (nint)Convert.ToUInt64(args[2], 16);
        unsafe { X11.XChangeKeyboardMapping(dpy, (int)code, 1, &sym, 1); }
        X11.XSync(dpy, 0);
        Console.WriteLine($"keycode {code} -> keysym 0x{sym:x}");
        break;
    }

    case "code":
    {
        uint code = uint.Parse(args[1]);
        X11.XTestFakeKeyEvent(dpy, code, 1, IntPtr.Zero);
        X11.XTestFakeKeyEvent(dpy, code, 0, IntPtr.Zero);
        X11.XFlush(dpy);
        break;
    }

    case "win":
        Console.WriteLine(X11.ActiveWindow(dpy).ToString("x"));
        break;

    case "focus":
    {
        ulong id = Convert.ToUInt64(args[1], 16);
        X11.XRaiseWindow(dpy, id);
        X11.XSetInputFocus(dpy, id, 1 /* RevertToParent */, IntPtr.Zero);
        X11.XSync(dpy, 0);
        break;
    }

    case "key":
        PressCombo(dpy, args[1]);
        break;

    case "type":
        foreach (char ch in args[1])
        {
            (nint keysym, bool shift) = USLayout.KeyFor(ch);
            Tap(dpy, keysym, shift);
        }
        break;

    case "drag":
    {
        // Press at one point, move through (steps) points, release — the shape of a text
        // selection or a scrollbar drag. The end point may be outside the window, which is
        // what the pointer grab is for.
        int x1 = int.Parse(args[1]), y1 = int.Parse(args[2]);
        int x2 = int.Parse(args[3]), y2 = int.Parse(args[4]);
        int steps = args.Length > 5 ? int.Parse(args[5]) : 8;
        X11.XTestFakeMotionEvent(dpy, -1, x1, y1, IntPtr.Zero);
        X11.XFlush(dpy);
        X11.XTestFakeButtonEvent(dpy, 1, 1, IntPtr.Zero);
        X11.XFlush(dpy);
        for (int i = 1; i <= steps; i++)
        {
            X11.XTestFakeMotionEvent(dpy, -1, x1 + (x2 - x1) * i / steps, y1 + (y2 - y1) * i / steps, IntPtr.Zero);
            X11.XFlush(dpy);
            Thread.Sleep(30);
        }
        X11.XTestFakeButtonEvent(dpy, 1, 0, IntPtr.Zero);
        X11.XFlush(dpy);
        break;
    }

    case "move":
        X11.XTestFakeMotionEvent(dpy, -1, int.Parse(args[1]), int.Parse(args[2]), IntPtr.Zero);
        X11.XFlush(dpy);
        break;

    case "click":
    {
        uint button = args.Length > 3 ? uint.Parse(args[3]) : 1;
        X11.XTestFakeMotionEvent(dpy, -1, int.Parse(args[1]), int.Parse(args[2]), IntPtr.Zero);
        X11.XTestFakeButtonEvent(dpy, button, 1, IntPtr.Zero);
        X11.XTestFakeButtonEvent(dpy, button, 0, IntPtr.Zero);
        X11.XFlush(dpy);
        break;
    }

    default:
        Console.Error.WriteLine($"unknown command {command}");
        return 2;
}
return 0;

static nint KeysymForChar(char ch)
{
    // Latin-1 characters ARE their own keysyms; above that it's the Unicode plane.
    if (ch < 0x100) return ch;
    return 0x01000000 + ch;
}


static void Tap(IntPtr dpy, nint keysym, bool withShift)
{
    uint keycode = X11.XKeysymToKeycode(dpy, keysym);
    if (keycode == 0)
    {
        Console.Error.WriteLine($"no keycode for keysym 0x{keysym:x}");
        return;
    }
    if (withShift) Mod(dpy, 0xFFE1, true);
    X11.XTestFakeKeyEvent(dpy, keycode, 1, IntPtr.Zero);
    X11.XTestFakeKeyEvent(dpy, keycode, 0, IntPtr.Zero);
    if (withShift) Mod(dpy, 0xFFE1, false);
    X11.XFlush(dpy);
}

static void Mod(IntPtr dpy, nint keysym, bool down)
{
    uint keycode = X11.XKeysymToKeycode(dpy, keysym);
    X11.XTestFakeKeyEvent(dpy, keycode, down ? 1 : 0, IntPtr.Zero);
}

static void PressCombo(IntPtr dpy, string combo)
{
    bool ctrl = false, shift = false, alt = false;
    string key = combo;
    foreach (var part in combo.Split('+'))
    {
        switch (part.ToLowerInvariant())
        {
            case "ctrl": ctrl = true; continue;
            case "shift": shift = true; continue;
            case "alt": alt = true; continue;
            default: key = part; break;
        }
    }

    nint keysym = KnownKeysym(key) ?? X11.XStringToKeysym(key);
    if (keysym == 0) keysym = key.Length == 1 ? KeysymForChar(key[0]) : 0;
    if (keysym == 0)
    {
        Console.Error.WriteLine($"unknown keysym for {key}");
        return;
    }

    if (ctrl) Mod(dpy, 0xFFE3, true);
    if (alt) Mod(dpy, 0xFFE9, true);
    Tap(dpy, keysym, shift);
    if (alt) Mod(dpy, 0xFFE9, false);
    if (ctrl) Mod(dpy, 0xFFE3, false);
    X11.XFlush(dpy);
}

static nint? KnownKeysym(string name) => name.ToLowerInvariant() switch
{
    "return" or "enter" => 0xFF0D,
    "esc" or "escape" => 0xFF1B,
    "backspace" => 0xFF08,
    "tab" => 0xFF09,
    "space" => 0x0020,
    "left" => 0xFF51,
    "up" => 0xFF52,
    "right" => 0xFF53,
    "down" => 0xFF54,
    "home" => 0xFF50,
    "end" => 0xFF57,
    "prior" or "pageup" => 0xFF55,
    "next" or "pagedown" => 0xFF56,
    "delete" => 0xFFFF,
    "insert" => 0xFF63,
    "f5" => 0xFFBE,
    "f12" => 0xFFC7,
    _ => null,
};

internal static class USLayout
{
    /// <summary>
    /// The unshifted keysym plus the shift flag that produce this character on a US
    /// layout — XTEST injects keycodes, so a shifted symbol has to travel as its
    /// unshifted key with Shift held.
    /// </summary>
    public static (nint keysym, bool shift) KeyFor(char ch)
    {
        if (ch >= 'A' && ch <= 'Z') return (ch, true);
        int unshifted = ch switch
        {
            '!' => '1', '@' => '2', '#' => '3', '$' => '4', '%' => '5', '^' => '6',
            '&' => '7', '*' => '8', '(' => '9', ')' => '0', '_' => '-', '+' => '=',
            '{' => '[', '}' => ']', ':' => ';', '"' => '\'', '<' => ',', '>' => '.',
            '?' => '/', '~' => '`', '|' => '\\',
            _ => ch,
        };
        return (unshifted == ch ? ch : unshifted, unshifted != ch);
    }
}

internal static unsafe class X11
{
    private const string LibX11 = "libX11.so.6";
    private const string LibXtst = "libXtst.so.6";

    [DllImport(LibX11)] public static extern IntPtr XOpenDisplay(IntPtr name);
    [DllImport(LibX11)] public static extern int XCloseDisplay(IntPtr d);
    [DllImport(LibX11)] public static extern int XFlush(IntPtr d);
    [DllImport(LibX11)] public static extern int XSetInputFocus(IntPtr d, ulong w, int revert, IntPtr time);
    [DllImport(LibX11)] public static extern int XRaiseWindow(IntPtr d, ulong w);
    [DllImport(LibX11)] public static extern nint XStringToKeysym(string name);
    [DllImport(LibX11)] public static extern uint XKeysymToKeycode(IntPtr d, nint keysym);
    [DllImport(LibX11)] public static extern IntPtr XInternAtom(IntPtr d, [MarshalAs(UnmanagedType.LPStr)] string name, int onlyIfExists);
    [DllImport(LibX11)] public static extern ulong XRootWindow(IntPtr d, int screen);
    [DllImport(LibX11)] public static extern int XDefaultScreen(IntPtr d);
    [DllImport(LibX11)] public static extern int XGetWindowProperty(IntPtr d, ulong w, nint property,
        nint offset, nint length, int a_delete, nint reqType, out nint actualType, out int format,
        out nint nitems, out nint bytesAfter, out nint data);
    [DllImport(LibX11)] public static extern int XFree(IntPtr data);
    [DllImport(LibX11)] public static extern int XChangeKeyboardMapping(IntPtr d, int firstKeyCode, int keySymsPerCode, nint* keysyms, int count);
    [DllImport(LibX11)] public static extern int XSync(IntPtr d, int discard);

    [DllImport(LibXtst)] public static extern int XTestFakeKeyEvent(IntPtr d, uint keycode, int isDown, IntPtr delay);
    [DllImport(LibXtst)] public static extern int XTestFakeButtonEvent(IntPtr d, uint button, int isDown, IntPtr delay);
    [DllImport(LibXtst)] public static extern int XTestFakeMotionEvent(IntPtr d, int screen, int x, int y, IntPtr delay);

    public static unsafe ulong ActiveWindow(IntPtr dpy)
    {
        nint atom = XInternAtom(dpy, "_NET_ACTIVE_WINDOW", 0);
        ulong root = XRootWindow(dpy, XDefaultScreen(dpy));
        if (XGetWindowProperty(dpy, root, atom, 0, 1, 0, 0, out _, out _, out _, out _, out nint data) != 0 || data == 0)
            return 0;
        ulong id = *(ulong*)data;
        XFree(data);
        return id;
    }
}
