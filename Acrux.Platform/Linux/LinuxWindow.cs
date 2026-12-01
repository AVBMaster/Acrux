using System.Runtime.InteropServices;
using System.Text;
using Acrux.Core;

namespace Acrux.Platform.Linux;

/// <summary>
/// Linux window implementation backed by X11 (Xlib).
///
/// Design notes:
/// - XEvent is a fixed 192-byte union. Rather than declaring a struct that
///   interleaves every member (which marshals wrong), events are received into
///   a raw 192-byte buffer and typed fields are read through unsafe pointer
///   casts to the real Xlib event structs (XKeyEvent, XButtonEvent, ...).
/// - Frames are composed into an off-screen Pixmap (double buffering) before
///   being copied to the window, so Expose/resize repaints never show black.
/// - Interactive resize tracking mirrors the Windows WM_ENTERSIZEMOVE flow: a
///   root-window pointer grab followed by ConfigureNotify events marks the
///   drag via <see cref="IsInSizeMove"/>, and every ConfigureNotify pumps a
///   live frame so the page reflows while the drag is in flight.
/// - Text input goes through XIM (XFilterEvent + Xutf8LookupString); key codes are
///   mapped from keysyms to the VK-style <see cref="Key"/> enum used app-wide. The
///   dispatch mirrors the Windows build one-for-one: a non-textual keysym is a
///   WM_KEYDOWN (virtual key, no character), produced text is a WM_CHAR, and Ctrl+key
///   synthesises the control character WM_CHAR would have carried.
/// </summary>
public sealed unsafe class LinuxWindow : IWindow, IGpuWindow
{
    // ----- X11 event type codes -----
    private const int KeyPress = 2;
    private const int KeyRelease = 3;
    private const int ButtonPress = 4;
    private const int ButtonRelease = 5;
    private const int MotionNotify = 6;
    private const int FocusIn = 9;
    private const int FocusOut = 10;
    private const int Expose = 12;
    private const int DestroyNotify = 17;
    private const int ConfigureNotify = 22;
    private const int SelectionNotify = 29;
    private const int SelectionRequest = 30;
    private const int SelectionClear = 31;
    private const int ClientMessage = 33;

    // ----- Logical modifier bits (X11 X.h) -----
    private const uint ShiftMask = 1u << 0;
    private const uint ControlMask = 1u << 2;   // not 1<<4 — that one is Mod2 (Num Lock)
    private const uint Mod1Mask = 1u << 3;      // Alt
    private const uint TrackedModifiers = ShiftMask | Mod1Mask | ControlMask;

    // ----- Event masks (real Xlib values — event N selects bit N-2) -----
    private const long KeyPressMask = 1L << 0;
    private const long KeyReleaseMask = 1L << 1;
    private const long ButtonPressMask = 1L << 2;
    private const long ButtonReleaseMask = 1L << 3;
    private const long PointerMotionMask = 1L << 6;
    private const long ExposureMask = 1L << 15;
    private const long StructureNotifyMask = 1L << 17;
    private const long FocusChangeMask = 1L << 21;

    private const long EventMaskAll = KeyPressMask | KeyReleaseMask | ButtonPressMask | ButtonReleaseMask
        | PointerMotionMask | StructureNotifyMask | FocusChangeMask | ExposureMask;

    private const int ZPixmap = 2;
    private const int NotifyNormal = 0;
    private const int EventBufferSize = 192;

    private IntPtr _display;
    private ulong _window;
    private ulong _root;
    private IntPtr _im;   // XIM handle
    private IntPtr _ic;   // XIC input context
    private ulong _gc;
    private ulong _backPixmap;
    private IntPtr _ximage;
    private byte* _framebuffer;
    private int _fbW, _fbH;

    private nint _deleteWindowAtom;
    private nint _protocolsAtom;

    private LinuxClipboard? _clipboard;

    private bool _disposed;
    private bool _isRunning;
    private Action<double>? _onFrame;
    private DateTime _lastFrameTime;
    private int _width;
    private int _height;
    private readonly string _title;

    // Size-move heuristic: the WM grabs the pointer for title-bar / border
    // drags, which shows up as ButtonPress on the root window. A
    // ConfigureNotify arriving while that button is held is an interactive
    // resize/move tick.
    private bool _rootButtonHeld;
    private bool _inSizeMove;
    private int _lastConfigX = int.MinValue, _lastConfigY = int.MinValue;

    // Pointer grab held for the duration of a left-button drag, so motion keeps
    // arriving while the pointer travels outside the window (text selection,
    // scrollbar thumbs, the DevTools splitter).
    private bool _dragGrabbed;
    private int _rootOffsetX = int.MinValue, _rootOffsetY;

    // Logical state of Shift/Alt/Ctrl as last read from an event's state mask.
    private uint _heldModifiers;

    // Device pixels per logical unit; the IME spot is given in device pixels.
    private float _dpiScale = 1.0f;

    private IImeSupport? _imeTarget;
    private bool _keyboardFocused;
    private bool _imeContextFocused;

    // XNSpotLocation wants a pointer Xlib may keep, so the XPoint lives in native
    // memory rather than on the managed heap.
    private IntPtr _spotBuffer;
    private const int ImeTextBufferBytes = 4096;

    private float _targetFrameTimeMs = 16.0f;

    public Action<char>? OnChar { get; set; }
    public Action<char>? OnImeChar { get; set; }
    public Func<char, Key, bool>? OnKeyDownWithChar { get; set; }
    public Action<Key>? OnKeyDown { get; set; }
    public Action<Key>? OnKeyUp { get; set; }
    public Action<float, float>? OnMouseMove { get; set; }
    public Action<float, float, bool>? OnMouseClick { get; set; }
    public Action<double, double>? OnMouseWheel { get; set; }
    public Action<float>? OnDpiChanged { get; set; }
    public Action? OnSetFocus { get; set; }
    public Action? OnKillFocus { get; set; }

    public int Width => _width;
    public int Height => _height;
    public IntPtr? GetNativeHandle() => _window != 0 ? new IntPtr(unchecked((long)_window)) : null;
    public bool IsLinux => true;
    public bool IsWindows => false;
    public IntPtr DisplayHandle => _display;
    public IntPtr WindowHandle => GetNativeHandle() ?? IntPtr.Zero;
    public bool IsInSizeMove => _inSizeMove;
    public IImeHandler? ImeHandler => null;

    public float TargetFrameTimeMs
    {
        get => _targetFrameTimeMs;
        set => _targetFrameTimeMs = Math.Clamp(value, 1f, 100f);
    }

    public LinuxWindow(int width, int height, string title)
    {
        _width = Math.Max(1, width);
        _height = Math.Max(1, height);
        _title = title;
        Initialize();
    }

    public (int width, int height) GetClientSize() => (_width, _height);

    public void SetImeTarget(IImeSupport? target)
    {
        bool changed = !ReferenceEquals(_imeTarget, target);
        _imeTarget = target;
        UpdateImeFocus();
        // Mirrors WindowsWindow: a newly editable target moves the candidate window
        // to the caret it reports before the next keystroke arrives.
        if (changed && _imeTarget != null)
            UpdateImeCompositionWindow();
    }

