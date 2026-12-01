using System.Runtime.InteropServices;
using System.Text;

namespace Acrux.Platform.Linux;

/// <summary>
/// The X11 CLIPBOARD selection, served from this process.
///
/// X has no clipboard: copying means *owning* a selection and answering whoever asks for
/// it, so the text only exists while the owner is alive and pumping its event queue.
/// Shelling out to xclip/xsel instead makes copy/paste silently do nothing on a machine
/// without those packages, which is most of them.
///
/// Selection events arrive on the window's own queue, so LinuxWindow routes them here and
/// drives the wait loop the read side needs.
/// </summary>
internal sealed unsafe class LinuxClipboard
{
    private const int SelectionNotifyType = 29;
    private const int PropModeReplace = 0;
    private const int EventSize = 192;

    private readonly IntPtr _display;
    private readonly ulong _window;
    private readonly nint _clipboard;
    private readonly nint _targets;
    private readonly nint _timestamp;
    private readonly nint _increment;
    private readonly nint _utf8;
    private readonly nint _string;
    private readonly nint _text;
    private readonly nint _cardinal;
    private readonly nint _atomArray;

    private readonly object _sync = new();

    /// <summary>The text we serve while we hold the selection, and the time we claimed it.</summary>
    private byte[]? _owned;
    private ulong _ownedTime;

    // State of an in-flight XConvertSelection: 0 idle, 1 waiting, 2 answered, 3 refused.
    private int _readState;
    private byte[]? _readSelf;
    private nint _readType;
    private int _readFormat;
    private nint _readData;
    private nint _readLength;

    private static LinuxClipboard? _active;

    /// <summary>Waits for and dispatches events until the pending read settles.</summary>
    private readonly Action _pumpEvents;

    public LinuxClipboard(IntPtr display, ulong window, Action pumpEvents)
    {
        _display = display;
        _window = window;
        _pumpEvents = pumpEvents;
        _clipboard = XInternAtom(display, "CLIPBOARD", 0);
        _targets = XInternAtom(display, "TARGETS", 0);
        _timestamp = XInternAtom(display, "TIMESTAMP", 0);
        _increment = XInternAtom(display, "INCREMENT", 0);
        _utf8 = XInternAtom(display, "UTF8_STRING", 0);
        _string = XInternAtom(display, "STRING", 0);
        _text = XInternAtom(display, "TEXT", 0);
        _cardinal = XInternAtom(display, "CARDINAL", 0);
        _atomArray = XInternAtom(display, "ATOM_ARRAY", 0);
    }

    /// <summary>The clipboard of the running window; null in a process without one.</summary>
    public static LinuxClipboard? Active => _active;

    public static void AttachForProcess(LinuxClipboard? clipboard) => _active = clipboard;

    // ------------------------------------------------------------------
    // Copy
    // ------------------------------------------------------------------

    public void SetText(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
        lock (_sync) _owned = bytes;
        XSetSelectionOwner(_display, _clipboard, _window, 0);
        // The round trip is what makes the claim visible to a requestor already asking,
        // and it is where the server timestamp for TIMESTAMP comes from.
        XSync(_display, 0);
        lock (_sync) _ownedTime = QueryServerTime();
    }

    // ------------------------------------------------------------------
    // Paste
    // ------------------------------------------------------------------

    /// <summary>
    /// Asks the current owner for UTF-8 text. The answer is an event, so the caller must
    /// keep pumping the queue until <see cref="ReadCompleted"/> — that wait loop lives in
    /// LinuxWindow, which owns the queue.
    /// </summary>
    /// <returns>false when there is nothing to wait for (own copy, or no owner).</returns>
    public bool BeginReadText()
    {
        if (_readState != 0)
            return false;

        ulong owner = XGetSelectionOwner(_display, _clipboard);
        lock (_sync)
        {
            if (owner == _window && _owned != null)
            {
                // Our own copy: answer it without a round trip through the server.
                _readSelf = (byte[])_owned.Clone();
                _readState = 2;
                return false;
            }
        }

        if (owner == 0)
        {
            _readState = 3;
            return false;
        }

        _readState = 1;
        XConvertSelection(_display, _clipboard, _utf8, _clipboard, _window, 0);
        XSync(_display, 0);
        return true;
    }

    public bool ReadCompleted => _readState == 2 || _readState == 3;

