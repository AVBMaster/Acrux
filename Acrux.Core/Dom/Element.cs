using SkiaSharp;
using Acrux.Core.JavaScript;
using Acrux.Core.Performance;

namespace Acrux.Core.Dom;

public abstract class Element : Node
{
    private string[]? _classListCache;

    protected Element(string tagName) : base()
    {
        // An HTML element carries the lowercase spelling of its name — that is the form the parser
        // stores, the form 'createElement' folds to, and the form a page reads from 'localName'.
        InternalState.LocalName = tagName.ToLowerInvariant();
        InternalState.NamespaceUri = "http://www.w3.org/1999/xhtml";
        TagName = tagName.ToUpperInvariant();
    }

    public override NodeType NodeType => NodeType.Element;

    /// <summary>DOM 4 §4.8: clone this element. A new element of the same kind is made through the
    /// tag factory (so a specialised element clones as itself, not a bare HtmlElement), carries the
    /// same attributes, inline-style mirror and namespace, and — for a deep clone — a clone of every
    /// child. The abstract Node hook threw NotImplementedException, which took 'cloneNode' and the
    /// whole 'importNode'/'adoptNode' path with it.</summary>
    protected override Node CloneNodeInternal(bool deep)
    {
        HtmlElement clone = Acrux.Core.Dom.Html.HtmlElementFactory.Create(LocalName);
        clone.TagName = TagName;
        clone.NamespaceUri = NamespaceUri;
        clone.Prefix = Prefix;
        foreach (var kv in Attributes) clone.Attributes[kv.Key] = kv.Value;
        // The namespace an attribute was set under travels with it, or a clone loses the identity of
        // its namespaced attributes.
        foreach (var kv in AttributeNamespaces) clone.AttributeNamespaces[kv.Key] = kv.Value;
        foreach (var kv in Style) clone.Style[kv.Key] = kv.Value;
        clone.StyleMirrorText = StyleMirrorText;
        if (deep)
        {
            foreach (var child in Children)
                clone.AppendChild(child.CloneNode(true));
            // DOM §4.6: a shadow root travels with a deep clone only when it was opened clonable —
            // the copy keeps the mode and the flags, and its tree is cloned node for node.
            var shadow = ShadowRoot;
            if (shadow != null && shadow.Clonable)
            {
                var copy = clone.AttachShadow(new ShadowRootInit
                {
                    Mode = shadow.Mode,
                    DelegatesFocus = shadow.DelegatesFocus,
                    SlotAssignment = shadow.SlotAssignment,
                    Clonable = shadow.Clonable,
                    Serializable = shadow.Serializable
                });
                foreach (var child in shadow.Children)
                    copy.AppendChild(child.CloneNode(true));
            }
        }
        return clone;
    }

    public string TagName { get; set; } = string.Empty;
    public string? NamespaceUri { get => InternalState.NamespaceUri; set => InternalState.NamespaceUri = value; }
    public string? Prefix { get => InternalState.Prefix; set => InternalState.Prefix = value; }
    public string LocalName { get => InternalState.LocalName; internal set => InternalState.LocalName = value; }

    /// <summary>DOM 4 §4.1.3: an element's node name is its qualified name, and only an element in
    /// the HTML namespace gets the uppercase spelling a page reads from 'tagName'. An element made
    /// through createElementNS keeps the prefix and the case it was written in (measured: 'svg:circle'
    /// answers 'svg:circle' from node name and 'SVG:CIRCLE' from tag name).</summary>
    public override string NodeName => NamespaceUri == "http://www.w3.org/1999/xhtml"
        ? TagName
        : QualifiedName;

    /// <summary>The name as it was written: the prefix and the local name joined with a colon, or the
    /// local name alone (DOM §4.2.1) — the spelling a node name answers with outside the HTML
    /// namespace, where no case folding happens.</summary>
    public string QualifiedName => string.IsNullOrEmpty(Prefix) ? LocalName : Prefix + ":" + LocalName;

    // ===== Attributes =====
    public Dictionary<string, string> Attributes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool HasAttributes() => Attributes.Count > 0;
    public string[] GetAttributeNames() => Attributes.Keys.ToArray();

    public string? GetAttribute(string name) =>
        Attributes.TryGetValue(name, out var val) ? val : null;

    public void SetAttribute(string name, string value)
    {
        var oldValue = Attributes.GetValueOrDefault(name);
        Attributes[name] = value;
        _classListCache = null;
        if (name.Equals("media", StringComparison.OrdinalIgnoreCase))
        {
            MediaAttributeWrites++;
            SyncSheetMedium();
        }

        OnAttributeChanged(name, oldValue, value);
        // The attribute changed reaction the page's element class observes (§1). Whether this name is
        // one of them is script data, so the whole change is handed over and the script decides.
        CustomElements.AttributeChanged(this, name, oldValue, value,
            AttributeNamespaces.TryGetValue(name, out var attributeNs) ? attributeNs : null);
        DomMutationTracker.NoteAttribute(this, name, attributeNs, oldValue, value);

        if (name.Equals("class", StringComparison.OrdinalIgnoreCase))
            _classListCache = null;

        DirtyState.MarkLayoutDirty(this);
        DirtyState.AddSelf(this, DirtyFlags.Style | DirtyFlags.Paint);
        DomMutationTracker.Notify();
    }