    /// <summary>
    /// Activates the input method only while an editable target holds focus. An
    /// unfocused input context tells the IM server to drop its composition, which is
    /// the X11 counterpart of the IME-context detach Windows does for password fields.
    /// </summary>
    private void UpdateImeFocus()
    {
        if (_ic == IntPtr.Zero) return;
        bool shouldFocus = _keyboardFocused && _imeTarget != null;
        if (shouldFocus == _imeContextFocused) return;
        _imeContextFocused = shouldFocus;
        if (shouldFocus) XSetICFocus(_ic);
        else XUnsetICFocus(_ic);
    }

    public void UpdateImeCompositionWindow()
    {
        if (_ic == IntPtr.Zero || _imeTarget == null || _spotBuffer == IntPtr.Zero)
            return;

        var caret = _imeTarget.GetImeCaretPosition();
        int x = (int)Math.Round(caret.X * _dpiScale);
        int y = (int)Math.Round(caret.Y * _dpiScale);
        if (x < short.MinValue || x > short.MaxValue || y < short.MinValue || y > short.MaxValue)
            return;

        SetPreeditSpot(x, y);
    }

    // ------------------------------------------------------------------
    // Initialization / teardown
    // ------------------------------------------------------------------
    private void Initialize()
    {
        _display = XOpenDisplay(IntPtr.Zero);
        if (_display == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                "Cannot open X display. Ensure an X11 server (or XWayland) is available and DISPLAY is set.");
        }

        // Never let a benign BadAccess (e.g. root event selection) abort the process.
        XSetErrorHandler((nint)(IntPtr)(delegate* unmanaged<IntPtr, IntPtr, int>)&StaticErrorHandler);

        int screen = XDefaultScreen(_display);
        _root = XRootWindow(_display, screen);

        _dpiScale = PlatformFactory.LinuxDpiScaleFromResourceDb(_display);

        // With detectable auto-repeat the server stops sending the synthetic
        // KeyRelease that precedes every repeated KeyPress, so holding a key down
        // produces presses only — the same shape as Windows' WM_KEYDOWN stream.
        XkbSetDetectableAutoRepeat(_display, 1, IntPtr.Zero);

        _window = XCreateSimpleWindow(_display, _root, 0, 0, (uint)_width, (uint)_height, 0,
            XBlackPixel(_display, screen), XBlackPixel(_display, screen));

        XSelectInput(_display, _window, EventMaskAll);
        // Observing root button presses lets us infer the WM's interactive
        // grab (title-bar / border drag) without XFixes or _NET_WM state.
        XSelectInput(_display, _root, ButtonPressMask | ButtonReleaseMask);

        _protocolsAtom = XInternAtom(_display, "WM_PROTOCOLS", 0);
        _deleteWindowAtom = XInternAtom(_display, "WM_DELETE_WINDOW", 0);
        nint* protocols = stackalloc nint[1] { _deleteWindowAtom };
        XSetWMProtocols(_display, _window, protocols, 1);

        SetStandardProperties();
        OpenInputMethod();

        int screenW = XDisplayWidth(_display, screen);
        int screenH = XDisplayHeight(_display, screen);
        XMoveWindow(_display, _window, Math.Max(0, (screenW - _width) / 2), Math.Max(0, (screenH - _height) / 2));

        XMapWindow(_display, _window);
        XSetInputFocus(_display, _window, 0 /* RevertToParent */, IntPtr.Zero /* CurrentTime */);
        _keyboardFocused = true;
        UpdateImeFocus();
        XFlush(_display);