    /// <summary>
    /// The clipboard's text, or null when it holds none / the owner is unreachable.
    /// Blocking: a paste happens on the UI thread inside a key handler, and the wait is
    /// bounded, so the pump keeps the window responsive while the answer travels.
    /// </summary>
    public string? ReadText()
    {
        if (BeginReadText())
            _pumpEvents();
        return FinishReadText();
    }

    public string? FinishReadText()
    {
        string? result = null;
        try
        {
            if (_readState == 2)
                result = _readSelf != null ? DecodeText(_readSelf, _utf8) : ReadPropertyText();
        }
        finally
        {
            _readState = 0;
            _readSelf = null;
            FreeReadBuffer();
        }
        return string.IsNullOrEmpty(result) ? null : result;
    }

    private string? ReadPropertyText()
    {
        if (_readData == 0 || _readLength <= 0)
            return null;
        if (_readType == _increment)
            return ReadIncremented();
        return DecodeText(new ReadOnlySpan<byte>((void*)_readData, (int)_readLength), _readType);
    }

    /// <summary>
    /// ICCCM INCREMENT: the value is a run of chunks, each led by a length that counts the
    /// BYTES following it. A large copy from another application arrives this way, and
    /// reading only the first chunk would silently truncate the text.
    /// </summary>
    private string? ReadIncremented()
    {
        using var all = new MemoryStream();
        nint data = _readData;
        nint length = _readLength;
        for (int guard = 0; guard < 4096; guard++)
        {
            int header = _readFormat == 32 ? (int)*(nint*)data : *(int*)data;
            int headerSize = _readFormat == 32 ? 8 : 4;
            if (header <= 0 || header > length - headerSize)
                break;
            all.Write(new ReadOnlySpan<byte>((void*)(data + headerSize), header));

            FreeReadBuffer();
            XGetWindowProperty(_display, _window, _clipboard, 0, 0x7FFFFFFF, 1, 0,
                out nint actualType, out int format, out nint nitems, out _, out nint returned);
            if (returned == 0 || actualType != _increment)
                break;
            _readData = returned;
            _readType = actualType;
            _readFormat = format;
            length = nitems * (format / 8);
        }
        return all.Length == 0 ? null : DecodeText(all.ToArray(), _utf8);
    }

    private string DecodeText(byte[] bytes, nint type) => DecodeText(bytes.AsSpan(), type);

    private string DecodeText(ReadOnlySpan<byte> bytes, nint type)
    {
        // STRING and TEXT are defined as Latin-1; everything else we take as UTF-8.
        if (type == _string || type == _text)
            return Encoding.Latin1.GetString(bytes);
        return Encoding.UTF8.GetString(bytes);
    }

    // ------------------------------------------------------------------
    // Selection events, routed by LinuxWindow
    // ------------------------------------------------------------------

    /// <summary>XSelectionRequestEvent (LP64): requestor@40 selection@48 target@56 property@64 time@72.</summary>
    public void HandleSelectionRequest(byte* p)
    {
        byte[]? owned;
        ulong ownedTime;
        lock (_sync) { owned = _owned; ownedTime = _ownedTime; }

        ulong requestor = *(ulong*)(p + 40);
        nint selection = *(nint*)(p + 48);
        nint target = *(nint*)(p + 56);
        nint property = *(nint*)(p + 64);
        ulong time = *(ulong*)(p + 72);

        bool served = false;
        if (property != 0 && owned != null)
        {
            if (target == _targets)
            {
                nint* list = stackalloc nint[5] { _targets, _timestamp, _utf8, _text, _string };
                XChangeProperty(_display, requestor, property, _atomArray, 32, PropModeReplace, (byte*)list, 5);
                served = true;
            }
            else if (target == _timestamp)
            {
                nint stamp = (nint)ownedTime;
                XChangeProperty(_display, requestor, property, _cardinal, 32, PropModeReplace, (byte*)&stamp, 1);
                served = true;
            }
            else if (target == _utf8)
            {
                fixed (byte* b = owned)
                    XChangeProperty(_display, requestor, property, _utf8, 8, PropModeReplace, b, owned.Length);
                served = true;
            }
            else if (target == _string || target == _text)
            {
                // Lossy on purpose: a requestor that only speaks STRING cannot read UTF-8.
                byte[] latin = Encoding.Latin1.GetBytes(Encoding.UTF8.GetString(owned));
                fixed (byte* b = latin)
                    XChangeProperty(_display, requestor, property, target, 8, PropModeReplace, b, latin.Length);
                served = true;
            }
        }

        // XSelectionNotify (LP64): requestor@32 selection@40 target@48 property@56 time@64.
        // A refused request is the same event with property = None.
        Span<byte> note = stackalloc byte[EventSize];
        fixed (byte* n = note)
        {
            *(int*)(n + 0) = SelectionNotifyType;
            *(int*)(n + 16) = 1;              // send_event = True
            *(IntPtr*)(n + 24) = _display;
            *(ulong*)(n + 32) = requestor;
            *(nint*)(n + 40) = selection;
            *(nint*)(n + 48) = target;
            *(nint*)(n + 56) = served ? property : 0;
            *(ulong*)(n + 64) = time;
            XSendEvent(_display, requestor, 0, 0, (nint)n);
        }
        XFlush(_display);
    }

