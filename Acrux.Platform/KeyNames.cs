namespace Acrux.Platform;

/// <summary>
/// The DOM spelling of a key press. Both halves of the browser answer key events from
/// here: the in-process path builds them in the shell, an out-of-process page receives the
/// physical key plus the modifier state over the pipe and prints them in the child. Two
/// printers of one fact is how a page starts seeing <c>key: null</c> in one tab mode and
/// <c>key: "a"</c> in the other.
/// </summary>
public static class KeyNames
{
    /// <summary>
    /// <c>KeyboardEvent.key</c>. A character that reached us as text wins over the key code,
    /// because that is what the user typed — including shifted and dead-key results.
    /// </summary>
    public static string JsKey(char charCode, Key key)
    {
        if (charCode != '\0' && charCode >= 32) return new string(charCode, 1);
        return key switch
        {
            Key.Enter => "Enter",
            Key.Escape => "Escape",
            Key.Tab => "Tab",
            Key.Backspace => "Backspace",
            Key.Delete => "Delete",
            Key.Left => "ArrowLeft",
            Key.Up => "ArrowUp",
            Key.Right => "ArrowRight",
            Key.Down => "ArrowDown",
            Key.Home => "Home",
            Key.End => "End",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            Key.Space => " ",
            Key.Shift => "Shift",
            Key.Ctrl => "Control",
            Key.Alt => "Alt",
            Key.LCmd or Key.RCmd => "Meta",
            Key.CapsLock => "CapsLock",
            Key.F1 => "F1", Key.F2 => "F2", Key.F3 => "F3", Key.F4 => "F4",
            Key.F5 => "F5", Key.F6 => "F6", Key.F7 => "F7", Key.F8 => "F8",
            Key.F9 => "F9", Key.F10 => "F10", Key.F11 => "F11", Key.F12 => "F12",
            >= Key.A and <= Key.Z => ((char)(int)key).ToString(),
            _ => "Unidentified"
        };
    }

    /// <summary>
    /// <c>KeyboardEvent.code</c> — the physical key, layout-independent. Empty for a key the
    /// shell only knows as text, which the DOM reports as an empty string rather than a lie.
    /// </summary>
    public static string JsCode(Key key)
    {
        return key switch
        {
            Key.Enter => "Enter",
            Key.KeypadEnter => "NumpadEnter",
            Key.Escape => "Escape",
            Key.Tab => "Tab",
            Key.Backspace => "Backspace",
            Key.Delete => "Delete",
            Key.Insert => "Insert",
            Key.Left => "ArrowLeft",
            Key.Up => "ArrowUp",
            Key.Right => "ArrowRight",
            Key.Down => "ArrowDown",
            Key.Home => "Home",
            Key.End => "End",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            Key.Space => "Space",
            Key.Shift or Key.LShift => "ShiftLeft",
            Key.RShift => "ShiftRight",
            Key.Ctrl or Key.LCtrl => "ControlLeft",
            Key.RCtrl => "ControlRight",
            Key.Alt or Key.LAlt => "AltLeft",
            Key.RAlt => "AltRight",
            Key.LCmd => "MetaLeft",
            Key.RCmd => "MetaRight",
            Key.CapsLock => "CapsLock",
            Key.F1 => "F1", Key.F2 => "F2", Key.F3 => "F3", Key.F4 => "F4",
            Key.F5 => "F5", Key.F6 => "F6", Key.F7 => "F7", Key.F8 => "F8",
            Key.F9 => "F9", Key.F10 => "F10", Key.F11 => "F11", Key.F12 => "F12",
            >= Key.A and <= Key.Z => "Key" + (char)(int)key,
            >= Key.Zero and <= Key.Nine => "Digit" + (char)(int)key,
            Key.Minus => "Minus",
            Key.Equal => "Equal",
            Key.LeftBracket => "BracketLeft",
            Key.RightBracket => "BracketRight",
            Key.Semicolon => "Semicolon",
            Key.Quote => "Quote",
            Key.Comma => "Comma",
            Key.Period => "Period",
            Key.Slash => "Slash",
            Key.Backslash => "Backslash",
            Key.Backquote => "Backquote",
            Key.KeypadDecimal => "NumpadDecimal",
            Key.KeypadMultiply => "NumpadMultiply",
            Key.KeypadPlus => "NumpadAdd",
            Key.KeypadMinus => "NumpadSubtract",
            Key.KeypadDivide => "NumpadDivide",
            _ => ""
        };
    }
}