        _clipboard = new LinuxClipboard(_display, _window, PumpUntilClipboardReadSettles);
        LinuxClipboard.AttachForProcess(_clipboard);
        UpdateRootOffset();
        EnsureFramebuffers();
    }

    /// <summary>
    /// Keeps the queue turning while a clipboard read waits for the other application's
    /// reply. Only the selection event ends it; the caller caps the total wait.
    /// </summary>
    private void PumpUntilClipboardReadSettles()
    {
        if (_clipboard == null || _display == IntPtr.Zero) return;
        long deadline = Environment.TickCount64 + 200;
        while (!_clipboard.ReadCompleted)
        {
            int remaining = (int)(deadline - Environment.TickCount64);
            if (remaining <= 0) break;
            if (XPending(_display) > 0) PumpOneEvent();
            else WaitForEvents(remaining);
        }
    }

    private void SetStandardProperties()
    {
        XSizeHints* hints = stackalloc XSizeHints[1];
        hints->flags = PMinSize | PMaxSize | PResizeInc;
        hints->min_width = 1;
        hints->min_height = 1;
        hints->max_width = 1 << 20;
        hints->max_height = 1 << 20;
        hints->width_inc = 1;
        hints->height_inc = 1;

        nint resName = Marshal.StringToHGlobalAnsi("acrux");
        nint resClass = Marshal.StringToHGlobalAnsi("Acrux");
        try
        {
            XClassHint classHint = new XClassHint { res_name = resName, res_class = resClass };
            XSetWMProperties(_display, _window, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, hints, &classHint, IntPtr.Zero);
        }
        finally
        {
            Marshal.FreeHGlobal(resName);
            Marshal.FreeHGlobal(resClass);
        }

        XStoreName(_display, _window, _title);
    }

    private void OpenInputMethod()
    {
        // Xlib resolves the input method against the C library locale and the
        // XMODIFIERS environment variable ("@im=fcitx", "@im=ibus"). Without these two
        // calls XOpenIM hands back the built-in compose-key handler, which knows
        // nothing about pinyin — the app then silently receives no composition at all.
        setlocale(LC_CTYPE, EmptyNativeString);
        XSetLocaleModifiers(EmptyNativeString);

        _im = XOpenIM(_display, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_im == IntPtr.Zero)
        {
            ReportInputMethod();
            return;
        }

        // XCreateIC is variadic over (key, value) string/atom pairs terminated by
        // NULL. The keys are plain resource strings (XNInputStyle == "inputStyle"),
        // NOT X atoms — passing an interned atom as the key makes Xlib strcmp a
        // small integer pointer and segfaults.
        //
        // The style must be one the input method actually offers: XIMPreeditNothing is
        // 0x0008 and XIMStatusNothing 0x0400 (XIM.h), and asking for anything else makes
        // XCreateIC return NULL with no reason given — which is how the app ended up with
        // no input context, and therefore no composition, for years. Preedit/Status
        // "Nothing" is the mode where the IM draws its own preedit and candidate window
        // and hands the client only the committed text through Xutf8LookupString.
        const nint XIMPreeditNothing = 0x0008;
        const nint XIMStatusNothing = 0x0400;

        if (_spotBuffer == IntPtr.Zero)
            _spotBuffer = Marshal.AllocHGlobal(4);   // XPoint = two shorts
        *(short*)_spotBuffer = 0;
        *((short*)_spotBuffer + 1) = 0;

        nint kStyle = Marshal.StringToHGlobalAnsi("inputStyle");
        nint kClient = Marshal.StringToHGlobalAnsi("clientWindow");
        nint kFocus = Marshal.StringToHGlobalAnsi("focusWindow");
        try
        {
            _ic = XCreateIC(_im,
                kStyle, XIMPreeditNothing | XIMStatusNothing,
                kClient, (nint)_window,
                kFocus, (nint)_window,
                IntPtr.Zero);
        }
        finally
        {
            Marshal.FreeHGlobal(kStyle);
            Marshal.FreeHGlobal(kClient);
            Marshal.FreeHGlobal(kFocus);
        }
        ReportInputMethod();
        if (_ic != IntPtr.Zero)
            SetPreeditSpot(0, 0);
    }

    /// <summary>
    /// One line about the input method, because every failure here is silent: an
    /// uncooperative XMODIFIERS or a rejected input style costs the app its composition
    /// and nothing else changes.
    /// </summary>
    private void ReportInputMethod()
    {
        string state = _ic != IntPtr.Zero ? "input context ready"
            : _im != IntPtr.Zero ? "input method open, no input context"
            : "no input method";
        Console.WriteLine($"[LinuxWindow] XIM: {Environment.GetEnvironmentVariable("XMODIFIERS") ?? "XMODIFIERS unset"} ({Marshal.PtrToStringAnsi(setlocale(LC_CTYPE, EmptyNativeString))}) -> {state}");
    }

    // Resource names Xlib compares by pointer-to-string; one allocation for the process.
    private static readonly IntPtr KSpotLocation = Marshal.StringToHGlobalAnsi("spotLocation");
    private static readonly IntPtr KPreeditAttributes = Marshal.StringToHGlobalAnsi("preeditAttributes");

    /// <summary>
    /// Move the spot the input method anchors its candidate window to. XNSpotLocation is a
    /// PREEDIT attribute, so it travels inside an XVaNestedList — handing it to XCreateIC or
    /// XSetICValues directly names an unknown IC attribute, and Xlib then answers NULL for
    /// the whole call, which silently costs the app its input context.
    /// </summary>
    private void SetPreeditSpot(int x, int y)
    {
        // XPoint is two shorts: { x, y }. The buffer outlives the call because Xlib may
        // keep the pointer the attribute was given.
        *(short*)_spotBuffer = (short)x;
        *((short*)_spotBuffer + 1) = (short)y;

        nint list = XVaCreateNestedList(0, KSpotLocation, (nint)_spotBuffer, IntPtr.Zero);
        if (list == 0) return;
        XSetICValues(_ic, KPreeditAttributes, list, IntPtr.Zero);
        XFree(list);
    }

    private void EnsureFramebuffers()
    {
        if (_display == IntPtr.Zero) return;

        if (_gc == 0)
            _gc = XCreateGC(_display, _window, 0, IntPtr.Zero);

        if (_fbW == _width && _fbH == _height && _backPixmap != 0 && _ximage != IntPtr.Zero)
            return;

        ulong oldPixmap = _backPixmap;
        int oldW = _fbW, oldH = _fbH;

        uint depth = (uint)XDefaultDepth(_display, XDefaultScreen(_display));
        _backPixmap = XCreatePixmap(_display, _window, (uint)_width, (uint)_height, depth);

        if (_ximage != IntPtr.Zero)
        {
            // XDestroyImage frees the attached buffer (our framebuffer below),
            // so detach first and free it ourselves.
            XImageDetachData(_ximage);
            XDestroyImage(_ximage);
            _ximage = IntPtr.Zero;
        }
        if (_framebuffer != null)
        {
            Marshal.FreeHGlobal((nint)_framebuffer);
            _framebuffer = null;
        }

        _framebuffer = (byte*)Marshal.AllocHGlobal((nint)_width * _height * 4);
        // White, not black: the Expose/RedrawWindow that follows a resize copies
        // this buffer before the first Render lands, and a zero-filled one flashed
        // a black frame over the page.
        NativeMemory.Fill(_framebuffer, (nuint)(_width * _height * 4), 0xFF);
        _fbW = _width;
        _fbH = _height;

        // 24 bpp over a 32bpp-padded ZPixmap is XRGB8888, which on
        // little-endian machines is byte-identical to Skia's BGRA8888.
        // Hand Xlib the real buffer pointer (not NULL) so XCreateImage owns a
        // valid backing store; we detach before XDestroyImage and free it here.
        IntPtr visual = XDefaultVisual(_display, XDefaultScreen(_display));
        _ximage = XCreateImage(_display, visual, 24, ZPixmap,
            0, (IntPtr)_framebuffer, (uint)_width, (uint)_height, 32 /*bitmap_pad*/, _width * 4 /*bytes_per_line*/);
        if (_ximage == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"XCreateImage failed (visual=0x{visual.ToInt64():X}, depth=24, {_width}x{_height}).");
        }

        if (oldPixmap != 0)
        {
            // Preserve visible pixels across the resize so newly exposed strips
            // briefly show the previous frame instead of black.
            int copyW = Math.Min(oldW, _width);
            int copyH = Math.Min(oldH, _height);
            if (copyW > 0 && copyH > 0)
                XCopyArea(_display, oldPixmap, _backPixmap, _gc, 0, 0, (uint)copyW, (uint)copyH, 0, 0);
            XFreePixmap(_display, oldPixmap);
        }
    }

    // Measured against /usr/include/X11/Xlib.h on x86-64 LP64:
    //   XImage:  int width@0, height@4, xoffset@8, format@12, char *data@16
    //   XClientMessageEvent: window@32, message_type@40, format@48, data@56
    //   XKeyEvent: window@32, x@64, y@68, state@80, keycode@84
    //   XConfigureEvent: window@40, x@48, y@52, width@56, height@60
    //   XFocusChangeEvent: mode@40
    //   sizeof(XEvent) == 192
    private const int XImageDataOffset = 16;

    private static void XImageDetachData(IntPtr image) => *(byte**)((byte*)image + XImageDataOffset) = null;

    // ------------------------------------------------------------------
    // Event loop
    // ------------------------------------------------------------------
    public void Run(Action<double> onFrame)
    {
        if (_display == IntPtr.Zero) return;

        _onFrame = onFrame;
        _lastFrameTime = DateTime.Now;
        _isRunning = true;

        while (_isRunning)
        {
            while (_isRunning && XPending(_display) > 0)
                PumpOneEvent();

            if (!_isRunning) break;

            var now = DateTime.Now;
            var dt = (now - _lastFrameTime).TotalSeconds;
            double targetDt = _targetFrameTimeMs / 1000.0;

            if (dt >= targetDt)
            {
                _lastFrameTime = now;
                try
                {
                    onFrame(dt);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[LinuxWindow.Run] _onFrame crashed: {ex.GetType().FullName}: {ex.Message}");
                    Console.WriteLine(ex.StackTrace);
                    try { File.WriteAllText("acrux_frame_crash.log", ex.ToString()); } catch { }
                    throw;
                }
            }
            else
            {
                // Block in the kernel until the next X event or the frame deadline,
                // whichever comes first. Polling XPending in a sleep loop kept two
                // socket polls + a sleep per frame budget even when fully idle.
                var remainingMs = (int)Math.Ceiling((targetDt - dt) * 1000.0);
                WaitForEvents(Math.Max(1, remainingMs));
            }
        }

        Cleanup();
    }

    /// <summary>
    /// Waits on the X socket with poll() instead of busy-checking XPending.
    /// Safe only when XPending reported 0: Xlib's buffers are then empty and
    /// all queued output has been flushed, so new data can only arrive on the fd.
    /// </summary>
    private void WaitForEvents(int timeoutMs)
    {
        if (XPending(_display) > 0) return;
        XFlush(_display);
        var pfd = new PollFd
        {
            Fd = ConnectionNumber(_display),
            Events = PollIn,
            Revents = 0,
        };
        poll(&pfd, 1, timeoutMs);
    }

    private void PumpOneEvent()
    {
        if (_display == IntPtr.Zero || XPending(_display) <= 0) return;

        Span<byte> buffer = stackalloc byte[EventBufferSize];
        fixed (byte* p = buffer)
        {
            XNextEvent(_display, (nint)p);
            DispatchEvent(p);
        }
    }

    private void DispatchEvent(byte* p)
    {
        int type = *(int*)(p + 0);

        // Give the input method first pass at key events (XIM composition).
        bool imClaimed = false;
        if ((type == KeyPress || type == KeyRelease) && _ic != IntPtr.Zero)
        {
            imClaimed = XFilterEvent((nint)p, _window) != 0;
            if (type == KeyRelease)
            {
                // A release the IM claims still has to clear the modifier flags, or a
                // swallowed Ctrl release turns every following character into a shortcut.
                HandleKeyRelease(p);
                return;
            }
            HandleKeyPress(p, imClaimed);
            return;
        }

        switch (type)
        {
            case KeyPress: HandleKeyPress(p, imClaimed: false); break;
            case KeyRelease: HandleKeyRelease(p); break;
            case ButtonPress: HandleButton(p, press: true); break;
            case ButtonRelease: HandleButton(p, press: false); break;
            case MotionNotify:
            {
                var ev = (XMotionEvent*)p;
                (float x, float y) = PointerPosition(ev->window, ev->x, ev->y, ev->x_root, ev->y_root);
                OnMouseMove?.Invoke(x, y);
                break;
            }
            case FocusIn:
                if (((XFocusChangeEvent*)p)->mode == NotifyNormal)
                {
                    _keyboardFocused = true;
                    UpdateImeFocus();
                    OnSetFocus?.Invoke();
                }
                break;
            case FocusOut:
                if (((XFocusChangeEvent*)p)->mode == NotifyNormal)
                {
                    _keyboardFocused = false;
                    UpdateImeFocus();
                    OnKillFocus?.Invoke();
                }
                break;
            case Expose:
                RedrawWindow();
                break;
            case ConfigureNotify: HandleConfigure(p); break;
            case SelectionRequest:
                _clipboard?.HandleSelectionRequest(p);
                break;
            case SelectionClear:
                _clipboard?.HandleSelectionClear(p);
                break;
            case SelectionNotify:
                _clipboard?.HandleSelectionNotify(p);
                break;
            case DestroyNotify:
                if (((XDestroyWindowEvent*)p)->window == _window)
                    _isRunning = false;
                break;
            case ClientMessage: HandleClientMessage(p); break;
        }
    }

    private void HandleClientMessage(byte* p)
    {
        // XClientMessageEvent (LP64): window@32, message_type@40, format@48, data@56
        ulong messageType = *(ulong*)(p + 40);
        if (messageType == (ulong)_protocolsAtom)
        {
            int data0 = *(int*)(p + 56);
            if (data0 == (int)_deleteWindowAtom)
                Close();
        }
    }

    // ------------------------------------------------------------------
    // Keyboard
    // ------------------------------------------------------------------
    private void HandleKeyPress(byte* p, bool imClaimed)
    {
        var ev = (XKeyEvent*)p;
        uint keycode = ev->keycode;
        int raw = RawKeysym(keycode);
        _clipboard?.NoteEventTime((ulong)ev->time);

        // The state mask describes the modifiers as they were BEFORE this key: a
        // modifier's own press has not set its bit yet, its release still shows it.
        uint held = ev->state & TrackedModifiers;
        uint ownBit = ModifierBitForKeysym(raw);
        SyncModifierState(ownBit != 0 ? held | ownBit : held, raw);

        Span<byte> lookup = stackalloc byte[ImeTextBufferBytes];
        int n, keysym;
        fixed (byte* lookupPtr = lookup)
        {
            if (_ic != IntPtr.Zero)
                n = Xutf8LookupString(_ic, (nint)p, lookupPtr, ImeTextBufferBytes, out keysym, out _);
            else
                n = XLookupString((nint)p, lookupPtr, ImeTextBufferBytes, out keysym, out _);
        }
        n = Math.Clamp(n, 0, ImeTextBufferBytes);
        string text = n > 0 ? DecodeText(lookup.Slice(0, n), keysym) : DecodeKeysymText(keysym);

        // A committed composition arrives as one UTF-8 run — pinyin "ni hao" can hand
        // back 你好 in a single event. It belongs on the composition channel, which
        // inserts the whole string at the caret; the per-character typing channel would
        // drop everything but the first character.
        if (text.Length > 0 && (text.Length > 1 || text[0] > 127))
        {
            _imTookKeys++;                 // it did take a key: composition is alive
            CommitImeText(text);
            return;
        }
        NoteClaimedButAnswered(imClaimed, keysym, text.Length);

        Key physical = MapKeysym(raw != 0 ? raw : keysym);
        char controlChar = ControlCharFor(ev->state, keysym);

        // WM_KEYDOWN equivalent: the virtual key of a non-textual key, no character.
        // This is what carries arrows, Home/End, PageUp/Down and the function keys to
        // the URL bar and to page text inputs.
        //
        // An event the input method claims belongs to it: while it composes, the lookup
        // answers NoSymbol. A keysym that survives the claim therefore means the method
        // had nothing to do with this key — and it is also the only way a client whose
        // input method never answers at all (a stale XIM_SERVERS entry, which is what
        // XFilterEvent returning True with no reply looks like) can still be typed in.
        if (!IsTextKeysym(keysym) && physical != Key.Unknown && (!imClaimed || keysym != 0))
        {
            if (OnKeyDownWithChar != null)
            {
                if (OnKeyDownWithChar('\0', physical))
                    return;
                OnKeyDown?.Invoke(physical);
            }
            else
            {
                OnKeyDown?.Invoke(physical);
            }
        }

        // WM_CHAR equivalent: the character the key produced. Xlib already folds Ctrl+letter
        // into the control character WM_CHAR would have carried (Ctrl+C arrives as 0x03), so
        // a control byte from the lookup IS a shortcut; the ones that are not (Enter, Tab,
        // Backspace, Escape) were just reported by the virtual-key pass above.
        char charCode = text.Length > 0 ? text[0] : controlChar;
        if (charCode == '\0') return;
        if (char.IsControl(charCode) && (ev->state & ControlMask) == 0) return;

        if (OnKeyDownWithChar != null)
            OnKeyDownWithChar(charCode, Key.Unknown);
        else
            OnChar?.Invoke(charCode);
    }

    /// <summary>
    /// Routes a committed string to whoever owns the caret: the editable target gets it
    /// whole (out-of-process pages need one commit, not N inserted characters), and with
    /// no target the per-character IME channel stands in, exactly as on Windows.
    /// </summary>
    private void CommitImeText(string text)
    {
        if (_imeTarget != null)
        {
            _imeTarget.OnImeCompositionEnd(text);
            return;
        }
        foreach (char ch in text)
            OnImeChar?.Invoke(ch);
    }

    private int _imClaimedBlindly;
    private int _imTookKeys;
    private bool _imFallbackReported;

    /// <summary>
    /// Say once, out loud, what a silent failure would otherwise hide: an input method that
    /// claims every keystroke and then takes none of them (a stale XIM_SERVERS entry, an IM
    /// whose XIM addon is not really serving this client) is indistinguishable from a working
    /// one from the outside — the app just keeps typing English. The fallback that keeps the
    /// keys usable is also the reason nobody would ever notice it is not composing.
    /// </summary>
    private void NoteClaimedButAnswered(bool imClaimed, int keysym, int textBytes)
    {
        if (_imFallbackReported || !imClaimed) return;
        if (keysym == 0 && textBytes == 0) return;   // the method kept this one, as designed
        if (++_imClaimedBlindly < 8) return;
        if (_imTookKeys > 0) { _imFallbackReported = true; return; }
        _imFallbackReported = true;
        Console.WriteLine("[LinuxWindow] XIM: the input method claimed 8 keystrokes without taking " +
                          "any of them, so keys are delivered without composition. Check XMODIFIERS " +
                          "against the servers registered on the root window (xprop -root XIM_SERVERS).");
    }

    /// <summary>True when a keysym denotes printable text rather than a control key.</summary>
    private static bool IsTextKeysym(int keysym) =>
        (keysym >= 0x20 && keysym <= 0x7E) || (keysym >= 0xA0 && keysym != 0xAD && keysym <= 0xFF)
        || keysym >= 0x01000000;

    /// <summary>
    /// The character WM_CHAR would carry for a Ctrl combo, or '\0' when there is none.
    /// X reports the bare keysym for Ctrl+C ('c'), while Windows reports '\x03' — and the
    /// shell reads its clipboard and selection shortcuts off that control character.
    /// Alt (e.g. AltGr on many layouts) suppresses the translation, as it does on Windows.
    /// </summary>
    private static char ControlCharFor(uint state, int keysym)
    {
        if ((state & ControlMask) == 0 || (state & Mod1Mask) != 0)
            return '\0';
        if (keysym >= 'a' && keysym <= 'z') return (char)(keysym - 'a' + 1);
        if (keysym >= 'A' && keysym <= 'Z') return (char)(keysym - 'A' + 1);
        return keysym switch
        {
            '[' => (char)27,
            '\\' => (char)28,
            ']' => (char)29,
            '^' => (char)30,
            '_' => (char)31,
            _ => '\0',
        };
    }

    private void HandleKeyRelease(byte* p)
    {
        var ev = (XKeyEvent*)p;
        uint keycode = ev->keycode;
        int raw = RawKeysym(keycode);

        uint held = ev->state & TrackedModifiers;
        uint ownBit = ModifierBitForKeysym(raw);
        SyncModifierState(ownBit != 0 ? held & ~ownBit : held, 0);

        Key key = MapKeysym(raw);
        if (key != Key.Unknown)
            OnKeyUp?.Invoke(key);
    }

    /// <summary>Keysym of the physical key ignoring shift state (VK-style semantics).</summary>
    private int RawKeysym(uint keycode)
        => _xkbKeycodeToKeysym != null && keycode != 0 && keycode < 256
            ? _xkbKeycodeToKeysym(_display, keycode, 0, 0)
            : 0;

    private static uint ModifierBitForKeysym(int keysym) => keysym switch
    {
        0xFFE1 or 0xFFE2 => ShiftMask,                       // Shift_L / Shift_R
        0xFFE3 or 0xFFE4 => ControlMask,                     // Control_L / Control_R
        0xFFE9 or 0xFFEA => Mod1Mask,                        // Alt_L / Alt_R
        _ => 0,
    };

    /// <summary>
    /// Reconciles the app's Shift/Alt/Ctrl flags with the server's logical state.
    /// A KeyRelease can be swallowed — XFilterEvent eats the ones an active
    /// composition claims, a WM grab eats all of them — and a Ctrl the app still
    /// believes is held turns every following character into a control character.
    /// The modifier that caused this very event is left to its own dispatch.
    /// </summary>
    private void SyncModifierState(uint heldMask, int causeKeysym)
    {
        uint changed = (_heldModifiers ^ heldMask) & TrackedModifiers;
        _heldModifiers = heldMask;
        if (changed == 0) return;

        changed &= ~ModifierBitForKeysym(causeKeysym);
        if (changed == 0) return;

        if ((changed & ShiftMask) != 0) EmitModifier((heldMask & ShiftMask) != 0, Key.Shift);
        if ((changed & ControlMask) != 0) EmitModifier((heldMask & ControlMask) != 0, Key.Ctrl);
        if ((changed & Mod1Mask) != 0) EmitModifier((heldMask & Mod1Mask) != 0, Key.Alt);
    }

    private void EmitModifier(bool down, Key key)
    {
        if (down) OnKeyDown?.Invoke(key);
        else OnKeyUp?.Invoke(key);
    }

    /// <summary>
    /// Text Xutf8LookupString produced. The buffer is UTF-8 when an input context is
    /// attached and Latin-1 for a bare keysym otherwise; the byte count is the only
    /// reliable signal, so a byte above 0x7F goes through the UTF-8 decoder, which reads
    /// a single Latin-1 byte as the same code point it stands for.
    /// </summary>
    private static string DecodeText(ReadOnlySpan<byte> utf8, int keysym)
    {
        if (utf8.Length == 0)
            return DecodeKeysymText(keysym);
        try
        {
            return Encoding.UTF8.GetString(utf8);
        }
        catch
        {
            return ((char)utf8[0]).ToString();
        }
    }

    private static string DecodeKeysymText(int keysym)
    {
        if (keysym >= 0x01000000 && keysym <= 0x0110FFFF)
            return char.ConvertFromUtf32(keysym & 0x10FFFF);
        if ((keysym >= 0x20 && keysym <= 0x7E) || (keysym >= 0xA0 && keysym <= 0xFF && keysym != 0xAD))
            return ((char)keysym).ToString();
        return string.Empty;
    }

    // ------------------------------------------------------------------
    // Mouse
    // ------------------------------------------------------------------
    private void HandleButton(byte* p, bool press)
    {
        var ev = (XButtonEvent*)p;
        ulong window = ev->window;
        uint button = ev->button;
        _clipboard?.NoteEventTime((ulong)ev->time);

        // Wheel buttons arrive as press+release pairs; only the press is real.
        if (button is >= 4 and <= 7)
        {
            if (press)
            {
                switch (button)
                {
                    case 4: OnMouseWheel?.Invoke(0, 120); break;    // up, matches WHEEL_DELTA scale
                    case 5: OnMouseWheel?.Invoke(0, -120); break;   // down
                    case 6: OnMouseWheel?.Invoke(-120, 0); break;   // left
                    case 7: OnMouseWheel?.Invoke(120, 0); break;    // right
                }
            }
            return;
        }

        // While our own drag grab holds, the server reports events for the root even
        // though they belong to this press — they must not read as a WM grab.
        bool ours = window != _root || _dragGrabbed;

        if (button == 1)
        {
            if (!ours)
            {
                NoteRootButton(press);
                return;
            }

            if (press) BeginDragGrab();
            else EndDragGrab();

            var (x, y) = PointerPosition(window, ev->x, ev->y, ev->x_root, ev->y_root);
            OnMouseClick?.Invoke(x, y, press);
            return;
        }

        // Middle and right buttons have no binding in this shell — the Windows build
        // forwards WM_LBUTTON* alone. Reporting them as left clicks made a right-click
        // follow links and a middle-click redraw the selection.
        if (!ours)
            NoteRootButton(press);
    }

    private void NoteRootButton(bool press)
    {
        // Press on the root means the window manager owns the pointer
        // (title-bar / border drag). Combine with ConfigureNotify to infer
        // an interactive size/move drag.
        _rootButtonHeld = press;
        if (!press && _inSizeMove)
        {
            _inSizeMove = false;
            // Drag settled: render one more frame so the renderer returns to
            // the tile path and warms the cache at the final size.
            PumpFrameAfterResize();
        }
    }

    private void BeginDragGrab()
    {
        if (_dragGrabbed) return;
        const int GrabModeAsync = 1;
        const uint DragEventMask = (uint)(PointerMotionMask | ButtonPressMask | ButtonReleaseMask);
        _dragGrabbed = XGrabPointer(_display, _window, 1 /* owner_events */, DragEventMask,
            GrabModeAsync, GrabModeAsync, 0 /* no confine */, 0 /* keep the WM cursor */,
            IntPtr.Zero /* CurrentTime */) == 0;
    }

    private void EndDragGrab()
    {
        if (!_dragGrabbed) return;
        _dragGrabbed = false;
        XUngrabPointer(_display, IntPtr.Zero);
    }

    /// <summary>
    /// Pointer coordinates in this window's space. A grab reports events for windows the
    /// pointer has left with respect to the root, so without the translation a text
    /// selection or a scrollbar drag jumps to the wrong offset the moment it crosses the
    /// window edge.
    /// </summary>
    private (float x, float y) PointerPosition(ulong eventWindow, int eventX, int eventY, int rootX, int rootY)
    {
        if (eventWindow == _window || _rootOffsetX == int.MinValue)
            return (eventX, eventY);
        return (rootX - _rootOffsetX, rootY - _rootOffsetY);
    }

    private void UpdateRootOffset()
    {
        if (_display == IntPtr.Zero || _window == 0) return;
        if (XTranslateCoordinates(_display, _window, _root, 0, 0, out int x, out int y, out _) != 0)
        {
            _rootOffsetX = x;
            _rootOffsetY = y;
        }
    }

    private void HandleConfigure(byte* p)
    {
        var ev = (XConfigureEvent*)p;
        if (ev->window != _window)
            return;

        int w = Math.Max(1, ev->width);
        int h = Math.Max(1, ev->height);

        bool sizeChanged = w != _width || h != _height;
        bool moved = ev->x != _lastConfigX || ev->y != _lastConfigY;
        _lastConfigX = ev->x;
        _lastConfigY = ev->y;
        if (moved)
            UpdateRootOffset();

        if (sizeChanged)
        {
            _width = w;
            _height = h;
            EnsureFramebuffers();
        }

        if (_rootButtonHeld && (sizeChanged || moved))
            _inSizeMove = true;

        if (sizeChanged)
        {
            // Re-layout and render on EVERY resize tick so the page tracks the
            // drag live; IsInSizeMove keeps each tick cheap during the drag.
            PumpFrameAfterResize();
        }
        else
        {
            RedrawWindow();
        }
    }

    private void PumpFrameAfterResize()
    {
        if (_onFrame != null && _width > 0 && _height > 0)
        {
            _lastFrameTime = DateTime.Now;
            try { _onFrame(0.016); }
            catch (Exception ex)
            {
                Console.WriteLine($"[LinuxWindow] resize frame crashed: {ex.Message}");
            }
        }
    }

    // ------------------------------------------------------------------
    // Rendering
    // ------------------------------------------------------------------
    public void Render(byte[] pixels, int width, int height)
    {
        if (_display == IntPtr.Zero || _window == 0 || _ximage == IntPtr.Zero ||
            pixels.Length == 0 || width <= 0 || height <= 0)
            return;

        if (width == _fbW && height == _fbH)
        {
            fixed (byte* src = pixels)
                Buffer.MemoryCopy(src, _framebuffer, (nint)_fbW * _fbH * 4, (nint)_fbW * _fbH * 4);
            XPutImage(_display, _backPixmap, _gc, _ximage, 0, 0, 0, 0, (uint)width, (uint)height);
        }
        else
        {
            // ResolutionScale != 1: copy the overlapping region 1:1 and paint the
            // exposed remainder white. Leaving it at the previous frame's pixels
            // smeared stale content whenever the surface grew (scale up, resize);
            // stretched presentation is handled by the caller resizing its surface.
            int copyW = Math.Min(width, _fbW);
            int copyH = Math.Min(height, _fbH);
            fixed (byte* src = pixels)
            {
                for (int y = copyH; y < _fbH; y++)
                    NativeMemory.Fill(_framebuffer + (long)y * _fbW * 4, (nuint)((long)_fbW * 4), 0xFF);
                for (int y = 0; y < copyH; y++)
                {
                    Buffer.MemoryCopy(src + (long)y * width * 4, _framebuffer + (long)y * _fbW * 4, _fbW * 4, copyW * 4);
                    if (copyW < _fbW)
                        NativeMemory.Fill(_framebuffer + (long)y * _fbW * 4 + copyW * 4, (nuint)((long)(_fbW - copyW) * 4), 0xFF);
                }
            }
            XPutImage(_display, _backPixmap, _gc, _ximage, 0, 0, 0, 0, (uint)_fbW, (uint)_fbH);
        }

        RedrawWindow();
    }

    private void RedrawWindow()
    {
        if (_display == IntPtr.Zero || _window == 0 || _backPixmap == 0) return;
        XCopyArea(_display, _backPixmap, _window, _gc, 0, 0, (uint)_fbW, (uint)_fbH, 0, 0);
        XFlush(_display);
    }

    public bool PumpPendingMessage()
    {
        // Also used by nested dialog loops, which may run before the main Run
        // loop sets _isRunning — never gate on it here.
        if (_display == IntPtr.Zero) return false;
        if (XPending(_display) <= 0) return false;

        PumpOneEvent();
        return _isRunning;
    }

    public void Close()
    {
        _isRunning = false;
        if (_display != IntPtr.Zero)
        {
            if (_dragGrabbed) EndDragGrab();
            _imeTarget = null;
            _keyboardFocused = false;
            _imeContextFocused = false;
            if (_ic != IntPtr.Zero) { XDestroyIC(_ic); _ic = IntPtr.Zero; }
            if (_im != IntPtr.Zero) { XCloseIM(_im); _im = IntPtr.Zero; }
            XSelectInput(_display, _root, 0);
            XDestroyWindow(_display, _window);
            XCloseDisplay(_display);
            _display = IntPtr.Zero;
            _window = 0;
        }
        if (_clipboard != null)
        {
            LinuxClipboard.AttachForProcess(null);
            _clipboard = null;
        }
        if (_spotBuffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_spotBuffer);
            _spotBuffer = IntPtr.Zero;
        }
        ReleaseBuffers();
    }

    private void Cleanup()
    {
        Close();
    }

    private void ReleaseBuffers()
    {
        if (_ximage != IntPtr.Zero)
        {
            XImageDetachData(_ximage);
            XDestroyImage(_ximage);
            _ximage = IntPtr.Zero;
        }
        if (_framebuffer != null)
        {
            Marshal.FreeHGlobal((nint)_framebuffer);
            _framebuffer = null;
        }
        // Pixmap and GC died with the display connection; no explicit free needed.
        _backPixmap = 0;
        _gc = 0;
        _fbW = _fbH = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Cleanup();
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    // ------------------------------------------------------------------
    // Key mapping: X keysym -> VK-style Key enum used across the app.
    // ------------------------------------------------------------------
    private static Key MapKeysym(int keysym) => keysym switch
    {
        >= 'A' and <= 'Z' => (Key)keysym,
        >= 'a' and <= 'z' => (Key)(keysym - 32),
        >= '0' and <= '9' => (Key)keysym,
        0x20 => Key.Space,
        0xFF0D or 0xFF8D => Key.Enter,       // Return / KP_Enter
        0xFF09 => Key.Tab,
        0xFF1B => Key.Escape,
        0xFF08 => Key.Backspace,
        0xFFFF => Key.Delete,
        0xFF63 => Key.Insert,
        0xFF50 => Key.Home,
        0xFF57 => Key.End,
        0xFF55 => Key.PageUp,
        0xFF56 => Key.PageDown,
        0xFF51 => Key.Left,
        0xFF52 => Key.Up,
        0xFF53 => Key.Right,
        0xFF54 => Key.Down,
        0xFFE1 or 0xFFE2 => Key.Shift,
        0xFFE3 or 0xFFE4 => Key.Ctrl,
        0xFFE9 or 0xFFEA => Key.Alt,
        0xFFEB or 0xFFEC => Key.LCmd,         // Super_L / Super_R — not Alt, or every
                                              // Super chord reports altKey on the page
        0xFF67 => Key.Alt,                    // Meta_R used as Alt on many layouts
        0xFFE7 or 0xFFE8 => Key.LCmd,         // Meta_L / Meta_R
        0xFFE5 => Key.CapsLock,
        0xFFBE => Key.F1,
        0xFFBF => Key.F2,
        0xFFC0 => Key.F3,
        0xFFC1 => Key.F4,
        0xFFC2 => Key.F5,
        0xFFC3 => Key.F6,
        0xFFC4 => Key.F7,
        0xFFC5 => Key.F8,
        0xFFC6 => Key.F9,
        0xFFC7 => Key.F10,
        0xFFC8 => Key.F11,
        0xFFC9 => Key.F12,
        0xFFD0 => Key.F13,
        0xFFD1 => Key.F14,
        0xFFD2 => Key.F15,
        0xFFD3 => Key.F16,
        0xFFD4 => Key.F17,
        0xFFD5 => Key.F18,
        0xFFD6 => Key.F19,
        // Numpad
        >= 0xFFB0 and <= 0xFFB9 => (Key)(keysym - 0xFFB0 + '0'),
        0xFFAB => Key.KeypadPlus,
        0xFFAD => Key.KeypadMinus,
        0xFFAA => Key.KeypadMultiply,
        0xFFAF => Key.KeypadDivide,
        0xFFAE => Key.KeypadDecimal,
        _ => Key.Unknown,
    };

    // ------------------------------------------------------------------
    // Blittable Xlib event structs (LP64 layout), read via pointers.
    // ------------------------------------------------------------------
    [StructLayout(LayoutKind.Sequential)]
    private struct XKeyEvent
    {
        public int type; public ulong serial; public int send_event; public IntPtr display;
        public ulong window, root, subwindow;
        public IntPtr time;
        public int x, y, x_root, y_root;
        public uint state; public uint keycode; public int same_screen;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XButtonEvent
    {
        public int type; public ulong serial; public int send_event; public IntPtr display;
        public ulong window, root, subwindow;
        public IntPtr time;
        public int x, y, x_root, y_root;
        public uint state; public uint button; public int same_screen;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XMotionEvent
    {
        public int type; public ulong serial; public int send_event; public IntPtr display;
        public ulong window, root, subwindow;
        public IntPtr time;
        public int x, y, x_root, y_root;
        public uint state; public int is_hint; public int same_screen;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XFocusChangeEvent
    {
        public int type; public ulong serial; public int send_event; public IntPtr display;
        public ulong window; public int mode; public int detail;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XDestroyWindowEvent
    {
        public int type; public ulong serial; public int send_event; public IntPtr display;
        public ulong window, root;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XConfigureEvent
    {
        public int type; public ulong serial; public int send_event; public IntPtr display;
        public ulong window, root;
        public int x, y, width, height;
        public int border_width; public ulong above; public int override_redirect;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XSizeHints
    {
        public long flags;
        public int x, y, width, height;
        public int min_width, min_height, max_width, max_height;
        public int width_inc, height_inc;
        public int min_aspect_x, min_aspect_y, max_aspect_x, max_aspect_y;
        public int grab_index, grab_offset;
    }

    private const long PResizeInc = 64;
    private const long PMinSize = 16;
    private const long PMaxSize = 32;

    [StructLayout(LayoutKind.Sequential)]
    private struct XClassHint
    {
        public nint res_name;
        public nint res_class;
    }

    // ------------------------------------------------------------------
    // P/Invoke (libX11.so.6)
    // ------------------------------------------------------------------
    private const string libX11 = "libX11.so.6";
    private const string libc = "libc.so.6";

    private const int PollIn = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    private struct PollFd
    {
        public int Fd;
        public short Events;
        public short Revents;
    }

    [DllImport(libc)] private static extern int poll(PollFd* fds, uint nfds, int timeoutMs);
    [DllImport(libc)] private static extern IntPtr setlocale(int category, IntPtr locale);
    private const int LC_CTYPE = 0;   // glibc's category number

    // A "" C string that outlives every call site — Xlib keeps the pointer XSetLocaleModifiers
    // is handed, and a marshalled string would be freed under it.
    private static readonly IntPtr EmptyNativeString = Marshal.StringToHGlobalAnsi("");

    [DllImport(libX11)] private static extern IntPtr XOpenDisplay(IntPtr name);
    [DllImport(libX11, EntryPoint = "XConnectionNumber")] private static extern int ConnectionNumber(IntPtr display);
    [DllImport(libX11)] private static extern int XCloseDisplay(IntPtr display);
    [DllImport(libX11)] private static extern int XDefaultScreen(IntPtr display);
    [DllImport(libX11)] private static extern int XDisplayWidth(IntPtr display, int screen);
    [DllImport(libX11)] private static extern int XDisplayHeight(IntPtr display, int screen);
    [DllImport(libX11)] private static extern ulong XRootWindow(IntPtr display, int screen);
    [DllImport(libX11)] private static extern IntPtr XDefaultVisual(IntPtr display, int screen);
    [DllImport(libX11)] private static extern int XDefaultDepth(IntPtr display, int screen);
    [DllImport(libX11)] private static extern ulong XBlackPixel(IntPtr display, int screen);
    [DllImport(libX11)] private static extern ulong XCreateSimpleWindow(IntPtr display, ulong parent,
        int x, int y, uint w, uint h, uint bw, ulong border, ulong background);
    [DllImport(libX11)] private static extern int XSelectInput(IntPtr display, ulong window, long mask);
    [DllImport(libX11)] private static extern int XStoreName(IntPtr display, ulong window, [MarshalAs(UnmanagedType.LPStr)] string name);
    [DllImport(libX11)] private static extern int XSetWMProperties(IntPtr display, ulong window,
        IntPtr windowName, IntPtr iconName, IntPtr argv, int argc,
        XSizeHints* normalHints, XClassHint* classHints, IntPtr wmHints);
    [DllImport(libX11)] private static extern int XSetWMProtocols(IntPtr display, ulong window, nint* protocols, int count);
    [DllImport(libX11)] private static extern nint XInternAtom(IntPtr display, [MarshalAs(UnmanagedType.LPStr)] string name, int onlyIfExists);
    [DllImport(libX11)] private static extern int XMapWindow(IntPtr display, ulong window);
    [DllImport(libX11)] private static extern int XMoveWindow(IntPtr display, ulong window, int x, int y);
    [DllImport(libX11)] private static extern int XSetInputFocus(IntPtr display, ulong window, int revertTo, IntPtr time);
    [DllImport(libX11)] private static extern int XFlush(IntPtr display);
    [DllImport(libX11)] private static extern int XPending(IntPtr display);
    [DllImport(libX11)] private static extern int XNextEvent(IntPtr display, nint eventReturn);
    [DllImport(libX11)] private static extern int XLookupString(nint keyEvent, byte* buffer, int buflen, out int keysymReturn, out IntPtr statusReturn);
    [DllImport(libX11)] private static extern int Xutf8LookupString(IntPtr ic, nint keyEvent, byte* buffer, int buflen, out int keysymReturn, out IntPtr statusReturn);
    // XFilterEvent takes the event and a window — NO display. Passing one makes Xlib read
    // the Display struct as if it were an XEvent, which segfaults inside libX11.
    [DllImport(libX11)] private static extern int XFilterEvent(nint eventPtr, ulong window);
    [DllImport(libX11)] private static extern ulong XCreateGC(IntPtr display, ulong drawable, ulong mask, IntPtr values);
    [DllImport(libX11)] private static extern ulong XCreatePixmap(IntPtr display, ulong drawable, uint w, uint h, uint depth);
    [DllImport(libX11)] private static extern int XFreePixmap(IntPtr display, ulong pixmap);
    [DllImport(libX11)] private static extern IntPtr XCreateImage(IntPtr display, IntPtr visual, uint depth,
        int format, int offset, IntPtr data, uint width, uint height, int bitmapPad, int bytesPerLine);
    [DllImport(libX11)] private static extern int XDestroyImage(IntPtr image);
    [DllImport(libX11)] private static extern int XPutImage(IntPtr display, ulong drawable, ulong gc, IntPtr image,
        int srcX, int srcY, int destX, int destY, uint width, uint height);
    [DllImport(libX11)] private static extern int XCopyArea(IntPtr display, ulong src, ulong dst, ulong gc,
        int srcX, int srcY, uint w, uint h, int dstX, int dstY);
    [DllImport(libX11)] private static extern int XDestroyWindow(IntPtr display, ulong window);
    [DllImport(libX11)] private static extern IntPtr XOpenIM(IntPtr display, IntPtr db, IntPtr resName, IntPtr resClass);
    [DllImport(libX11)] private static extern int XCloseIM(IntPtr im);
    [DllImport(libX11)] private static extern IntPtr XCreateIC(IntPtr im, nint k0, nint v0, nint k1, nint v1, nint k2, nint v2, nint end);
    [DllImport(libX11)] private static extern int XDestroyIC(IntPtr ic);
    [DllImport(libX11)] private static extern int XSetICFocus(IntPtr ic);
    [DllImport(libX11)] private static extern int XUnsetICFocus(IntPtr ic);
    [DllImport(libX11)] private static extern IntPtr XSetLocaleModifiers(IntPtr modifier);
    // XSetICValues returns XPointer: NULL on success, otherwise the name that failed.
    [DllImport(libX11)] private static extern IntPtr XSetICValues(IntPtr ic, nint k0, nint v0, nint end);
    [DllImport(libX11)] private static extern nint XVaCreateNestedList(int dummy, nint k0, nint v0, nint end);
    [DllImport(libX11)] private static extern int XFree(IntPtr data);
    [DllImport(libX11)] private static extern int XkbSetDetectableAutoRepeat(IntPtr display, int detectable, IntPtr supportedReturn);
    [DllImport(libX11)] private static extern int XTranslateCoordinates(IntPtr display, ulong srcWindow, ulong destWindow,
        int srcX, int srcY, out int destX, out int destY, out ulong childReturn);
    [DllImport(libX11)] private static extern int XGrabPointer(IntPtr display, ulong grabWindow, int ownerEvents,
        uint eventMask, int pointerMode, int otherMode, ulong confineTo, ulong cursor, IntPtr time);
    [DllImport(libX11)] private static extern int XUngrabPointer(IntPtr display, IntPtr time);
    [DllImport(libX11, EntryPoint = "XSetErrorHandler")] private static extern IntPtr XSetErrorHandler(IntPtr handler);

    private delegate int XkbKeycodeToKeysymDelegate(IntPtr display, uint keycode, int group, int level);
    private static readonly XkbKeycodeToKeysymDelegate? _xkbKeycodeToKeysym = ResolveXkb();

    private static XkbKeycodeToKeysymDelegate? ResolveXkb()
    {
        try
        {
            var lib = NativeLibrary.Load(libX11);
            if (NativeLibrary.TryGetExport(lib, "XkbKeycodeToKeysym", out var addr))
                return Marshal.GetDelegateForFunctionPointer<XkbKeycodeToKeysymDelegate>(addr);
        }
        catch { }
        return null;
    }

    [UnmanagedCallersOnly]
    private static int StaticErrorHandler(IntPtr display, IntPtr eventErrorEvent) => 0;
}