    /// <summary>XSelectionClearEvent (LP64): window@32 selection@40.</summary>
    public void HandleSelectionClear(byte* p)
    {
        if (*(ulong*)(p + 32) != _window) return;
        if (*(nint*)(p + 40) != _clipboard) return;
        lock (_sync) _owned = null;
    }

    /// <summary>XSelectionNotify (LP64): requestor@32 selection@40 target@48 property@56.</summary>
    public void HandleSelectionNotify(byte* p)
    {
        if (_readState != 1) return;
        if (*(ulong*)(p + 32) != _window) return;
        if (*(nint*)(p + 40) != _clipboard) return;
        if (*(nint*)(p + 56) == 0)
        {
            _readState = 3;
            return;
        }

        // The answer is in a property on our own window; take it over and let the
        // server drop its copy.
        int rc = XGetWindowProperty(_display, _window, _clipboard, 0, 0x7FFFFFFF, 1, 0,
            out nint actualType, out int format, out nint nitems, out _, out nint data);
        if (rc != 0 || actualType == 0 || data == 0)
        {
            if (data != 0) XFree(data);
            _readState = 3;
            return;
        }
        _readType = actualType;
        _readFormat = format;
        _readData = data;
        _readLength = nitems * (format / 8);
        _readState = 2;
    }

    private void FreeReadBuffer()
    {
        if (_readData != 0)
        {
            XFree(_readData);
            _readData = 0;
        }
        _readLength = 0;
    }

    private ulong QueryServerTime() => _lastEventTime;

    /// <summary>
    /// The timestamp of the most recent input event, which is what TIMESTAMP is meant to
    /// report: Xlib has no "server clock" call, and ICCCM wants the time of the event that
    /// made us take the selection, so a requestor can tell a stale claim from a fresh one.
    /// </summary>
    public void NoteEventTime(ulong time)
    {
        if (time != 0) _lastEventTime = time;
    }

    private ulong _lastEventTime;

    // ------------------------------------------------------------------
    // P/Invoke
    // ------------------------------------------------------------------

    private const string libX11 = "libX11.so.6";

    [DllImport(libX11)] private static extern nint XInternAtom(IntPtr display, [MarshalAs(UnmanagedType.LPStr)] string name, int onlyIfExists);
    [DllImport(libX11)] private static extern int XSetSelectionOwner(IntPtr display, nint selection, ulong window, ulong time);
    [DllImport(libX11)] private static extern ulong XGetSelectionOwner(IntPtr display, nint selection);
    [DllImport(libX11)] private static extern int XConvertSelection(IntPtr display, nint selection, nint target,
        nint property, ulong requestor, ulong time);
    [DllImport(libX11)] private static extern int XChangeProperty(IntPtr display, ulong window, nint property,
        nint type, int format, int mode, byte* data, int nelements);
    [DllImport(libX11)] private static extern int XGetWindowProperty(IntPtr display, ulong window, nint property,
        nint offset, nint length, int delete, nint requestType, out nint actualTypeReturn,
        out int actualFormatReturn, out nint nitemsReturn, out nint bytesAfterReturn, out nint dataReturn);
    [DllImport(libX11)] private static extern int XSendEvent(IntPtr display, ulong window, int propagate,
        long eventMask, nint eventReturn);
    [DllImport(libX11)] private static extern int XFree(IntPtr data);
    [DllImport(libX11)] private static extern int XSync(IntPtr display, int discard);
    [DllImport(libX11)] private static extern int XFlush(IntPtr display);
}