    public void RemoveAttribute(string name)
    {
        var oldValue = Attributes.GetValueOrDefault(name);
        // The namespace has to be read before the attribute is taken off — the callback is told
        // which namespace the attribute it just lost was set under (§1).
        AttributeNamespaces.TryGetValue(name, out var removedNamespace);
        Attributes.Remove(name);
        AttributeNamespaces.Remove(name);
        _classListCache = null;
        if (name.Equals("media", StringComparison.OrdinalIgnoreCase))
        {
            MediaAttributeWrites++;
            SyncSheetMedium();
        }

        OnAttributeChanged(name, oldValue, null);
        CustomElements.AttributeChanged(this, name, oldValue, null, removedNamespace);
        DomMutationTracker.NoteAttribute(this, name, removedNamespace, oldValue, null);

        if (name.Equals("class", StringComparison.OrdinalIgnoreCase))
            _classListCache = null;

        DirtyState.MarkLayoutDirty(this);
        DirtyState.AddSelf(this, DirtyFlags.Style | DirtyFlags.Paint);
        DomMutationTracker.Notify();
    }

    public bool HasAttribute(string name) => Attributes.ContainsKey(name);

    /// <summary>The namespace each attribute was set under, keyed by the name it is stored at. Only
    /// the namespaced setters write here: an attribute the parser made has no entry and answers no
    /// namespace, which is what the reference gives for those (§4.3.4).</summary>
    public Dictionary<string, string?> AttributeNamespaces { get; } = new(StringComparer.OrdinalIgnoreCase);

    internal static string LocalPartOf(string name)
    {
        var at = name.IndexOf(':');
        return at < 0 ? name : name[(at + 1)..];
    }

    private bool NamespaceAgrees(string? ns, string storedName)
    {
        var stored = AttributeNamespaces.TryGetValue(storedName, out var found) ? found : null;
        return string.Equals(stored ?? "", string.IsNullOrEmpty(ns) ? "" : ns, StringComparison.Ordinal);
    }

    /// <summary>DOM §4.3.4: an attribute set under a namespace is reached by its local name alone,
    /// so the one stored as 'x:y' answers to 'y' while the namespace agrees.</summary>
    public string? FindAttributeName(string? ns, string name)
    {
        if (Attributes.ContainsKey(name) && NamespaceAgrees(ns, name)) return name;
        foreach (var key in Attributes.Keys)
            if (LocalPartOf(key).Equals(name, StringComparison.OrdinalIgnoreCase) && NamespaceAgrees(ns, key))
                return key;
        return null;
    }

    public string? GetAttributeNS(string? ns, string name)
    {
        var stored = FindAttributeName(ns, name);
        return stored == null ? null : GetAttribute(stored);
    }

    public void SetAttributeNS(string? ns, string name, string value)
    {
        // The namespace is recorded first, so the attribute changed reaction the write triggers is
        // told the namespace the attribute now has rather than the one it had before (§1).
        if (string.IsNullOrEmpty(ns)) AttributeNamespaces.Remove(name);
        else AttributeNamespaces[name] = ns;
        SetAttribute(name, value);
    }

    public void RemoveAttributeNS(string? ns, string name)
    {
        var stored = FindAttributeName(ns, name) ?? name;
        RemoveAttribute(stored);
        if (!ReferenceEquals(stored, name)) AttributeNamespaces.Remove(name);
    }

    public bool HasAttributeNS(string? ns, string name) => FindAttributeName(ns, name) != null;

    // ===== ClassList =====
    public string[] ClassList
    {
        get
        {
            if (_classListCache == null)
            {
                var classAttr = GetAttribute("class");
                _classListCache = string.IsNullOrWhiteSpace(classAttr)
                    ? Array.Empty<string>()
                    : classAttr.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            }
            return _classListCache;
        }
    }

    public bool HasClass(string className) => ClassList.Contains(className);

    public string? ClassName
    {
        get => GetAttribute("class");
        set
        {
            if (value != null) SetAttribute("class", value);
            else RemoveAttribute("class");
            _classListCache = null;
        }
    }

    public string? Id
    {
        get => GetAttribute("id");
        set
        {
            if (value != null) SetAttribute("id", value);
            else RemoveAttribute("id");
        }
    }

    // ===== DOM Layout Properties =====
    private string? _slot;
    public string? Slot
    {
        get => _slot ?? GetAttribute("slot");
        set { _slot = value; if (value != null) SetAttribute("slot", value); else RemoveAttribute("slot"); }
    }

    public ComputedStyle? ComputedStyle { get; set; }
    public LayoutBox? LayoutBox { get; set; }

    /// <summary>The sheet a <style> or <link> element contributes to the cascade, and the
    /// object the cascade itself resolves from. Keeping the reference on the element is what
    /// lets <c>element.sheet</c> (CSSOM §5.2) hand out the live sheet: a rule inserted
    /// through it is in the cascade on the next recompute, not in a copy.</summary>
    public Acrux.Core.Css.Rules.StyleSheetContents? AssociatedStyleSheet { get; set; }

