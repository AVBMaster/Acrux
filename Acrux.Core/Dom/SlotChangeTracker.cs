using System.Runtime.CompilerServices;

namespace Acrux.Core.Dom;

/// <summary>HTML §4.3.7.1, DOM §4.3.11: a slot fires 'slotchange' when the set of nodes assigned
/// to it changes — a light child of the host is added, removed, or reassigned by a 'slot'
/// attribute write. The assignment is computed on demand (there is no persistent slot→node map to
/// key on), so this tracker recomputes each slot's assigned signature after every host child-list
/// mutation and fires the event on each slot whose set actually changed.</summary>
public static class SlotChangeTracker
{
    // Per-host memo of the last signature each slot was seen with, keyed by the slot element.
    private static readonly ConditionalWeakTable<Element, string> _signatures = new();

    /// <summary>Called after a node's child list changes. If that node is (or contains) a shadow
    /// host, walks the shadow tree for slot elements, recomputes each slot's assigned signature,
    /// and dispatches 'slotchange' on the slots whose set actually changed. Synchronous because a
    /// listener may inspect the slot's own children; a throwing listener is swallowed.</summary>
    public static void NoteChildList(Node node)
    {
        // Only a node that is itself a shadow host, or an ancestor of one, can change what any
        // slot is assigned. Climb to the nearest shadow host; a non-host node has none.
        for (Node? cur = node; cur != null; cur = cur.ParentNode)
        {
            if (cur is Element host && host.ShadowRoot != null)
            {
                NoteHostChildList(host);
                return;
            }
        }
    }

    private static void NoteHostChildList(Element host)
    {
        if (host.ShadowRoot == null) return;
        var slots = new List<Element>();
        CollectSlots(host.ShadowRoot, slots);
        foreach (var slot in slots)
        {
            var sig = AssignedSignature(slot, host);
            if (_signatures.TryGetValue(slot, out var old) && old == sig) continue;
            _signatures.Remove(slot);
            _signatures.Add(slot, sig);
            try
            {
                // InvokeEventListeners (not DispatchEvent): the slot's own listeners, which is
                // where the page's addEventListener registration lives.
                slot.InvokeEventListeners(new Event("slotchange"));
            }
            catch { }
        }
    }

    /// <summary>Forget the signature memo for a slot that left the tree, so a re-inserted slot
    /// with the same content is not silently suppressed.</summary>
    public static void ForgetSlot(Element slot) => _signatures.Remove(slot);

    /// <summary>A slot's 'name' write changes which light children it captures, and it also
    /// reshuffles what the other slots in the same tree hold, so recompute the whole host.</summary>
    public static void NoteSlotRenamed(Element slot)
    {
        if (slot.ParentNode is Node parent)
            NoteChildList(parent);
    }

    private static void CollectSlots(Node tree, List<Element> slots)
    {
        foreach (var child in tree.Children)
        {
            if (child is not Element el) continue;
            if (el.LocalName == "slot") slots.Add(el);
            else CollectSlots(el, slots);
        }
    }

    /// <summary>The stable identity of what a slot currently has assigned: one marker per matching
    /// light child of the host, in order. Element and text children are counted separately because
    /// a text node always names the empty slot (DOM §4.3.11 "find a slot for a slottable").</summary>
    private static string AssignedSignature(Element slot, Element host)
    {
        var name = slot.GetAttribute("name") ?? "";
        var sig = new System.Text.StringBuilder();
        foreach (var child in host.Children)
        {
            if (child is Element ce)
            {
                if ((ce.GetAttribute("slot") ?? "") == name) sig.Append('E');
            }
            else if (child is TextNode && name.Length == 0)
            {
                sig.Append('T');
            }
        }
        return sig.ToString();
    }
}
