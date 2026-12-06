namespace Acrux.Core.Dom;

/// <summary>Pointer Events §5.2: the active-pointer set and the per-pointer capture target. A pointer
/// becomes active when a pointerdown is dispatched for its id and stops being active on pointerup /
/// pointercancel (§5.2.1); between those a script can capture it to an element, which is the target
/// the pointer's events retarget to until it is released or the pointer leaves.</summary>
public static class PointerCapture
{
    private static readonly HashSet<int> _activePointers = new();
    private static readonly Dictionary<int, Element> _captureTargets = new();

    /// <summary>The lifecycle hook the event dispatch runs for a trusted pointer event: a pointerdown
    /// makes the pointer active, a pointerup or pointercancel ends it and drops any capture it held.
    /// Pointer id 0 is a synthetic pointer, so a plain PointerEvent built with the default init still
    /// behaves like an active one.</summary>
    public static void NotePointerEvent(string type, int pointerId)
    {
        switch (type)
        {
            case "pointerdown":
                _activePointers.Add(pointerId);
                break;
            case "pointerup":
            case "pointercancel":
                _activePointers.Remove(pointerId);
                _captureTargets.Remove(pointerId);
                break;
        }
    }

    /// <summary>Whether a pointer id is currently active — setPointerCapture refuses an inactive one.</summary>
    public static bool IsActive(int pointerId) => _activePointers.Contains(pointerId);

    public static void Set(Element target, int pointerId)
    {
        _activePointers.Add(pointerId);
        _captureTargets[pointerId] = target;
    }

    /// <summary>Releasing capture only clears it when this element holds it (§5.2.2: a different
    /// element's release for the same id is nothing to do with the one holding it).</summary>
    public static void Release(Element target, int pointerId)
    {
        if (_captureTargets.TryGetValue(pointerId, out var current) &&
            ReferenceEquals(current, target))
            _captureTargets.Remove(pointerId);
    }

    public static bool Has(Element target, int pointerId)
        => _captureTargets.TryGetValue(pointerId, out var current) &&
           ReferenceEquals(current, target);
}