    /// <summary>'disabled' set through the DOM (CSSOM §5.2). The reference engine keeps it as
    /// element state that the content attribute initialises but the IDL setter never mirrors
    /// back, so <c>styleEl.disabled = true</c> hides the sheet while
    /// <c>hasAttribute('disabled')</c> stays false (measured). Null means the attribute alone
    /// decides, which is also what a sheet authored with the attribute looks like.</summary>
    public bool? SheetDisabledState { get; set; }

    /// <summary>Whether the element's sheet is currently out of the cascade.</summary>
    public bool SheetDisabled => SheetDisabledState ?? HasAttribute("disabled");

    /// <summary>Counts the writes this element's <c>media</c> attribute has taken, whatever the
    /// text was before or after. A style or link sheet re-reads its medium on every one of them
    /// — including a write of the very text it already carried — because the attribute is what
    /// the sheet's own list mirrors (HTML §4.8.6), and a page that put the attribute back has to
    /// lose a list another script changed through <c>sheet.media</c> (measured: writing
    /// <c>mediaText</c> and then <c>setAttribute('media', …)</c> with the original value leaves
    /// the attribute's medium in force).</summary>
    public int MediaAttributeWrites { get; internal set; }

    /// <summary>Bring the sheet this element owns back in line with its <c>media</c> attribute.
    /// The list a script reads through <c>sheet.media</c> is the sheet's own, and the attribute is
    /// what seeds it, so the two have to agree the moment the attribute is written and not only
    /// once the next style pass has run (measured: <c>el.setAttribute('media', 'print')</c>
    /// followed on the next line by <c>sheet.media.mediaText</c> answers 'print'). An element with
    /// no sheet — anything that is not a style or a link, or one whose sheet has not been collected
    /// yet — has nothing to bring round; the recompute seeds whatever sheet it finds.</summary>
    private void SyncSheetMedium()
    {
        var sheet = AssociatedStyleSheet;
        if (sheet == null) return;
        sheet.MediaText = Acrux.Core.Css.MediaFeatureValue.Canonicalize(GetAttribute("media"));
    }

    public Dictionary<string, string> Style { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The text of the 'style' attribute <see cref="Style"/> was last mirrored from. It
    /// is kept on the element rather than on the CSSOM object that wrote it so that every reader —
    /// the block a script touches and the cascade that computes the styles — agrees about which
    /// block the map stands for (<see cref="Acrux.Core.Css.InlineStyleBlock"/>).</summary>
    internal string? StyleMirrorText;
    public Dictionary<string, string>? BeforeStyles { get; set; }
    public Dictionary<string, string>? AfterStyles { get; set; }
    /// <summary>Collected ::marker declarations (color/font of the generated marker).</summary>
    public Dictionary<string, string>? MarkerStyles { get; set; }
    /// <summary>Collected ::first-line declarations, merged with the box style at layout time.</summary>
    public Dictionary<string, string>? FirstLineStyles { get; set; }
    /// <summary>Collected ::first-letter declarations (CSS Pseudo-Elements 4 §3).</summary>
    public Dictionary<string, string>? FirstLetterStyles { get; set; }
    /// <summary>Collected ::selection declarations (CSS Pseudo-Elements 4 §4).</summary>
    public Dictionary<string, string>? SelectionStyles { get; set; }
    /// <summary>Collected ::placeholder declarations (CSS Selectors 4 §3.2).</summary>
    public Dictionary<string, string>? PlaceholderStyles { get; set; }

    /// <summary>Collected ::-webkit-scrollbar-* part styles (side-car).</summary>
    public ScrollbarStyles? ScrollbarCustom { get; set; }
    public bool HasGeneratedBefore { get; set; }
    public bool HasGeneratedAfter { get; set; }
    /// <summary>True for a box the engine materialized from a 'content' value
    /// (::before, ::after, a floated ::first-letter). It has no node in the author's DOM,
    /// so it can never be the target of a pointer event either — a hit inside it belongs
    /// to the element that declared it.</summary>
    public bool IsGeneratedPseudoElement { get; set; }
    /// <summary>Set when a floated ::first-letter box was materialized (CSS
    /// Pseudo-Elements 4 §3): the letter no longer belongs to the text run, so the
    /// inline ::first-letter slicing must not claim the character after it.</summary>
    public bool HasGeneratedFirstLetter { get; set; }
    public object? MarkerLayoutObject { get; set; }

    // ===== Common Attribute Shortcuts =====
    public string? Src => GetAttribute("src");
    public string? Href => GetAttribute("href");
    public string? StyleAttr => GetAttribute("style");
    public string? Alt => GetAttribute("alt");
    public string? Type => GetAttribute("type");

    public float IntrinsicWidth { get; set; }
    public float IntrinsicHeight { get; set; }

    // HTML §4.10.7.1: a control holds two values — the one the markup wrote, which the page reads as
    // 'defaultValue' and which the reset steps hand back, and the live one the page or the user wrote.
    // Writing the live value leaves the attribute alone (measured: after 'input.value = "x"' the
    // 'value' attribute still says what the tag said), and an unwritten control answers its attribute.
    private string? _value;
    private bool? _checked;

    public string? Value
    {
        get => _value ?? GetAttribute("value");
        set => _value = value;
    }

    /// <summary>The 'value' content attribute — what the control was given when it was written out.</summary>
    public string? DefaultValue
    {
        get => GetAttribute("value");
        set => SetAttribute("value", value);
    }

    /// <summary>Whether the control carries a value its page or user wrote rather than the markup's —
    /// the flag the reset steps clear and the form serialization checks.</summary>
    public bool HasDirtyValue => _value != null;

    internal void ResetValue() => _value = null;

    /// <summary>HTML §4.10.5: 'checked' is the state the user left the control in and 'defaultChecked'
    /// is the attribute, so the two answer separately for as long as the control is dirty. Checking a
    /// radio button unchecks the other radios in its group (HTML §4.10.5.1.2).</summary>
    public bool Checked
    {
        get => _checked ?? HasAttribute("checked");
        set
        {
            _checked = value;
            if (value) UncheckRadioGroup();
        }
    }

    /// <summary>HTML §4.10.5.1.2: a radio button is grouped by its name within its form (or its
    /// nearest form-associated ancestor), and checking one unchecks the others in that group.</summary>
    private void UncheckRadioGroup()
    {
        if (TagName != "INPUT" || InputType?.ToLowerInvariant() != "radio") return;
        var name = Name;
        if (string.IsNullOrEmpty(name)) return;
        // Walk the ancestor chain to the nearest form, falling back to the document when the
        // control is form-associated by attribute rather than by ancestry.
        var scope = (Node?)Closest("form") ?? OwnerDocument;
        if (scope != null) UncheckRadiosIn(scope, name, this);
    }

    private static void UncheckRadiosIn(Node scope, string name, Element? skip)
    {
        foreach (var child in scope.Children)
        {
            if (child is Element c)
            {
                if (c.TagName == "INPUT" &&
                    c.InputType?.ToLowerInvariant() == "radio" &&
                    c.GetAttribute("name") == name &&
                    !ReferenceEquals(c, skip))
                {
                    c._checked = false;
                }
                UncheckRadiosIn(c, name, skip);
            }
        }
    }

    public bool DefaultChecked
    {
        get => HasAttribute("checked");
        set
        {
            if (value) SetAttribute("checked", "");
            else RemoveAttribute("checked");
        }
    }

    internal void ResetChecked() => _checked = null;

    public string? Name => GetAttribute("name");
    public string? InputType => GetAttribute("type");
    public bool IsFormElement => TagName is "INPUT" or "TEXTAREA" or "SELECT" or "BUTTON";

    // True for controls that accept typed text: text-like <input> and <textarea>.
    public bool IsTextEditable =>
        TagName == "TEXTAREA" || (TagName == "INPUT" && InputType?.ToLowerInvariant() is
            null or "text" or "password" or "email" or "search" or "tel" or "url" or "number");

    public int SelectionStart { get; set; }
    public int SelectionEnd { get; set; }
    public bool IsFocused { get; set; }
    public bool IsHovered { get; set; }

    // ===== Shadow DOM =====
    public ShadowRoot? ShadowRoot => InternalState.ShadowRoot;
    public Element? AssignedSlot => Dom.ShadowRoot.FindAssignedSlot(this);

    /// <summary>HTML §4.11.4: a popover is showing between its show and hide steps — the state the
    /// ':popover-open' selector matches and the toggle methods refuse to cross twice.</summary>
    public bool IsPopoverShowing { get; set; }

    /// <summary>HTML §4.11.3: a dialog shown with showModal is modal until it closes — the state
    /// the ':modal' selector matches, distinct from a dialog merely shown into the document.</summary>
    public bool IsModal { get; set; }

    public ShadowRoot AttachShadow(ShadowRootInit init)
    {
        if (InternalState.ShadowRoot != null)
            throw new DOMException("Shadow root already exists", "NotSupportedError");

        var shadowRoot = new ShadowRoot(this, init.Mode, init.DelegatesFocus, init.SlotAssignment)
        {
            Clonable = init.Clonable,
            Serializable = init.Serializable
        };
        InternalState.ShadowRoot = shadowRoot;
        return shadowRoot;
    }

    // ===== Geometry =====
    public SKRect GetBoundingClientRect()
    {
        if (LayoutBox != null && LayoutBox.BorderBox.Width > 0 && LayoutBox.BorderBox.Height > 0)
            return LayoutBox.BorderBox;

        var rect = new SKRect(0, 0, 0, 0);
        bool first = true;

        if (LayoutBox?.LineRuns != null)
        {
            foreach (var run in LayoutBox.LineRuns)
            {
                if (run.Width > 0 || run.Height > 0)
                {
                    var runRect = new SKRect(run.X, 0, run.X + run.Width, run.Height);
                    rect = first ? runRect : SKRect.Union(rect, runRect);
                    first = false;
                }
            }
        }

        foreach (var child in Children.OfType<Element>())
        {
            var childRect = child.GetBoundingClientRect();
            if (childRect.Width > 0 || childRect.Height > 0)
            {
                rect = first ? childRect : SKRect.Union(rect, childRect);
                first = false;
            }
        }

        return rect;
    }

    public Element? OffsetParent
    {
        get
        {
            var parent = ParentElement;
            while (parent != null)
            {
                var pos = parent.ComputedStyle?.Position;
                if (pos != PositionType.Static ||
                    parent.TagName is "TD" or "TH" or "TABLE" or "BODY")
                    return parent;
                parent = parent.ParentElement;
            }
            return null;
        }
    }

    public float OffsetTop
    {
        get
        {
            if (LayoutBox == null) return 0;
            var myTop = LayoutBox.BorderBox.Top;
            var parentTop = OffsetParent?.LayoutBox?.BorderBox.Top ?? 0;
            return myTop - parentTop;
        }
    }

    public float OffsetLeft
    {
        get
        {
            if (LayoutBox == null) return 0;
            var myLeft = LayoutBox.BorderBox.Left;
            var parentLeft = OffsetParent?.LayoutBox?.BorderBox.Left ?? 0;
            return myLeft - parentLeft;
        }
    }

    public float OffsetWidth => LayoutBox?.BorderBox.Width ?? 0;
    public float OffsetHeight => LayoutBox?.BorderBox.Height ?? 0;
    public float ClientWidth => LayoutBox?.PaddingBox.Width ?? 0;
    public float ClientHeight => LayoutBox?.PaddingBox.Height ?? 0;
    public float ScrollWidth => Math.Max(ClientWidth, LayoutBox?.ContentBox.Width ?? 0);
    public float ScrollHeight => Math.Max(ClientHeight, LayoutBox?.ContentBox.Height ?? 0);

    // ===== HTML Children API =====
    public Element? FirstElementChild => Children.OfType<Element>().FirstOrDefault();
    public Element? LastElementChild => Children.OfType<Element>().LastOrDefault();
    public int ChildElementCount => Children.OfType<Element>().Count();
    public HtmlCollection ChildElements => new(Children.OfType<Element>().Cast<Element>().ToList());

    // ===== innerText =====
    public string? InnerText
    {
        get
        {
            var sb = new System.Text.StringBuilder();
            CollectInnerText(this, sb);
            return sb.ToString();
        }
        set
        {
            Children.Clear();
            if (value != null)
                AppendChild(new TextNode(value));
        }
    }

    // ===== outerHTML =====
    /// <summary>HTML §12.4.3.3: writing 'outerHTML' is a replacement rather than an edit. The markup is
    /// parsed with this element's parent as its context, what comes out is put where this element stood,
    /// and this element leaves. An element with no parent to take the place of — and the root of a
    /// document, whose parent is the document itself — is left exactly where it was.</summary>
    public string OuterHTML
    {
        get => Acrux.Core.JavaScript.ElementHost.Serialize(this);
        set
        {
            var parent = ParentNode;
            if (parent is null || parent is Document) return;
            var context = parent is Element host ? host.TagName : string.Empty;
            var made = JavaScript.HtmlParser.ParseFragment(value ?? string.Empty, context);
            foreach (var child in made)
                parent.InsertBefore(child, this);
            parent.RemoveChild(this);
        }
    }

    // ===== scrollIntoView / scrollTo / scrollBy =====

    /// <summary>
    /// Finds the nearest ancestor (or self) that is a scroll container.
    /// </summary>
    public Element? NearestScrollContainer()
    {
        var node = this;
        while (node != null)
        {
            var b = node.LayoutBox;
            if (b != null && b.IsScrollContainer) return node;
            node = node.ParentElement;
        }
        return null;
    }

    public void ScrollIntoView(bool alignToTop = true) =>
        ScrollIntoView(new ScrollIntoViewOptions { Block = alignToTop ? ScrollLogicalPosition.Start : ScrollLogicalPosition.End });

    public void ScrollIntoView(ScrollIntoViewOptions? options = null)
    {
        var box = LayoutBox;
        if (box == null) return;

        // Walk up to the nearest scroll container.
        Element? container = NearestScrollContainer();
        if (container == null) return;
        var cBox = container.LayoutBox;
        if (cBox == null) return;

        var opts = options ?? new ScrollIntoViewOptions();

        // Both boxes are already in absolute page coordinates (no scroll offset).
        float elemPageTop = box.BorderBox.Top;
        float containerContentTop = cBox.ContentBox.Top;
        float elemInContent = elemPageTop - containerContentTop;

        float target = opts.Block switch
        {
            ScrollLogicalPosition.End => elemInContent - cBox.ContentBox.Height + box.BorderBox.Height,
            ScrollLogicalPosition.Center => elemInContent - (cBox.ContentBox.Height - box.BorderBox.Height) / 2,
            _ => elemInContent, // Start / Nearest
        };

        float maxScroll = Math.Max(0, cBox.ScrollContentHeight - cBox.ContentBox.Height);
        target = Math.Clamp(target, 0, maxScroll);

        bool smooth = opts.Behavior == ScrollBehavior.Smooth
            || (opts.Behavior == ScrollBehavior.Auto
                && container.ComputedStyle?.ScrollBehavior == ScrollBehaviorType.Smooth);

        if (smooth)
        {
            cBox.TargetScrollY = target;
            cBox.IsSmoothScrollingY = true;
            cBox.ScrollVelY = 0;
            cBox.IsBouncingY = false;
        }
        else
        {
            cBox.ScrollY = target;
        }
    }

    public void ScrollTo(double x, double y) => ScrollTo(new ScrollToOptions { Left = x, Top = y });

    public void ScrollTo(ScrollToOptions? options = null)
    {
        if (options == null) return;
        var container = NearestScrollContainer();
        var cBox = container?.LayoutBox;
        if (cBox == null) return;

        float maxY = Math.Max(0, cBox.ScrollContentHeight - cBox.ContentBox.Height);
        float maxX = Math.Max(0, cBox.ScrollContentWidth - cBox.ContentBox.Width);
        float tx = Math.Clamp((float)options.Left, 0, maxX);
        float ty = Math.Clamp((float)options.Top, 0, maxY);

        if (options.Behavior == ScrollBehavior.Smooth)
        {
            cBox.TargetScrollX = tx;
            cBox.TargetScrollY = ty;
            cBox.IsSmoothScrollingX = true;
            cBox.IsSmoothScrollingY = true;
            cBox.ScrollVelX = 0;
            cBox.ScrollVelY = 0;
            cBox.IsBouncingX = false;
            cBox.IsBouncingY = false;
        }
        else
        {
            cBox.ScrollX = tx;
            cBox.ScrollY = ty;
        }
    }

    public void ScrollBy(double x, double y) => ScrollTo(new ScrollToOptions { Left = ScrollLeft + x, Top = ScrollTop + y });

    public void ScrollBy(ScrollToOptions? options = null)
    {
        if (options == null) return;
        ScrollTo(new ScrollToOptions { Left = ScrollLeft + options.Left, Top = ScrollTop + options.Top, Behavior = options.Behavior });
    }

    public float ScrollTop
    {
        get => LayoutBox?.ScrollY ?? 0;
        set { if (LayoutBox != null) LayoutBox.ScrollY = value; }
    }

    public float ScrollLeft
    {
        get => LayoutBox?.ScrollX ?? 0;
        set { if (LayoutBox != null) LayoutBox.ScrollX = value; }
    }

    // ===== checkVisibility =====
    public bool CheckVisibility(CheckVisibilityOptions? options = null) => true;

    // ===== part (CSS ::part()) =====
    public DOMTokenList Part => new(GetAttribute("part") ?? "");

    // ===== ARIA reflection =====
    public string? AriaHidden { get => GetAttribute("aria-hidden"); set => SetOrRemoveAttr("aria-hidden", value); }
    public string? AriaDisabled { get => GetAttribute("aria-disabled"); set => SetOrRemoveAttr("aria-disabled", value); }
    public string? AriaLabel { get => GetAttribute("aria-label"); set => SetOrRemoveAttr("aria-label", value); }
    public string? AriaPressed { get => GetAttribute("aria-pressed"); set => SetOrRemoveAttr("aria-pressed", value); }
    public string? AriaExpanded { get => GetAttribute("aria-expanded"); set => SetOrRemoveAttr("aria-expanded", value); }
    public string? AriaChecked { get => GetAttribute("aria-checked"); set => SetOrRemoveAttr("aria-checked", value); }
    public string? AriaCurrent { get => GetAttribute("aria-current"); set => SetOrRemoveAttr("aria-current", value); }
    public string? AriaDescribedBy { get => GetAttribute("aria-describedby"); set => SetOrRemoveAttr("aria-describedby", value); }
    public string? AriaLabelledBy { get => GetAttribute("aria-labelledby"); set => SetOrRemoveAttr("aria-labelledby", value); }
    public string? AriaOwns { get => GetAttribute("aria-owns"); set => SetOrRemoveAttr("aria-owns", value); }
    public string? AriaRelevant { get => GetAttribute("aria-relevant"); set => SetOrRemoveAttr("aria-relevant", value); }
    public string? AriaActiveDescendant { get => GetAttribute("aria-activedescendant"); set => SetOrRemoveAttr("aria-activedescendant", value); }
    public string? AriaAutoComplete { get => GetAttribute("aria-autocomplete"); set => SetOrRemoveAttr("aria-autocomplete", value); }
    public string? AriaBusy { get => GetAttribute("aria-busy"); set => SetOrRemoveAttr("aria-busy", value); }
    public string? AriaColCount { get => GetAttribute("aria-colcount"); set => SetOrRemoveAttr("aria-colcount", value); }
    public string? AriaColIndex { get => GetAttribute("aria-colindex"); set => SetOrRemoveAttr("aria-colindex", value); }
    public string? AriaColSpan { get => GetAttribute("aria-colspan"); set => SetOrRemoveAttr("aria-colspan", value); }
    public string? AriaControls { get => GetAttribute("aria-controls"); set => SetOrRemoveAttr("aria-controls", value); }
    public string? AriaDescription { get => GetAttribute("aria-description"); set => SetOrRemoveAttr("aria-description", value); }
    public string? AriaDetails { get => GetAttribute("aria-details"); set => SetOrRemoveAttr("aria-details", value); }
    public string? AriaDropEffect { get => GetAttribute("aria-dropeffect"); set => SetOrRemoveAttr("aria-dropeffect", value); }
    public string? AriaErrorMessage { get => GetAttribute("aria-errormessage"); set => SetOrRemoveAttr("aria-errormessage", value); }
    public string? AriaFlowTo { get => GetAttribute("aria-flowto"); set => SetOrRemoveAttr("aria-flowto", value); }
    public string? AriaGrabbed { get => GetAttribute("aria-grabbed"); set => SetOrRemoveAttr("aria-grabbed", value); }
    public string? AriaHasPopup { get => GetAttribute("aria-haspopup"); set => SetOrRemoveAttr("aria-haspopup", value); }
    public string? AriaInvalid { get => GetAttribute("aria-invalid"); set => SetOrRemoveAttr("aria-invalid", value); }
    public string? AriaKeyShortcuts { get => GetAttribute("aria-keyshortcuts"); set => SetOrRemoveAttr("aria-keyshortcuts", value); }
    public string? AriaLevel { get => GetAttribute("aria-level"); set => SetOrRemoveAttr("aria-level", value); }
    public string? AriaLive { get => GetAttribute("aria-live"); set => SetOrRemoveAttr("aria-live", value); }
    public string? AriaModal { get => GetAttribute("aria-modal"); set => SetOrRemoveAttr("aria-modal", value); }
    public string? AriaMultiLine { get => GetAttribute("aria-multiline"); set => SetOrRemoveAttr("aria-multiline", value); }
    public string? AriaMultiSelectable { get => GetAttribute("aria-multiselectable"); set => SetOrRemoveAttr("aria-multiselectable", value); }
    public string? AriaOrientation { get => GetAttribute("aria-orientation"); set => SetOrRemoveAttr("aria-orientation", value); }
    public string? AriaPlaceholder { get => GetAttribute("aria-placeholder"); set => SetOrRemoveAttr("aria-placeholder", value); }
    public string? AriaPosInSet { get => GetAttribute("aria-posinset"); set => SetOrRemoveAttr("aria-posinset", value); }
    public string? AriaReadOnly { get => GetAttribute("aria-readonly"); set => SetOrRemoveAttr("aria-readonly", value); }
    public string? AriaRequired { get => GetAttribute("aria-required"); set => SetOrRemoveAttr("aria-required", value); }
    public string? AriaRoleDescription { get => GetAttribute("aria-roledescription"); set => SetOrRemoveAttr("aria-roledescription", value); }
    public string? AriaRowCount { get => GetAttribute("aria-rowcount"); set => SetOrRemoveAttr("aria-rowcount", value); }
    public string? AriaRowIndex { get => GetAttribute("aria-rowindex"); set => SetOrRemoveAttr("aria-rowindex", value); }
    public string? AriaRowSpan { get => GetAttribute("aria-rowspan"); set => SetOrRemoveAttr("aria-rowspan", value); }
    public string? AriaSelected { get => GetAttribute("aria-selected"); set => SetOrRemoveAttr("aria-selected", value); }
    public string? AriaSetSize { get => GetAttribute("aria-setsize"); set => SetOrRemoveAttr("aria-setsize", value); }
    public string? AriaSort { get => GetAttribute("aria-sort"); set => SetOrRemoveAttr("aria-sort", value); }
    public string? AriaValueMax { get => GetAttribute("aria-valuemax"); set => SetOrRemoveAttr("aria-valuemax", value); }
    public string? AriaValueMin { get => GetAttribute("aria-valuemin"); set => SetOrRemoveAttr("aria-valuemin", value); }
    public string? AriaValueNow { get => GetAttribute("aria-valuenow"); set => SetOrRemoveAttr("aria-valuenow", value); }
    public string? AriaValueText { get => GetAttribute("aria-valuetext"); set => SetOrRemoveAttr("aria-valuetext", value); }

    private void SetOrRemoveAttr(string name, string? value)
    {
        if (value != null) SetAttribute(name, value);
        else RemoveAttribute(name);
    }

    // ===== Spec Methods =====
    public Element? Closest(string selector)
    {
        var el = this;
        while (el != null)
        {
            if (MatchesSelector(el, selector))
                return el;
            el = el.ParentElement;
        }
        return null;
    }

    public bool Matches(string selector)
    {
        return Css.CssSelectorMatcher.Matches(selector, this);
    }

    public void Prepend(params Node[] nodes)
    {
        for (int i = nodes.Length - 1; i >= 0; i--)
            InsertBefore(nodes[i], FirstChild);
    }

    public void Append(params Node[] nodes)
    {
        foreach (var node in nodes)
            AppendChild(node);
    }

    public void ReplaceChildren(params Node[] nodes)
        => ReplaceAllWith(nodes);

    public void Before(params Node[] nodes)
    {
        var parent = ParentNode;
        if (parent == null) return;
        foreach (var node in nodes)
            parent.InsertBefore(node, this);
    }

    public void After(params Node[] nodes)
    {
        var parent = ParentNode;
        if (parent == null) return;
        var next = NextSibling;
        foreach (var node in nodes)
            parent.InsertBefore(node, next);
    }

    public void ReplaceWith(params Node[] nodes)
    {
        var parent = ParentNode;
        if (parent == null) return;
        var next = NextSibling;
        Remove();
        foreach (var node in nodes)
            parent.InsertBefore(node, next);
    }

    /// <summary>DOM §4.2.4: the position is one of the four keywords of the 'Position' enumeration, and
    /// a page that names anything else is refused before the tree is touched — the reference names the
    /// method, the value it was given and the four keywords it accepts, in their capitalised spelling
    /// (measured: "is not one of 'beforeBegin', 'afterBegin', 'beforeEnd', or 'afterEnd'").</summary>
    internal static string AdjacentPosition(string methodName, string? position)
    {
        var lowered = (position ?? string.Empty).ToLowerInvariant();
        if (lowered is "beforebegin" or "afterbegin" or "beforeend" or "afterend") return lowered;
        throw new DOMException($"Failed to execute '{methodName}' on 'Element': The value provided "
            + $"('{position}') is not one of 'beforeBegin', 'afterBegin', 'beforeEnd', or 'afterEnd'.",
            "SyntaxError");
    }

    public void InsertAdjacentElement(string position, Element element)
    {
        switch (AdjacentPosition("insertAdjacentElement", position))
        {
            case "beforebegin":
                ParentNode?.InsertBefore(element, this);
                break;
            case "afterbegin":
                InsertBefore(element, FirstChild);
                break;
            case "beforeend":
                AppendChild(element);
                break;
            case "afterend":
                ParentNode?.InsertBefore(element, NextSibling);
                break;
        }
    }

    public void InsertAdjacentText(string position, string text)
    {
        var where = AdjacentPosition("insertAdjacentText", position);
        var textNode = new TextNode(text);
        switch (where)
        {
            case "beforebegin":
                ParentNode?.InsertBefore(textNode, this);
                break;
            case "afterbegin":
                InsertBefore(textNode, FirstChild);
                break;
            case "beforeend":
                AppendChild(textNode);
                break;
            case "afterend":
                ParentNode?.InsertBefore(textNode, NextSibling);
                break;
        }
    }

    public void InsertAdjacentHTML(string position, string text)
    {
        var where = AdjacentPosition("insertAdjacentHTML", position);
        var parsed = JavaScript.HtmlParser.ParseFragment(text, TagName);
        switch (where)
        {
            case "beforebegin":
                var parent = ParentNode;
                if (parent != null)
                    for (int i = parsed.Count - 1; i >= 0; i--)
                        parent.InsertBefore(parsed[i], this);
                break;
            case "afterbegin":
                for (int i = parsed.Count - 1; i >= 0; i--)
                    InsertBefore(parsed[i], FirstChild);
                break;
            case "beforeend":
                foreach (var node in parsed)
                    AppendChild(node);
                break;
            case "afterend":
                var parent2 = ParentNode;
                var next = NextSibling;
                if (parent2 != null)
                    foreach (var node in parsed)
                        parent2.InsertBefore(node, next);
                break;
        }
    }

    // ===== Hooks =====
    protected override void OnAttributeChanged(string name, string? oldValue, string? newValue)
    {
        base.OnAttributeChanged(name, oldValue, newValue);
        // HTML §4.3.7.1, DOM §4.3.11: what a slot has assigned can also change by attribute, not
        // only by the host's child list. A 'slot' write on a light child moves it between slots;
        // a 'name' write on a slot changes which children it captures. Both are the same
        // reassignment the child-list path fires for, so recompute here too.
        if (name == "slot")
        {
            Acrux.Core.Dom.SlotChangeTracker.NoteChildList(this);
        }
        else if (name == "name" && LocalName == "slot")
        {
            Acrux.Core.Dom.SlotChangeTracker.NoteSlotRenamed(this);
        }
    }

    // ===== Static helpers =====
    private static void CollectInnerText(Node node, System.Text.StringBuilder sb)
    {
        if (node is TextNode text)
        {
            sb.Append(text.Data);
        }
        else if (node is Element el)
        {
            var display = el.ComputedStyle?.Display;
            // HTML §4.4: 'innerText' reflects only what is rendered, so a 'display: none' subtree
            // contributes nothing at all (measured: 'hidden' inside display:none is not in innerText).
            if (display == DisplayType.None)
                return;
            if (display is DisplayType.Block or DisplayType.Flex or DisplayType.Grid or DisplayType.Table)
            {
                if (sb.Length > 0 && sb[^1] != '\n')
                    sb.Append('\n');
            }
            if (el.TagName == "BR")
                sb.Append('\n');
            else
            {
                foreach (var child in el.Children)
                    CollectInnerText(child, sb);
            }
        }
    }

    // The markup of a tree is written by one printer — 'ElementHost.Serialize' — which is the only place
    // §13.4's two escapers are spelled; a second printer here wrote the same tree a second way
    // ('<br />' for a void element, and no escape of the non-breaking space) until it was removed.

    // ===== Private =====
    private static bool MatchesSelector(Element el, string selector)
    {
        selector = selector.Trim();
        if (selector.StartsWith('#'))
            return el.Id == selector[1..];
        if (selector.StartsWith('.'))
            return el.HasClass(selector[1..]);
        return el.TagName.Equals(selector, StringComparison.OrdinalIgnoreCase);
    }
}
