using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading;
using Acrux.Core.Css;
using Acrux.Core.Dom;
using Acrux.Core.Dom.Html;

namespace Acrux.Core.JavaScript;

public partial class ElementHost : IDomPrototypeHost
{
    private readonly Element _element;
    private CssStyleDeclaration? _styleHost;
    private JsNodeList? _children;
    private JsNodeList? _childNodes;
    private NamedNodeMapHost? _attributes;
    private DomTokenListHost? _classList;
    private RelTokenListHost? _relList;
    /// <summary>One registered listener: the callback id plus the flags it was registered with. The
    /// capture flag is part of the listener's identity — the same function registered once as a capture
    /// listener and once as a bubble listener on the target runs in both legs (measured: two calls fire
    /// on a non-bubbling dispatch, one per registration).</summary>
    internal sealed class ListenerEntry
    {
        public int CallbackId;
        public bool Capture;
        public bool Once;
        public bool Passive;
    }

    private readonly Dictionary<string, List<ListenerEntry>> _eventCallbackIds = new();
    private readonly HashSet<int> _onceCallbacks = new();
    /// <summary>The listeners registered with an <c>{signal:}</c> option, by the token the script side
    /// handed back for that signal (DOM §2.7.7): the token is asked, once per dispatch, whether the
    /// controller behind it has aborted. Keyed by callback id — a signal is a property of the function,
    /// shared by both capture and bubble registrations of it.</summary>
    private readonly Dictionary<int, int> _listenerSignal = new();
    internal JavaScriptEngine? Engine { get; set; }

    public ElementHost(Element element)
    {
        _element = element;
        Engine = JavaScriptEngine.Current;
        JsIntegrationService.FixProto(this);
    }

    public Element NativeElement => _element;

    /// <summary>Style and layout have to be current before a synchronous geometry
    /// read answers, so each accessor below starts with this (see
    /// <see cref="JavaScriptEngine.FlushForRead"/>).</summary>
    private void FlushForRead() => (Engine ?? JavaScriptEngine.Current)?.FlushForRead();

    public string id
    {
        get => _element.Id ?? "";
        set => _element.Id = value;
    }

    public string className
    {
        get => _element.ClassName ?? "";
        set => _element.ClassName = value;
    }

    public string tagName => _element.TagName;

    public string nodeName => _element.NodeName;

    // The interface an element is read as belongs to its tag and its namespace (HTML §4.1): the page
    // asks 'input instanceof HTMLInputElement' and 'circle instanceof SVGElement', and the wrapper's
    // prototype is stamped from the name the chain ends with.
    public string __domType => InterfaceName;

    public string[] __domTypeChain
    {
        get
        {
            var name = InterfaceName;
            // The table stores the interfaces each one inherits from — the same line of descent the
            // constructor registration reads — and the chain a wrapper declares ends with the
            // interface itself, which is the level the prototype is taken from.
            if (Acrux.Core.Dom.Html.HtmlElementFactory.Interfaces.TryGetValue(name, out var bases))
            {
                var full = new string[bases.Length + 1];
                bases.CopyTo(full, 0);
                full[bases.Length] = name;
                return full;
            }
            return new[] { "Object", "EventTarget", "Node", "Element", name };
        }
    }

    /// <summary>What the page reads when it turns the element into a string: the interface its tag
    /// names, the same one the wrapper is stamped with (measured: 'String(span)' answers
    /// '[object HTMLSpanElement]').</summary>
    public override string ToString() => DomHostString.Tagged(this);

    private string InterfaceName
    {
        get
        {
            var ns = _element.NamespaceUri;
            if (ns == "http://www.w3.org/2000/svg")
                return _element.LocalName.Equals("svg", StringComparison.OrdinalIgnoreCase)
                    ? "SVGSVGElement" : "SVGElement";
            if (ns == "http://www.w3.org/1998/Math/MathML") return "MathMLElement";
            if (ns != null && ns != "http://www.w3.org/1999/xhtml") return "Element";
            // The name is folded: a tree that came from an XML parse carries the case it was written
            // with, and the interface is named in lowercase (HTML §4.1 — 'Child' is read as 'child',
            // which is no known tag, so the element is an HTMLUnknownElement either way).
            return Acrux.Core.Dom.Html.HtmlElementFactory.InterfaceNameFor(_element.LocalName.ToLowerInvariant());
        }
    }

    public string? textContent
    {
        get => GetTextContent();
        set
        {
            // Setting the text of an element is 'replace all' with one text node: the children that
            // leave and the text that comes in are a single record, not a removal per child followed
            // by an insertion (DOM §4.1, measured: one record of one added and the old count removed).
            _element.ReplaceAllWith(string.IsNullOrEmpty(value)
                ? Node.EmptyChildren
                : new Node[] { new TextNode(value) });
        }
    }

    public string? innerHTML
    {
        // HTML §4.12.3: a template's children live in its content fragment, and the fragment is what
        // 'innerHTML' reads back — the element itself keeps no rendered children (measured: writing
        // '<i>x</i>' into a fresh template answers 'innerHTML' as that same markup).
        get => _element is Acrux.Core.Dom.Html.HTMLTemplateElement template
            ? SerializeChildren(TemplateContent(template).ChildNodes)
            : BuildInnerHtml();
        set
        {
            if (string.IsNullOrEmpty(value))
            {
                _element.Children.Clear();
                return;
            }
            var parsed = HtmlParser.ParseFragment(value, _element.TagName);
            _element.Children.Clear();
            foreach (var child in parsed)
                _element.AppendChild(child);
            // The clear above bypasses RemoveChild, so the slot-change watcher has to be told about
            // the host's new child list here too (HTML §13.4 / DOM §4.3.11: a slot fires slotchange
            // when the nodes assigned to it change).
            Acrux.Core.Dom.SlotChangeTracker.NoteChildList(_element);
        }
    }

    /// <summary>HTML §12.4.3.3: 'getInnerHTML' reads back the element's shadow root when it has one
    /// — the serialisable-shadow-roots option makes the roots reachable — and otherwise the light
    /// children, the same serialisation 'innerHTML' gives.</summary>
    public string getInnerHTML()
    {
        var shadow = _element.ShadowRoot;
        if (shadow != null)
            return SerializeChildren(shadow.ChildNodes);
        return innerHTML ?? "";
    }

    /// <summary>HTML §12.4.3.3: 'outerHTML' is read as the element with its own tags around it, and
    /// written as a replacement of the element by the markup the page named — the work is the core
    /// element's, which knows the parent to put the new nodes in and the sibling to stand in front of.</summary>
    public string? outerHTML
    {
        get => BuildOuterHtml();
        set => _element.OuterHTML = value ?? string.Empty;
    }

    public CssStyleDeclaration style => _styleHost ??= new CssStyleDeclaration(_element);

    /// <summary>The CSSOM view of the sheet this element contributes (HTML §4.8.6). Only a
    /// <c>style</c>/<c>link</c> the style engine actually loaded owns one, and the list it
    /// exposes is the very one the cascade walks, so a rule inserted here is applied rather
    /// than merely remembered by the object the script is holding.</summary>
    public CssStyleSheetHost? sheet
    {
        get
        {
            // A style element only owns a sheet once the style engine has looked at it, so
            // the read forces the pending pass first — the same rule that makes
            // getComputedStyle and the geometry getters see the page's own changes. Without
            // it a script that appends a <style> and asks for its sheet in the next statement
            // gets nothing, because nothing has parsed it yet.
            FlushForRead();
            return _element.AssociatedStyleSheet == null
                ? null
                : CssStyleSheetHost.ViewOf(_element, WrapWithCache);
        }
    }

    /// <summary>The legacy 'media' IDL of a style and link element (HTML §4.8.6, §4.2.5): it is
    /// the attribute, so writing it changes which medium the sheet applies to on the next
    /// recompute. Any other element has no such member in the reference engine, and answers
    /// nothing here for it. The IDL type is a plain DOMString and not a nullable one, so a null
    /// written to it is the WORD 'null' and not the absence of a value — which is a media type
    /// nobody knows and therefore a sheet that never applies (measured:
    /// <c>style.media = null</c> leaves the attribute reading 'null' while
    /// <c>style.media = ''</c> leaves it present and empty, and an empty medium applies
    /// everywhere).</summary>
    public object? media
    {
        get => IsMediaElement(_element) ? _element.GetAttribute("media") ?? "" : null;
        set
        {
            if (!IsMediaElement(_element)) return;
            _element.SetAttribute("media", CssMediaListHost.DomString(value));
        }
    }

    private static bool IsMediaElement(Element element) =>
        string.Equals(element.TagName, "STYLE", StringComparison.OrdinalIgnoreCase)
        || string.Equals(element.TagName, "LINK", StringComparison.OrdinalIgnoreCase);

    // The control's 'value' — the live write for a text control, the chosen option for a select, the
    // number for a progress bar or meter — is with the rest of the form control interface in
    // ElementHost.Forms.cs.

    private string? SelectedOptionValue()
    {
        var chosen = SelectedOptionElements().FirstOrDefault();
        if (chosen == null) return "";
        var v = chosen.GetAttribute("value");
        return v ?? chosen.TextContent?.Trim();
    }

    public int selectionStart
    {
        get => _element.SelectionStart;
        set => _element.SelectionStart = value;
    }

    public int selectionEnd
    {
        get => _element.SelectionEnd;
        set => _element.SelectionEnd = value;
    }

    /// <summary>Static flavour used from static walks (form.reset). Same wrapping as the instance
    /// path, but it cannot seed a fresh host's Engine from this instance's own — there is none here —
    /// so it leaves that to the integration service, which already knows the running realm.</summary>
    private static ElementHost? WrapWithCacheStatic(Element? element)
    {
        if (element == null) return null;
        var engine = JavaScriptEngine.Current;
        if (engine?.IntegrationService != null)
            return engine.IntegrationService.WrapDomNode(element) as ElementHost;
        return new ElementHost(element);
    }

    private ElementHost? WrapWithCache(Element? element)
    {
        if (element == null) return null;
        var engine = JavaScriptEngine.Current ?? Engine;
        if (engine?.IntegrationService != null)
            return engine.IntegrationService.WrapDomNode(element) as ElementHost;
        var host = new ElementHost(element);
        if (host.Engine == null && Engine != null)
            host.Engine = Engine;
        return host;
    }

    public ElementHost? parentElement
    {
        get => WrapWithCache(_element.ParentElement);
    }

    /// <summary>DOM §4.1: a node's parent is whatever holds it — for the document element that is the
    /// Document itself and for a child of a fragment the fragment, and neither of those is an element,
    /// so the read cannot be borrowed from 'parentElement' the way it was.</summary>
    public object? parentNode => JsIntegrationService.WrapAny(_element.ParentNode);

    public object? previousElementSibling
    {
        get
        {
            var parent = _element.ParentElement;
            if (parent == null) return null;
            int idx = parent.Children.IndexOf(_element);
            for (int i = idx - 1; i >= 0; i--)
            {
                if (parent.Children[i] is Element e)
                    return WrapWithCache(e);
            }
            return null;
        }
    }

    public object? nextElementSibling
    {
        get
        {
            var parent = _element.ParentElement;
            if (parent == null) return null;
            int idx = parent.Children.IndexOf(_element);
            for (int i = idx + 1; i < parent.Children.Count; i++)
            {
                if (parent.Children[i] is Element e)
                    return WrapWithCache(e);
            }
            return null;
        }
    }

    public object? firstChild
    {
        get
        {
            var first = _element.Children.FirstOrDefault();
            return first != null ? WrapNode(first) : null;
        }
    }

    public object? lastChild
    {
        get
        {
            var last = _element.Children.LastOrDefault();
            return last != null ? WrapNode(last) : null;
        }
    }

    public object? previousSibling
    {
        get
        {
            var prev = _element.PreviousSibling;
            return prev != null ? WrapNode(prev) : null;
        }
    }

    public object? nextSibling
    {
        get
        {
            var next = _element.NextSibling;
            return next != null ? WrapNode(next) : null;
        }
    }

    // A live collection is one object per element for as long as the element lives (DOM §2.8);
    // the list re-reads the tree on every access, so caching the object costs no freshness.
    public JsNodeList children => _children ??= new JsNodeList(_element, Engine, null, "HTMLCollection");

    public int childElementCount => _element.Children.OfType<Element>().Count();

    public JsNodeList childNodes => _childNodes ??= new JsNodeList(_element, Engine, childNodes: true);

    public NamedNodeMapHost attributes => _attributes ??= new NamedNodeMapHost(_element);

    public string? getAttribute(string name) => _element.GetAttribute(name);

    public void setAttribute(string name, string value)
    {
        DomNames.RequireSettableAttributeName(name, "setAttribute", "Element");
        _element.SetAttribute(name, value);
    }

    public void removeAttribute(string name) => _element.RemoveAttribute(name);

    public bool hasAttribute(string name) => _element.HasAttribute(name);

    public bool hasChildNodes() => _element.Children.Count > 0;

    public object? closest(string selector)
    {
        CssSelectorMatcher.ParseForQuery(selector, "closest", "Element");
        for (var el = _element; el != null; el = el.ParentElement)
            if (CssSelectorMatcher.Matches(selector, el, _element))
                return WrapWithCache(el);
        return null;
    }

    public object? querySelector(string selector)
    {
        CssSelectorMatcher.ParseForQuery(selector, "querySelector", "Element");
        var result = CssSelectorMatcher.FirstDescendant(_element, selector, _element);
        return result != null ? WrapWithCache(result) : null;
    }

    public JsNodeList querySelectorAll(string selector)
    {
        CssSelectorMatcher.ParseForQuery(selector, "querySelectorAll", "Element");
        // DOM 4 §4.2.4: querySelectorAll answers a STATIC NodeList — the nodes matched at the
        // moment it ran, never re-walked (measured: a matching element added after the query does
        // not appear in it).
        var list = new List<Element>();
        CssSelectorMatcher.CollectDescendants(_element, selector, list, _element);
        return new JsNodeList(list.Cast<Node>().ToList(), Engine);
    }

    public JsHtmlCollection getElementsByTagName(string tagName) =>
        new JsHtmlCollection(_element, Engine, tagName);

    public JsHtmlCollection getElementsByClassName(string className) =>
        new JsHtmlCollection(_element, Engine, null, className);

    /// <summary>DOM §4.4.4: the namespaced lookup is the descendant walk narrowed by namespace and by
    /// local name, with '*' standing for anything in either place. Neither half is folded to lower
    /// case — the folding belongs to the element-name lookup, and here 'SPAN' finds nothing where
    /// 'span' finds the element (measured), and a null namespace is no namespace rather than any.</summary>
    public JsLiveElementList getElementsByTagNameNS(string? namespaceUri, string? localName) =>
        new(() => NamespacedUnder(_element, namespaceUri, localName, false));

    internal static List<Element> NamespacedUnder(Node root, string? namespaceUri, string? localName,
        bool includeRoot)
    {
        var found = new List<Element>();
        if (includeRoot && root is Element self && MatchesNames(self, namespaceUri, localName))
            found.Add(self);
        foreach (var child in root.Children)
        {
            // Only an element has a namespace and a local name to compare; a text or comment child is
            // stepped through and never matched (DOM §4.4.4).
            if (child is not Element element) continue;
            if (MatchesNames(element, namespaceUri, localName)) found.Add(element);
            found.AddRange(NamespacedUnder(element, namespaceUri, localName, false));
        }
        return found;
    }

    private static bool MatchesNames(Element element, string? namespaceUri, string? localName)
    {
        var ns = element.NamespaceUri ?? string.Empty;
        if (namespaceUri != "*" && namespaceUri != ns) return false;
        if (localName != "*" && localName != element.LocalName) return false;
        return true;
    }

    /// <summary>The DOM node a script-side wrapper stands for. A node reaches a mutation method
    /// as the host object the engine handed the page — an element, a text or comment node, or a
    /// document fragment — and each keeps its own CLR identity, so unwrapping here is what lets
    /// 'appendChild' accept a fragment or a text node rather than only an element.</summary>
    internal static Node? UnwrapNode(object? child) => child switch
    {
        ElementHost el => el.NativeElement,
        TextNodeWrapper t => t.NativeNode,
        CommentHost c => c.NativeNode,
        // A processing instruction and a doctype are nodes the page can make and put in the tree,
        // and a mutation method that met one had no case for it: the unwrap answered null and
        // 'appendChild' refused its own argument as not a node of this document.
        ProcessingInstructionHost pi => pi.NativeNode,
        DocumentTypeHost dt => dt.NativeNode,
        DocumentFragmentHost f => f.NativeFragment,
        // A document is a Node, and a page that hands one to a boundary or a traverser means the
        // document itself: 'range.selectNodeContents(document)', 'walker.root = document',
        // 'range.containsNode(document)' all answer it in the reference, and 'insertNode(document)'
        // is refused by its type, not by an argument that never arrived.
        DocumentHost d => d.NativeDocument,
        // An attribute is not a Node in the engine's type tree, but a page that hands one to a
        // comparison means its element: 'el.compareDocumentPosition(attr)' is CONTAINS|FOLLOWING and
        // 'attr.compareDocumentPosition(el)' is CONTAINED_BY|PRECEDING (§3.2.5, measured).
        AttributeHost a => (Acrux.Core.Dom.Node?)a.NativeOwner ?? (Acrux.Core.Dom.Node?)a.NativeDocument,
        Node n => n,
        _ => null,
    };

    /// <summary>DOM §4.4.1: the mutation methods take a node, and a page that hands one of them
    /// anything else is refused before the tree is touched — by a TypeError that names the operation,
    /// the interface and the position of the argument (measured: 'div.appendChild("x")' reads
    /// "Failed to execute 'appendChild' on 'Node': parameter 1 is not of type 'Node'."). The unwrap
    /// alone could not tell that argument from a node the engine simply did not recognise, so the
    /// refusal said NotFoundError and the page's 'try' caught the wrong thing.</summary>
    internal static Node NodeArgument(object? value, string operation, int position)
        => UnwrapNode(value) ?? throw new DOMException(
            $"Failed to execute '{operation}' on 'Node': parameter {position} is not of type 'Node'.",
            "TypeError");

    // Every mutation method answers the node the specification names: appendChild and
    // insertBefore give back the child that was inserted (the fragment, when a fragment was
    // handed in), removeChild and replaceChild give back the node that came away. The page's own
    // wrapper object is returned so identity holds ('x === node').
    public object? appendChild(object? child)
    {
        var node = NodeArgument(child, "appendChild", 1);
        if (node is DocumentFragment frag)
        {
            foreach (var moved in frag.Children.ToList())
                _element.AppendChild(moved);
            return child;
        }
        _element.AppendChild(node);
        return child;
    }

    /// <summary>DOM §5.5 (ParentNode): the children are replaced in one go — everything the element
    /// held leaves first, then each argument is inserted in the order it was written, with strings
    /// becoming text nodes and a fragment contributing its own children. The exchange is one mutation
    /// for the observer, not a removal per child.</summary>
    public void replaceChildren(params object?[] nodes)
    {
        var incoming = new List<Node>();
        foreach (var n in nodes) CollectChildNodes(n, incoming);
        _element.ReplaceAllWith(incoming);
    }

    /// <summary>The node list a 'children' mutation method works on: a string becomes a text node and a
    /// fragment contributes the children it holds rather than itself.</summary>
    internal static void CollectChildNodes(object? child, List<Node> into)
    {
        Node? node = child is string s ? new TextNode(s) : UnwrapNode(child);
        if (node == null) return;
        if (node is DocumentFragment frag)
        {
            foreach (var moved in frag.Children.ToList()) into.Add(moved);
            return;
        }
        into.Add(node);
    }

    /// <summary>Element.append(nodes…) inserts each argument at the end, accepting strings as text
    /// nodes and a fragment as its children (ParentNode mixin).</summary>
    public void append(params object?[] nodes)
    {
        var incoming = new List<Node>();
        foreach (var n in nodes) CollectChildNodes(n, incoming);
        foreach (var n in incoming) _element.AppendChild(n);
    }

    public void prepend(params object?[] nodes)
    {
        // Element.prepend(nodes…) puts the whole list at the front in the order the page gave it, which
        // is not the order a walk that inserts each argument before the current first child leaves
        // them: the list is flattened first — a fragment contributes its children in their own order —
        // and then laid down from its last member to its first, each before whoever holds the front
        // (ParentNode, §4.2.6).
        var incoming = new List<Node>();
        foreach (var n in nodes) CollectChildNodes(n, incoming);
        for (var i = incoming.Count - 1; i >= 0; i--)
            _element.InsertBefore(incoming[i], _element.Children.FirstOrDefault());
    }

    public object? insertBefore(object? newChild, object? refChild)
    {
        var node = NodeArgument(newChild, "insertBefore", 1);
        Node? refNode = refChild == null ? null : UnwrapNode(refChild);
        if (node is DocumentFragment frag)
        {
            foreach (var moved in frag.Children.ToList())
                _element.InsertBefore(moved, refNode);
            return newChild;
        }
        _element.InsertBefore(node, refNode);
        return newChild;
    }

    public object? removeChild(object? child)
    {
        var node = NodeArgument(child, "removeChild", 1);
        _element.RemoveChild(node);
        return child;
    }

    public object? replaceChild(object? newChild, object? oldChild)
    {
        var newNode = NodeArgument(newChild, "replaceChild", 1);
        var oldNode = NodeArgument(oldChild, "replaceChild", 2);
        if (newNode is DocumentFragment frag)
        {
            int idx = _element.Children.IndexOf(oldNode);
            if (idx >= 0)
            {
                var moved = frag.Children.ToList();
                _element.RemoveChild(oldNode);
                for (int i = 0; i < moved.Count; i++)
                    _element.InsertBefore(moved[i], idx + i < _element.Children.Count ? _element.Children[idx + i] : null);
            }
            return oldChild;
        }
        _element.ReplaceChild(newNode, oldNode);
        return oldChild;
    }

    public object cloneNode(bool deep = false)
    {
        // The element clones itself: a second cloner here had its own list of what travels, and it
        // left the namespace, the prefix, the namespace an attribute was set under and every comment
        // or processing instruction behind (DOM §4.6).
        var cloned = (Element)_element.CloneNode(deep);
        return WrapWithCache(cloned) ?? new ElementHost(cloned);
    }

    public bool contains(object? other)
    {
        // DOM §4.4.1: 'contains' is the ancestor question, so it is answered by walking up from
        // whatever node the page hands over — a text node is a descendant just as an element is, and
        // an only-element walk said false for 'div.contains(div.firstChild)' when that child was the
        // text the markup holds. Something that is not a node at all is refused before the walk
        // begins, and null is the one answer the interface gives back as false (measured).
        if (other is null) return false;
        // An attribute is a node and its owner is the element, but it is never one of that element's
        // children, so the ancestor question about it is always 'no' (DOM §4.4.1, measured:
        // 'div.contains(div.getAttributeNode("id"))' is false).
        if (other is AttributeHost) return false;
        var node = NodeArgument(other, "contains", 1);
        for (var current = node; current != null; current = current.ParentNode)
            if (ReferenceEquals(current, _element)) return true;
        return false;
    }

    /// <summary>DOM §2.7: the registration the dispatch walk reads. The three flags arrive as values
    /// rather than as the page's options dictionary, because a dictionary handed over from script keeps
    /// its booleans but loses the object it holds — and the abort signal has to be the very object the
    /// page passed, since it is what the listener is taken off when the signal fires. So the script side
    /// reads the dictionary, turns a live signal into a token, and calls this with what they amount to
    /// (measured: a listener whose signal aborted never hears the event, and one registered against an
    /// already-aborted signal is never registered at all).</summary>
    public void addEventListenerFlags(string type, object callback, bool useCapture, bool once,
        bool passive, int signalToken)
    {
        var engine = JavaScriptEngine.Current ?? Engine;
        if (engine == null) return;

        int cbId;
        var integration = engine.IntegrationService;
        if (integration != null)
        {
            // Try __g_store first (works for ClearScript, returns same ID for same JS function).
            // If it fails, use StoreJsFunction fallback (works for Jint).
            try
            {
                var result = integration.Facade.CallFunction("__g_store", callback);
                if (result is int id) cbId = id;
                else if (result is double d) cbId = (int)d;
                else if (result is long l) cbId = (int)l;
                else
                    cbId = integration.Facade.StoreJsFunction(callback);
            }
            catch
            {
                cbId = integration.Facade.StoreJsFunction(callback);
            }
        }
        else
        {
            cbId = engine.StoreCallbackRef(callback);
        }

        if (!_eventCallbackIds.TryGetValue(type, out var list))
        {
            list = new List<ListenerEntry>();
            _eventCallbackIds[type] = list;
        }
        // The same function may be registered twice against the same type — once as a capture
        // listener and once as a bubble listener — and each is its own listener. Only an exact
        // (callback, capture) match is a duplicate (measured: on the target, both fire).
        if (list.Any(e => e.CallbackId == cbId && e.Capture == useCapture))
            return;
        list.Add(new ListenerEntry
        {
            CallbackId = cbId,
            Capture = useCapture,
            Once = once,
            Passive = passive,
        });
        if (signalToken > 0) _listenerSignal[cbId] = signalToken;
        if (signalToken > 0) _listenerSignal[cbId] = signalToken;
    }

    public void removeEventListener(string type, object callback)
    {
        removeEventListener(type, callback, null);
    }

    /// <summary>DOM §2.7.4: one listener is taken out — the one whose function and capture flag match
    /// what the page hands over — and a listener that was never registered is simply nothing to do.
    /// The function is recognised by the id the script side keeps for it, so the same function is the
    /// same listener on both sides of the boundary; a JS wrapper object is not, and comparing those
    /// is what once made this clear the whole type instead of the one listener it was given.</summary>
    public void removeEventListener(string type, object callback, object? options)
    {
        var engine = JavaScriptEngine.Current ?? Engine;
        if (engine == null) return;
        if (!_eventCallbackIds.TryGetValue(type, out var list) || list.Count == 0) return;

        var capture = options switch
        {
            bool b => b,
            _ => ReadEngineOption(engine, options, "capture"),
        };
        var id = 0;
        var integration = engine.IntegrationService;
        try
        {
            var made = integration?.Facade.CallFunction("__g_store", callback);
            id = made switch
            {
                int i => i,
                double d => (int)d,
                long l => (int)l,
                _ => 0,
            };
        }
        catch
        {
            id = 0;
        }
        if (id <= 0) return;   // the function was never stored: there is nothing of ours to remove

        var doomed = list.Where(e => e.CallbackId == id && e.Capture == capture).ToList();
        foreach (var entry in doomed) list.Remove(entry);
        if (list.Count == 0) _eventCallbackIds.Remove(type);
    }

    private static int _optProbeCounter;

    /// <summary>Reads one boolean flag off a JS options object handed to a host method. The
    /// object carries no CLR members, so it is bound to a temporary global and the property is
    /// evaluated through the engine (DOM 4 §2.7 — the capture/once/passive dictionary).</summary>
    internal static bool ReadEngineOption(JavaScriptEngine? engine, object? options, string name)
    {
        if (engine == null || options == null) return false;
        var adapter = engine.Adapter;
        if (adapter == null) return false;
        var tmp = "__opt_probe_" + Interlocked.Increment(ref _optProbeCounter);
        try
        {
            adapter.EmbedHostObject(tmp, options);
            var v = adapter.Evaluate($"{tmp}.{name}");
            try { adapter.Execute($"delete {tmp};"); } catch { }
            return v switch
            {
                bool b => b,
                double d => d != 0,
                null => false,
                _ => !(v is string s ? s.Length == 0 || s == "false" : false)
            };
        }
        catch
        {
            try { adapter.Execute($"delete {tmp};"); } catch { }
            return false;
        }
    }

    public void click()
    {
        // HTML §4.11.4 / §4.10.6: the invoker's activation behavior is the click's default action —
        // it runs after the listeners, and a canceled click does not run it. The click event is
        // composed (UI Events §3.1), so it crosses a shadow boundary.
        var evt = new ScriptEvent("click", this) { composed = true };
        if (DispatchEvent(evt))
        {
            RunInvokerActivation();
            RunSummaryActivation();
        }
    }

    /// <summary>HTML §4.11.5.1: a summary click is the activation behavior of its details parent —
    /// it toggles the parent after the click's listeners heard it, through the script's toggle step.</summary>
    private void RunSummaryActivation()
    {
        var el = _element;
        if (el.LocalName != "summary") return;
        var engine = JavaScriptEngine.Current ?? Engine;
        var adapter = engine?.Adapter;
        if (adapter == null) return;
        var tmp = "__summary_probe_" + Interlocked.Increment(ref _optProbeCounter);
        try
        {
            adapter.EmbedHostObject(tmp, this);
            adapter.Evaluate("typeof __acruxSummaryActivate === 'function' && __acruxSummaryActivate("
                + tmp + ");");
        }
        catch { }
        finally
        {
            try { adapter.Execute("delete " + tmp + ";"); } catch { }
        }
    }

    private void RunInvokerActivation()
    {
        var el = _element;
        if (el.LocalName != "button" && el.LocalName != "input") return;
        if (el.GetAttribute("popovertarget") == null && el.GetAttribute("commandfor") == null) return;
        var engine = JavaScriptEngine.Current ?? Engine;
        var adapter = engine?.Adapter;
        if (adapter == null) return;
        var tmp = "__invoker_probe_" + Interlocked.Increment(ref _optProbeCounter);
        try
        {
            adapter.EmbedHostObject(tmp, this);
            adapter.Evaluate("typeof __acruxInvokerActivate === 'function' && __acruxInvokerActivate("
                + tmp + ");");
        }
        catch { }
        finally
        {
            try { adapter.Execute("delete " + tmp + ";"); } catch { }
        }
    }

    public void focus()
    {
        // HTML §6.6.1: focusing an element makes it the document's active element (the one
        // 'document.activeElement' answers) and marks it as the focused one — ':focus' and
        // ':focus-within' read that flag, so the previously focused element has to lose it here
        // or both would match after a programmatic focus() (measured in Chrome).
        var doc = _element.OwnerDocument;
        if (doc?.ActiveElement is { } previous && previous != _element)
            previous.IsFocused = false;
        _element.IsFocused = true;
        _element.OwnerDocument.ActiveElement = _element;
        DispatchEvent(new ScriptEvent("focus", this));
    }

    public void blur()
    {
        // HTML §6.6.1: blurring moves the active element back to the body and clears the focused
        // flag, so ':focus' and ':focus-within' stop matching (measured in Chrome).
        var doc = _element.OwnerDocument;
        _element.IsFocused = false;
        if (doc != null && doc.ActiveElement == _element && doc.Body != null)
            doc.ActiveElement = doc.Body;
        DispatchEvent(new ScriptEvent("blur", this));
    }

    public void scrollIntoView(bool alignToTop = true)
    {
        _element.ScrollIntoView(alignToTop);
    }

    /// <summary>ScrollIntoView with options object (behavior/block/inline).</summary>
    public void scrollIntoViewOptions(ScrollIntoViewOptions? options)
    {
        _element.ScrollIntoView(options);
    }

    // ── CSSOM View §6.3: the scroll members ───────────────────────────────────
    // Each one takes either the (x, y) pair or the single dictionary with 'left'/'top' (and the
    // 'behavior' the engine has no use for), and 'scrollBy' is the same operation read as a distance
    // from where the box is scrolled to now.
    public void scrollTo(object? x = null, object? y = null) => ScrollCore(x, y, relative: false);
    public void scrollBy(object? x = null, object? y = null) => ScrollCore(x, y, relative: true);
    public void scroll(object? x = null, object? y = null) => ScrollCore(x, y, relative: false);

    private void ScrollCore(object? x, object? y, bool relative)
    {
        var engine = JavaScriptEngine.Current ?? Engine;
        double left = 0, top = 0;
        // The dictionary form is told by the 'left'/'top' it carries; a number never has them.
        if (x != null && TryReadScrollOption(engine, x, "left", out var optionLeft))
        {
            left = optionLeft;
            top = TryReadScrollOption(engine, x, "top", out var optionTop) ? optionTop : 0;
        }
        else
        {
            left = ToDouble(x, 0);
            top = ToDouble(y, 0);
        }
        if (relative) { left += scrollLeft; top += scrollTop; }
        scrollLeft = left;
        scrollTop = top;
    }

    private static bool TryReadScrollOption(JavaScriptEngine? engine, object? options, string name, out double value)
    {
        value = 0;
        if (engine == null || options == null) return false;
        var adapter = engine.Adapter;
        if (adapter == null) return false;
        var tmp = "__scroll_probe_" + Interlocked.Increment(ref _optProbeCounter);
        try
        {
            adapter.EmbedHostObject(tmp, options);
            var v = adapter.Evaluate($"{tmp}.{name}");
            if (v is double d) { value = d; return true; }
            if (v is int i) { value = i; return true; }
            if (v is string s && double.TryParse(s, out var parsed)) { value = parsed; return true; }
            return false;
        }
        catch { return false; }
        finally
        {
            try { adapter.Execute($"delete {tmp};"); } catch { }
        }
    }

    private static double ToDouble(object? value, double fallback)
    {
        try
        {
            if (value == null) return fallback;
            var text = value.ToString() ?? "";
            return double.TryParse(text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;
        }
        catch { return fallback; }
    }

    /// <summary>DOM §4.3.11: the slot this element is assigned to — the first slot of its parent's
    /// shadow tree whose name matches the element's 'slot' attribute, or null outside a host.</summary>
    public object? assignedSlot => _element.AssignedSlot is { } slot
        ? JsIntegrationService.WrapAny(slot) : null;

    /// <summary>HTML §4.11.4: the showing state the popover methods keep — the script's state machine
    /// writes it here so the selector matcher and the methods read one state.</summary>
    public bool __popoverShowing
    {
        get => _element.IsPopoverShowing;
        set => _element.IsPopoverShowing = value;
    }

    /// <summary>HTML §4.11.3: whether this dialog was shown with showModal — the script's dialog
    /// methods write it so the ':modal' selector reads the state they set.</summary>
    public bool __isModal
    {
        get => _element.IsModal;
        set => _element.IsModal = value;
    }

    public DomRect getBoundingClientRect()
    {
        FlushForRead();
        var rect = LayoutRect();
        var (scrollX, scrollY) = AncestorScrollOf(ScrollBasisOf(_element));
        return new DomRect(rect.left - scrollX, rect.top - scrollY, rect.width, rect.height);
    }

    /// <summary>Where the element sits in the document, before any scroller above it has moved.
    /// CSSOM View 4: an inline element has no box of its own, and its rectangle is the union of
    /// the fragments it owns in the line boxes around it — a read that answered 0x0 made every
    /// script that measures text see an empty page.</summary>
    private (float left, float top, float width, float height) LayoutRect()
    {
        // 'display: contents' generates no box of its own, and unlike an inline element it has no
        // fragments either — its children are laid out as if they were the parent's own. The
        // reference engine answers an empty rectangle at the origin for it (measured), not the
        // union of the children it no longer wraps.
        if (_element.ComputedStyle?.Display == DisplayType.Contents)
            return (0, 0, 0, 0);
        var box = _element.LayoutBox;
        if (box != null)
        {
            // CSSOM View 4: the rectangle is the transformed border box's axis-aligned
            // bounding box, so a transformed element reports the box its transform maps
            // it to, not the untransformed one (measured: translate(20px,10px) shifts the
            // rect by (20,10), scale(1.5) grows it about its origin, rotate(45deg) gives
            // the rotated box its larger axis-aligned envelope).
            if (_element.ComputedStyle is { } style && style.HasAnyTransform)
            {
                var matrix = TransformMatrixOf(style, box);
                if (matrix != null)
                    return TransformedRect(box.BorderBox, matrix.Value);
            }
            return (box.BorderBox.Left, box.BorderBox.Top, box.BorderBox.Width, box.BorderBox.Height);
        }
        return Acrux.Core.Layout.InlineGeometry.TryGetBoundingRect(_element, out var union)
            ? (union.Left, union.Top, union.Width, union.Height)
            : (0, 0, 0, 0);
    }

    /// <summary>The matrix that maps the element's border box into its transformed place:
    /// the transform functions turned about the transform-origin (CSS Transforms 1 §4).
    /// Null when the element carries no transform, so the caller uses the raw box.</summary>
    private static SkiaSharp.SKMatrix? TransformMatrixOf(ComputedStyle style, LayoutBox box)
    {
        var transform = style.EffectiveTransform(box.BorderBox.Width, box.BorderBox.Height);
        if (string.IsNullOrWhiteSpace(transform) || transform == "none") return null;
        var operations = TransformParser.Parse(transform);
        if (operations == null || operations.Count == 0) return null;
        var (originX, originY) = TransformOriginOf(style.TransformOrigin, box.BorderBox);
        return TransformParser.ToMatrix(operations, originX, originY);
    }

    /// <summary>Resolve 'transform-origin' against the border box (CSS Transforms 1 §4):
    /// keywords name an edge or the middle, a percentage a share of the box's size, and a
    /// length a distance from the box's own start edge. Mirrors the paint pass so a
    /// script's measured rectangle lands where the element is painted.</summary>
    private static (float X, float Y) TransformOriginOf(string? origin, SkiaSharp.SKRect borderBox)
    {
        float left = borderBox.Left, top = borderBox.Top;
        float width = borderBox.Width, height = borderBox.Height;
        if (string.IsNullOrWhiteSpace(origin))
            return (left + width / 2f, top + height / 2f);
        var parts = origin.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // The trailing bare <length> is the z-offset a flat engine ignores.
        if (parts.Length >= 3 && IsLengthToken(parts[^1])) parts = parts[..^1];
        string? xToken = null, yToken = null;
        foreach (var part in parts)
        {
            switch (part.Trim().ToLowerInvariant())
            {
                case "left" or "right": xToken ??= part.Trim().ToLowerInvariant(); continue;
                case "top" or "bottom": yToken ??= part.Trim().ToLowerInvariant(); continue;
                case "center":
                    if (xToken == null) xToken = "center"; else yToken ??= "center";
                    continue;
            }
            if (xToken == null) xToken = part.Trim().ToLowerInvariant();
            else yToken ??= part.Trim().ToLowerInvariant();
        }
        float Resolve(string? token, float size, float offset)
        {
            switch (token)
            {
                case "left" or "top": return offset;
                case "right" or "bottom": return offset + size;
                case null or "center": return offset + size / 2f;
            }
            if (token!.EndsWith('%') && float.TryParse(token[..^1], NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var pct))
                return offset + size * pct / 100f;
            if (Acrux.Core.Dom.Length.TryParse(token, out var length))
                return offset + length.ToPixels(size, size, size, size);
            return offset + size / 2f;
        }
        return (Resolve(xToken, width, left), Resolve(yToken, height, top));
    }

    /// <summary>Whether a transform-origin token is a bare or unit-bearing <length>,
    /// as opposed to a keyword or percentage (the z-offset test).</summary>
    private static bool IsLengthToken(string token)
    {
        string text = token.Trim();
        if (text.Length == 0 || text.EndsWith('%')) return false;
        int unit = 0;
        while (unit < text.Length && (char.IsDigit(text[unit]) || text[unit] is '.' or '-' or '+'))
            unit++;
        if (unit == 0) return false;
        if (unit == text.Length) return true;
        return Acrux.Core.Dom.Length.TryParse(text, out _);
    }

    /// <summary>The axis-aligned bounding box of |rect| mapped through |matrix|: the four
    /// corners are transformed and their min/max taken (CSSOM View 4).</summary>
    private static (float left, float top, float width, float height) TransformedRect(
        SkiaSharp.SKRect rect, SkiaSharp.SKMatrix matrix)
    {
        var pts = new[]
        {
            matrix.MapPoint(rect.Left, rect.Top),
            matrix.MapPoint(rect.Right, rect.Top),
            matrix.MapPoint(rect.Right, rect.Bottom),
            matrix.MapPoint(rect.Left, rect.Bottom),
        };
        float minX = pts[0].X, maxX = pts[0].X, minY = pts[0].Y, maxY = pts[0].Y;
        foreach (var p in pts)
        {
            minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
            minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
        }
        return (minX, minY, maxX - minX, maxY - minY);
    }

    /// <summary>How far the scrollers above a box have moved it. The layout tree keeps the
    /// unscrolled positions and the paint pass shifts them on screen, so a client rectangle has to
    /// make the same shift (measured: a 400x300 box inside a scroller taken to (40, 25) reports
    /// its rectangle at (-40, -25) while its offsetTop stays 0).</summary>
    /// <summary>The box whose scroll chain moves an element: its own, or for an inline element the
    /// block whose line boxes hold its fragments.</summary>
    private static LayoutBox? ScrollBasisOf(Element element) =>
        element.LayoutBox ?? Acrux.Core.Layout.InlineGeometry.ContainingBlockOf(element);

    private static (float X, float Y) AncestorScrollOf(LayoutBox? box)
    {
        float x = 0, y = 0;
        for (var b = box?.Parent; b != null; b = b.Parent)
        {
            x += b.ScrollX;
            y += b.ScrollY;
        }
        return (x, y);
    }

    /// <summary>One rectangle per fragment: a box of its own answers one, an inline box answers
    /// one per line it is broken across (plus one for each atomic inline it contains), and a box
    /// that is not rendered answers none (CSSOM View 4).</summary>
    public object getClientRects() => new LiveListHost("DOMRectList", () => ClientRects().Cast<object>().ToArray());

    internal DomRect[] ClientRects()
    {
        FlushForRead();
        var box = _element.LayoutBox;
        var (scrollX, scrollY) = AncestorScrollOf(ScrollBasisOf(_element));
        if (box != null)
            return new[] { new DomRect(box.BorderBox.Left - scrollX,
                box.BorderBox.Top - scrollY, box.BorderBox.Width, box.BorderBox.Height) };
        var fragments = Acrux.Core.Layout.InlineGeometry.GetFragments(_element);
        var rects = new DomRect[fragments.Count];
        for (int i = 0; i < fragments.Count; i++)
            rects[i] = new DomRect(fragments[i].Left - scrollX, fragments[i].Top - scrollY,
                fragments[i].Width, fragments[i].Height);
        return rects;
    }

    // Layout dimension properties
    public float offsetWidth 
    {
        get 
        {
            FlushForRead();
            var box = _element.LayoutBox;
            if (box != null) return Round(box.BorderBox.Width);
            // An inline element's offset box is the union of its fragments (measured: a run
            // 24.02px wide reports 24).
            return Acrux.Core.Layout.InlineGeometry.TryGetBoundingRect(_element, out var union)
                ? Round(union.Width) : 0;
        }
    }

    public float offsetHeight 
    {
        get 
        {
            FlushForRead();
            var box = _element.LayoutBox;
            if (box != null) return Round(box.BorderBox.Height);
            return Acrux.Core.Layout.InlineGeometry.TryGetBoundingRect(_element, out var union)
                ? Round(union.Height) : 0;
        }
    }

    /// <summary>The reference engine reports these as integers, so a sub-pixel advance must not
    /// leak out of them. It rounds half upward rather than to even: a 102.5px border box reports
    /// 103, and a negative fraction moves toward positive infinity (measured both).</summary>
    private static float Round(float value) => (float)Math.Floor(value + 0.5f);

    public float clientWidth 
    {
        get 
        {
            FlushForRead();
            var box = _element.LayoutBox;
            if (box == null) return 0;
            // CSSOM View 1.5: the padding box, whatever of it the scrollbars take. The content box
            // alone is too small by the element's own padding (measured: a 118px box with a 2px
            // border and 7px padding reports 114, not 100).
            return Round(ClientSizeOf(box, widthAxis: true));
        }
    }

    public float clientHeight 
    {
        get 
        {
            FlushForRead();
            var box = _element.LayoutBox;
            if (box == null) return 0;
            return Round(ClientSizeOf(box, widthAxis: false));
        }
    }

    public float clientLeft
    {
        get
        {
            FlushForRead();
            var box = _element.LayoutBox;
            if (box == null) return 0;
            return Round(box.PaddingBox.Left - box.BorderBox.Left);
        }
    }

    public float clientTop
    {
        get
        {
            FlushForRead();
            var box = _element.LayoutBox;
            if (box == null) return 0;
            return Round(box.PaddingBox.Top - box.BorderBox.Top);
        }
    }

    /// <summary>The padding a laid-out box was given, which is what turns its content box back
    /// into the padding box <c>clientWidth</c> reports.</summary>
    private static (float Left, float Top, float Right, float Bottom) PaddingOfStatic(
        LayoutBox box, Element? fallbackOwner)
    {
        // Resolved the way the box itself was laid out — against the element's own font — so the
        // number a page reads back is the padding the box actually took.
        var style = box.Dimensions?.Style ?? fallbackOwner?.ComputedStyle;
        if (style == null) return (0, 0, 0, 0);
        float font = style.FontSize > 0 ? style.FontSize : 16;
        float Edge(Acrux.Core.Dom.Length? length)
        {
            if (length == null) return 0;
            float px = length.ToPixels(font, font, 0, 0);
            return float.IsNaN(px) || px < 0 ? 0 : px;
        }
        return (Edge(style.PaddingLeft), Edge(style.PaddingTop),
            Edge(style.PaddingRight), Edge(style.PaddingBottom));
    }

    public ElementHost offsetParent
    {
        get
        {
            // The walk tests each ancestor's computed position, so it has to see a styled tree:
            // reading offsetParent straight after an innerHTML assignment would otherwise stop at
            // a static parent whose style has not been resolved yet.
            FlushForRead();
            var op = _element.OffsetParent;
            if (op != null)
                return WrapWithCache(op);
            var doc = _element.OwnerDocument;
            if (doc?.Body != null)
                return WrapWithCache(doc.Body) ?? new ElementHost(doc.Body);
            if (doc?.DocumentElement != null)
                return WrapWithCache(doc.DocumentElement) ?? new ElementHost(doc.DocumentElement);
            return new ElementHost(_element);
        }
    }

    public float scrollWidth 
    {
        get 
        {
            FlushForRead();
            var box = _element.LayoutBox;
            if (box == null) return 0;
            // CSSOM View 1.6: the scrollable width, which is the content that overflows or the
            // client box, whichever is larger — never the content box alone.
            return Round(Math.Max(ClientSizeOf(box, widthAxis: true), box.ScrollContentWidth));
        }
    }

    public float scrollHeight 
    {
        get 
        {
            FlushForRead();
            var box = _element.LayoutBox;
            if (box == null) return 0;
            return Round(Math.Max(ClientSizeOf(box, widthAxis: false), box.ScrollContentHeight));
        }
    }

    private static float ClientSizeOf(LayoutBox box, bool widthAxis)
    {
        var pad = PaddingOfStatic(box, null);
        return widthAxis
            ? box.ContentBox.Width + pad.Left + pad.Right
            : box.ContentBox.Height + pad.Top + pad.Bottom;
    }

    public double scrollLeft
    {
        get { FlushForRead(); return _element.LayoutBox?.ScrollX ?? 0; }
        set
        {
            // CSSOM View §6.3.1: an element is only scrollable as far as its own overflow, so the
            // number the page asks for is clamped into [0, scrollWidth - clientWidth] and reads back
            // that way — a box with nothing to scroll stays at 0 (measured both).
            var box = _element.LayoutBox;
            if (box == null) return;
            var limit = Math.Max(0f, scrollWidth - clientWidth);
            box.ScrollX = (float)Math.Max(0, Math.Min(value, (double)limit));
        }
    }

    public double scrollTop
    {
        get { FlushForRead(); return _element.LayoutBox?.ScrollY ?? 0; }
        set
        {
            var box = _element.LayoutBox;
            if (box == null) return;
            var limit = Math.Max(0f, scrollHeight - clientHeight);
            box.ScrollY = (float)Math.Max(0, Math.Min(value, (double)limit));
        }
    }

    public float offsetTop 
    {
        get 
        {
            FlushForRead();
            return OffsetAxis(fromTop: true);
        }
    }

    public float offsetLeft 
    {
        get 
        {
            FlushForRead();
            return OffsetAxis(fromTop: false);
        }
    }

    /// <summary>CSSOM View 2.4: the offset is measured from the <b>padding edge</b> of the offset
    /// parent, not from the page origin — a box inside a positioned ancestor reports its place in
    /// that ancestor. The body and a missing offset parent stand for the initial containing block,
    /// which is not inset by the body's own border and padding (measured both: a span 20px into a
    /// body with a 5px border reports 20, while the same span inside a positioned div reports the
    /// distance from that div's padding edge).</summary>
    private float OffsetAxis(bool fromTop)
    {
        // The layout position, not the client one: scrolling an ancestor moves what is seen and
        // leaves the offset where it was (measured both).
        var rect = LayoutRect();
        var value = fromTop ? rect.top : rect.left;
        var parent = _element.OffsetParent;
        if (parent == null || parent.TagName is "BODY" or "HTML") return Round(value);
        var box = parent.LayoutBox;
        if (box == null) return Round(value);
        return Round(value - (fromTop ? box.PaddingBox.Top : box.PaddingBox.Left));
    }

    public object[] classListValues => _element.ClassList.Select(c => (object)c).ToArray();

    public DomTokenListHost classList => _classList ??= new(this);

    public bool classList_contains(string className) => _element.HasClass(className);

    public void classList_add(string className)
    {
        var current = _element.ClassName ?? "";
        var parts = current.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (!parts.Contains(className))
        {
            parts.Add(className);
            _element.ClassName = string.Join(" ", parts);
        }
    }

    public void classList_remove(string className)
    {
        var current = _element.ClassName ?? "";
        var parts = current.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        parts.Remove(className);
        _element.ClassName = string.Join(" ", parts);
    }

    public bool classList_toggle(string className)
    {
        if (_element.HasClass(className))
        {
            classList_remove(className);
            return false;
        }
        classList_add(className);
        return true;
    }

    public string? classList_item(int index)
    {
        var classes = _element.ClassList.ToList();
        return index >= 0 && index < classes.Count ? classes[index] : null;
    }

    public string? getAttributeNS(string? ns, string name) => _element.GetAttributeNS(ns, name);

    public void setAttributeNS(string? ns, string name, string value)
    {
        DomNames.RequireQualifiedName(name, "setAttributeNS", "Element", element: false);
        _element.SetAttributeNS(ns, name, value);
    }

    public void removeAttributeNS(string? ns, string name) => _element.RemoveAttributeNS(ns, name);

    public object? dispatchEvent(object evt)
    {
        ScriptEvent? scriptEvt = evt as ScriptEvent;
        if (scriptEvt == null)
        {
            if (evt is Dom.Event domEvt)
            {
                scriptEvt = new ScriptEvent(domEvt.Type, this)
                {
                    bubbles = domEvt.Bubbles,
                    cancelable = domEvt.Cancelable,
                    detail = (domEvt is Dom.CustomEvent ce) ? ce.Detail : null,
                    composed = domEvt.Composed,
                };
            }
            else
            {
                // Handle JS event objects (e.g. from V8/ClearScript) that didn't unwrap
                try
                {
                    var engine = JavaScriptEngine.Current ?? Engine;
                    if (engine?.Adapter != null)
                    {
                        var adapter = engine.Adapter;
                        var tmp = $"__tmp_dispatch_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
                        try
                        {
                            adapter.EmbedHostObject(tmp, evt);
                            var type = adapter.Evaluate($"{tmp}.type") as string;
                            if (!string.IsNullOrEmpty(type))
                            {
                                scriptEvt = new ScriptEvent(type, this);
                                var bubbles = adapter.Evaluate($"{tmp}.bubbles");
                                if (bubbles is bool b) scriptEvt.bubbles = b;
                                var cancelable = adapter.Evaluate($"{tmp}.cancelable");
                                if (cancelable is bool c) scriptEvt.cancelable = c;
                                var detail = adapter.Evaluate($"{tmp}.detail");
                                if (detail != null) scriptEvt.detail = detail;
                            }
                            adapter.Execute($"delete {tmp};");
                        }
                        catch
                        {
                            try { adapter.Execute($"delete {tmp};"); } catch { }
                        }
                    }
                }
                catch { }
            }
        }
        if (scriptEvt == null) return false;
        DispatchEvent(scriptEvt);
        return !scriptEvt.defaultPrevented;
    }

    /// <summary>DOM §2.5: a dispatch walks the path — the capture leg from the outermost ancestor in,
    /// the listeners on the target itself, then the bubble back out — and the document closes the chain.
    /// The node whose listeners are running is the event's 'currentTarget' while they run, and the leg
    /// the walk is on is what 'eventPhase' reports (§2.3.5). A listener registered for the capture phase
    /// is picked up only on the way in and one registered without it only on the way out, which is what
    /// makes a page write down 'body-cap, d-cap, s-at-target, d-bubble, body-bubble' (measured).</summary>
    internal bool DispatchEvent(ScriptEvent evt)
    {
        if (string.IsNullOrEmpty(evt.type)) return true;

        // DOM §2.12: an event that is already on its way is refused before the walk begins — a listener
        // that sends the very event it is hearing would otherwise nest one walk inside the next.
        if (evt.Dispatching)
            throw new DOMException("Failed to execute 'dispatchEvent' on 'EventTarget': The event has "
                + "already been dispatched.", "InvalidStateError");

        var engine = JavaScriptEngine.Current ?? Engine;
        evt.BeginDispatch();

        // DOM §2.12: the walk is one list of nodes, innermost first, and it is the list the event
        // carries as its path (§2.9.9) — the same answer for every listener of one dispatch. A shadow
        // root stands in it between its own children and the host that hides them, and it is an
        // EventTarget in its own right, so its listeners are heard on both legs (§3.4). An event that
        // is not composed ends at that root: the host and everything beyond it are outside the tree the
        // event was sent in, which is what the flag is for. From a host up, the event reports the HOST
        // as its target, because a page outside the tree is not shown what is inside it.
        // Pointer Events §5.2.1: a script-dispatched pointerdown makes the pointer active and a
        // pointerup / pointercancel ends it — the same active set setPointerCapture gates on. The
        // script path does not run through the core EventTarget.DispatchEvent, so the lifecycle hook
        // runs here too (the pointer id a page built the event with is what capture then keys on).
        if (evt.type is "pointerdown" or "pointerup" or "pointercancel")
            PointerCapture.NotePointerEvent(evt.type, evt.pointerId);

        var walk = new List<object> { this };
        var reported = new List<object?> { null };
        var walked = _element;
        object? outerTarget = null;
        var reachesDocument = false;
        while (true)
        {
            var parent = walked.ParentElement;
            if (parent is not null)
            {
                walk.Add(WrapWithCache(parent) ?? new ElementHost(parent));
                reported.Add(outerTarget);
                walked = parent;
                continue;
            }
            if (walked.Parent is Core.Dom.ShadowRoot shadow && shadow.Host is { } shadowHost)
            {
                // The root is still inside the tree, so it sees the node the walk was sent to.
                walk.Add(JsIntegrationService.WrapAny(shadow) ?? new ShadowRootHost(shadow));
                reported.Add(null);
                if (!evt.composed) break;
                var host = WrapWithCache(shadowHost) ?? new ElementHost(shadowHost);
                walk.Add(host);
                outerTarget = host;
                reported.Add(outerTarget);
                walked = shadowHost;
                continue;
            }
            reachesDocument = walked.Parent is Core.Dom.Document;
            break;
        }

        evt.target = this;
        // The document closes the element list. Its own listeners — and the window's, which share the
        // document's bag — are run by the two document legs below rather than by the two loops, because
        // asking them twice would hear them twice (§2.5).
        var asked = walk.Count;
        var documentHost = engine?.DocumentHost;
        if (reachesDocument && documentHost != null)
        {
            walk.Add(documentHost);
            reported.Add(outerTarget);
        }
        // The path goes over before the first listener runs, and the window is put on it by the script
        // side, which is the only place that object lives (§2.9.9, §2.12).
        evt.CarryPath(engine, walk, reachesDocument);

        if (reachesDocument && documentHost != null)
        {
            try
            {
                evt.target = outerTarget ?? this;
                evt.eventPhase = 1;
                evt.currentTarget = documentHost;
                documentHost.DispatchCapturePhase(evt);
            }
            catch { }
        }

        for (var i = asked - 1; i >= 1; i--)
        {
            if (evt.PropagationStopped || evt.ImmediateStopped) break;
            evt.target = reported[i] ?? this;
            evt.currentTarget = walk[i];
            // The leg the walk is on is what 'eventPhase' reports for every node it asks, whether or not
            // that node has a listener of its own to run (§2.3.5).
            evt.eventPhase = 1;
            if (walk[i] is ElementHost ancestor) ancestor.InvokeListeners(evt, 1, engine);
            else if (walk[i] is DocumentFragmentHost root) root.InvokeNodeListeners(evt, 1);
        }
        evt.target = this;
        evt.currentTarget = this;
        evt.eventPhase = 2;
        if (!evt.PropagationStopped && !evt.ImmediateStopped) InvokeListeners(evt, 2, engine);

        if (evt.bubbles && !evt.PropagationStopped && !evt.ImmediateStopped)
        {
            for (var i = 1; i < asked; i++)
            {
                if (evt.PropagationStopped || evt.ImmediateStopped) break;
                evt.target = reported[i] ?? this;
                evt.currentTarget = walk[i];
                evt.eventPhase = 3;
                if (walk[i] is ElementHost ancestor) ancestor.InvokeListeners(evt, 3, engine);
                else if (walk[i] is DocumentFragmentHost root) root.InvokeNodeListeners(evt, 3);
            }
            if (!evt.PropagationStopped && !evt.ImmediateStopped && reachesDocument
                && documentHost != null)
            {
                try
                {
                    evt.target = outerTarget ?? this;
                    evt.eventPhase = 3;
                    evt.currentTarget = documentHost;
                    documentHost.DispatchDocumentTail(evt);
                }
                catch { }
            }
        }

        // The walk is over: the event keeps no path, no target and no phase for whoever reads it next.
        evt.CarryPath(engine, null);
        evt.EndDispatch();

        return !evt.defaultPrevented;
    }

    /// <summary>Runs the listeners this node holds for the event's type in one leg of the walk (DOM
    /// §2.9): leg 1 is the capture path, leg 2 the target — where both kinds of listener run, in the
    /// order they were registered — and leg 3 the bubble back out.</summary>
    private void InvokeListeners(ScriptEvent evt, int phase, JavaScriptEngine? engine)
    {
        if (engine == null) return;
        if (_eventCallbackIds.TryGetValue(evt.type, out var cbIds))
        {
            // §2.9: the walk runs the capture listeners on the way in and the rest on the way out. At
            // the target itself both kinds run, but the capture listeners come first regardless of the
            // order they were registered in — the registration order only orders listeners of the same
            // kind (measured: a bubble listener registered before a capture one still runs after it).
            // §2.9: the walk runs the capture listeners on the way in and the rest on the way out. At
            // the target itself both kinds run, but every capture listener comes before every bubble
            // listener regardless of registration order, and listeners of the same kind keep the order
            // they were put down in (measured: bub,cap,bub answers cap,bub1,bub2 and
            // cap,bub,cap answers cap1,cap2,bub — a stable partition by the capture flag, not a plain
            // registration order).
            var order = (phase == 2
                ? cbIds.OrderByDescending(e => e.Capture).ToList()
                : cbIds.ToList());
            foreach (var entry in order)
            {
                if (evt.ImmediateStopped) break;
                var cbId = entry.CallbackId;
                var capture = entry.Capture;
                if ((phase == 1 && !capture) || (phase == 3 && capture)) continue;
                if (_listenerSignal.TryGetValue(cbId, out var token) && SignalAborted(engine, token))
                {
                    cbIds.Remove(entry);
                    continue;
                }
                try
                {
                    evt.currentTarget = this;
                    evt.eventPhase = phase;
                    evt.InPassiveListener = entry.Passive;
                    var svc = engine.IntegrationService;
                    if (svc != null)
                        svc.Facade.InvokeJsFunction(cbId, evt);
                    else
                        engine.InvokeCallbackWith(cbId, evt);
                }
                catch { }
                finally
                {
                    evt.InPassiveListener = false;
                }
                // A 'once' listener removes itself after its first call, leaving the other
                // listeners on the same event untouched (DOM 4 §2.8).
                if (entry.Once)
                {
                    cbIds.Remove(entry);
                    engine.RemoveCallback(cbId);
                }
            }
        }
        RunInlineHandler(evt, engine, phase);
    }

    /// <summary>Asks the script side, by the token it handed back at registration, whether the signal a
    /// listener was registered against has aborted since (DOM §2.7.7).</summary>

    internal static bool SignalAborted(JavaScriptEngine engine, int token)
    {
        var bridge = engine.Adapter;
        if (bridge == null) return false;
        try
        {
            var made = bridge.Evaluate($"__acruxSignalAborted({token.ToString(System.Globalization.CultureInfo.InvariantCulture)})");
            return made switch
            {
                bool b => b, double d => d != 0, long l => l != 0, int i => i != 0, _ => false
            };
        }
        catch { return false; }
    }

    /// <summary>The 'on-type' attribute the markup carries is a listener of the element it sits on, so
    /// it runs in the same legs a script's listener does and never on the way in (§2.7.3).</summary>
    private void RunInlineHandler(ScriptEvent evt, JavaScriptEngine engine, int phase)
    {
        if (phase == 1) return;
        var attr = _element.GetAttribute("on" + evt.type);
        if (string.IsNullOrEmpty(attr)) return;
        try { engine.Evaluate(attr); }
        catch { }
    }

    internal IEnumerable<ElementHost> GetChildHosts() =>
        _element.Children.OfType<Element>().Select(e => WrapWithCache(e) ?? new ElementHost(e));

    private string GetTextContent()
    {
        var sb = new System.Text.StringBuilder();
        CollectText(_element, sb);
        return sb.ToString();
    }

    private static void CollectText(Node node, System.Text.StringBuilder sb)
    {
        if (node is TextNode tn)
            sb.Append(tn.TextContent);
        foreach (var child in node.Children)
            CollectText(child, sb);
    }

    private string BuildInnerHtml() => SerializeChildren(_element.Children);

    /// <summary>The markup of a list of nodes — the children of an element, or of the fragment a
    /// template or a shadow root keeps — through the one serialiser every path shares.</summary>
    private static string SerializeChildren(System.Collections.Generic.IReadOnlyList<Node> children)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var child in children)
            SerializeNode(child, sb);
        return sb.ToString();
    }

    private string BuildOuterHtml()
    {
        var sb = new System.Text.StringBuilder();
        SerializeNode(_element, sb);
        return sb.ToString();
    }

    /// <summary>The engine's one markup printer, handed to anything that has a node to write out — the
    /// host's 'outerHTML', the core element's own, a fragment's children. Two printers of one tree are two
    /// answers to one question, and the second one had been drifting (§13.4).</summary>
    internal static string Serialize(Node node)
    {
        var sb = new System.Text.StringBuilder();
        SerializeNode(node, sb);
        return sb.ToString();
    }

    private static readonly HashSet<string> VoidElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "area","base","br","col","embed","hr","img","input","link","meta","param","source","track","wbr"
    };

    internal static void SerializeNode(Node node, System.Text.StringBuilder sb)
    {
        if (node is TextNode tn)
        {
            // HTML §13.4: the text of a node is written through the text escaper, unless it belongs to
            // the two elements whose children are markup rather than words — a script's body and a
            // style's rules come back exactly as they were put in.
            sb.Append(IsRawTextParent(tn.ParentNode) ? tn.Data ?? "" : EscapeText(tn.Data ?? ""));
        }
        else if (node is CommentNode cn)
        {
            sb.Append("<!--").Append(cn.Data).Append("-->");
        }
        else if (node is Element el)
        {
            // DOM §12.5: the serialiser writes the element's qualified name as it stands. The folding
            // an HTML name went through happened when the document was parsed, and a tree that came
            // from an XML parse keeps the case it was written with (measured: an XML '<Child>'
            // serialises as '<Child>').
            var name = el.QualifiedName;
            sb.Append('<').Append(name);
            foreach (var attr in el.Attributes)
            {
                // HTML §13.4: every attribute is written as name="value" — an empty value still gets
                // its quotes, so 'hidden' serialises as hidden="" and not as the bare name (measured).
                sb.Append(' ').Append(attr.Key)
                    .Append("=\"").Append(EscapeAttribute(attr.Key, attr.Value ?? "")).Append('"');
            }
            // A void element has no content and closes at its start tag, so it must not grow a
            // spurious end tag the way 'br'/'img' did before.
            if (VoidElements.Contains(el.TagName))
            {
                sb.Append('>');
                return;
            }
            sb.Append('>');
            foreach (var child in el.Children)
                SerializeNode(child, sb);
            sb.Append("</").Append(name).Append('>');
        }
    }

    /// <summary>§13.4: the two elements whose child text is written without escaping, because their
    /// children are the script's text and the stylesheet's rules rather than markup.</summary>
    private static bool IsRawTextParent(Node? parent) => parent is Element owner
        && (string.Equals(owner.TagName, "script", StringComparison.OrdinalIgnoreCase)
            || string.Equals(owner.TagName, "style", StringComparison.OrdinalIgnoreCase));

    /// <summary>§13.4, "escape a text node": the four characters text cannot carry raw — the ampersand,
    /// the two angle brackets, and the one non-breaking space a parser is free to collapse. Everything
    /// else is written as itself, which is why an accented letter reaches the markup unescaped where the
    /// general encoder turned it into a numeric reference.</summary>
    private static string EscapeText(string data)
    {
        var made = new System.Text.StringBuilder(data.Length + 8);
        for (var i = 0; i < data.Length; i++)
        {
            var c = data[i];
            if (c == '&') made.Append("&amp;");
            else if (c == '<') made.Append("&lt;");
            else if (c == '>') made.Append("&gt;");
            else if (c == '\u00A0') made.Append("&nbsp;");
            else made.Append(c);
        }
        return made.ToString();
    }

    /// <summary>§13.4, "escape an attribute value": the delimiter and the quote that holds the value —
    /// but not the angle brackets, which a quoted value may carry — and the non-breaking space; the
    /// characters the attribute production refuses outright are written as numeric references. Inside a
    /// 'style' the three whitespace controls are named references too, because the declaration parser
    /// their value comes back through is not the one that wrote it.</summary>
    private static string EscapeAttribute(string name, string data)
    {
        var style = string.Equals(name, "style", StringComparison.OrdinalIgnoreCase);
        var made = new System.Text.StringBuilder(data.Length + 8);
        for (var i = 0; i < data.Length; i++)
        {
            var c = data[i];
            if (c == '&') made.Append("&amp;");
            else if (c == '"') made.Append("&quot;");
            else if (c == '\u00A0') made.Append("&nbsp;");
            else if (style && c == '\n') made.Append("&#10;");
            else if (style && c == '\r') made.Append("&#13;");
            else if (style && c == '\t') made.Append("&#9;");
            else if (RefusedInAttributeValue(c)) made.Append("&#").Append((int)c).Append(';');
            else made.Append(c);
        }
        return made.ToString();
    }

    /// <summary>The characters an attribute value may not hold: the control characters other than the
    /// four whitespace ones the production allows, DEL and the C1 run, and the non-characters.</summary>
    private static bool RefusedInAttributeValue(char c) =>
        (c < '\u0020' && c is not ('\t' or '\n' or '\r' or '\f'))
        || (c >= '\u007F' && c <= '\u009F')
        || c == '\uFFFE' || c == '\uFFFF'
        || (c >= '\uFDD0' && c <= '\uFDEF');

    private static List<Element> GetElementsByTagNameInternal(Element root, string tagName)
    {
        tagName = tagName.ToUpperInvariant();
        var result = new List<Element>();
        foreach (var child in root.Children.OfType<Element>())
        {
            if (child.TagName == tagName)
                result.Add(child);
            result.AddRange(GetElementsByTagNameInternal(child, tagName));
        }
        return result;
    }

    private static List<Element> GetElementsByClassNameInternal(Element root, string className)
    {
        var result = new List<Element>();
        foreach (var child in root.Children.OfType<Element>())
        {
            if (child.HasClass(className))
                result.Add(child);
            result.AddRange(GetElementsByClassNameInternal(child, className));
        }
        return result;
    }

    private object WrapNode(Node node) => JsIntegrationService.WrapAny(node)!;

    // 'getClientRects()' is the real list above; the name is kept off the stub that used to
    // answer 1 for every element, which made '.length' look right and '[0]' undefined.

    public bool hasAttributes() => _element.Attributes.Count > 0;

    // DOM 4 §5.3.1: the names of every attribute currently set, as a list.
    public string[] getAttributeNames()
    {
        var names = new string[_element.Attributes.Count];
        int i = 0;
        foreach (var a in _element.Attributes) names[i++] = a.Key;
        return names;
    }

    public ElementHost? firstElementChild
    {
        get
        {
            foreach (var child in _element.Children)
            {
                if (child is Element el) return WrapWithCache(el);
            }
            return null;
        }
    }

    public ElementHost? lastElementChild
    {
        get
        {
            Element? last = null;
            foreach (var child in _element.Children)
            {
                if (child is Element el) last = el;
            }
            return last != null ? WrapWithCache(last) : null;
        }
    }

    // An element made without a namespace has none to answer — only an element the parser or
    // createElement gave the HTML namespace carries one (DOM §4.2.1, measured:
    // 'createElementNS(null, "foo-bar").namespaceURI' is null, not the HTML one).
    public string? namespaceURI => _element.NamespaceUri;

    public string? prefix => _element.Prefix;

    // The two halves of the qualified name, as the element was made: 'svg:circle' is prefix 'svg' and
    // local name 'circle', while a name written with a colon but no namespace — 'x:y' from
    // 'setAttribute' — is one name, not two (§4.2.1).
    public string localName => _element.LocalName;

    // HTML §2.7.3: a node's base URL is the document's base URL — the 'href' of the first 'base'
    // element in the document, or the document URL itself when the page declared none.
    public string baseURI => NodeBaseUri.For(_element);

    public bool isConnected => _element.IsConnected;

    // Node.ownerDocument is the document the node lives in — the same object the page holds as
    // 'document', not a second wrapper for it. A node the parser never stamped with an owner
    // still belongs to the document the script is running in.
    public object? ownerDocument
    {
        get => JsIntegrationService.WrapAny(_element.OwnerDocument)
               ?? JavaScriptEngine.Current?.IntegrationService?.Document;
    }

    public bool matches(string selector)
    {
        // ':scope' inside an element's own query is that element, so 'el.matches(":scope")' is true
        // while 'el.querySelectorAll(":scope")' finds nothing (measured).
        CssSelectorMatcher.ParseForQuery(selector, "matches", "Element");
        return CssSelectorMatcher.Matches(selector, _element, _element);
    }

    public void insertAdjacentHTML(string position, string text)
    {
        // The position is judged before anything is parsed or moved (DOM §4.2.4, measured).
        var where = Element.AdjacentPosition("insertAdjacentHTML", position);
        var parsed = HtmlParser.ParseFragment(text, _element.TagName);
        switch (where)
        {
            case "beforebegin":
                var parent = _element.ParentElement;
                parent?.InsertBefore(parsed[0], _element);
                break;
            case "afterbegin":
                for (int i = parsed.Count - 1; i >= 0; i--)
                    _element.InsertBefore(parsed[i], _element.Children.FirstOrDefault());
                break;
            case "beforeend":
                foreach (var node in parsed)
                    _element.AppendChild(node);
                break;
            case "afterend":
                var parent2 = _element.ParentElement;
                var next = _element.NextSibling;
                foreach (var node in parsed)
                    parent2?.InsertBefore(node, next);
                break;
        }
    }

    public void insertAdjacentText(string position, string text)
    {
        InsertAt(Element.AdjacentPosition("insertAdjacentText", position), new TextNode(text ?? ""), asText: true);
    }

    /// <summary>Element.insertAdjacentElement(position, element) (DOM 4 §5.5): puts the given node
    /// at one of the four positions and answers the node, or null when the node could not move.</summary>
    public object? insertAdjacentElement(string position, object? element)
    {
        var where = Element.AdjacentPosition("insertAdjacentElement", position);
        var node = UnwrapNode(element);
        if (node == null) return null;
        InsertAt(where, node, asText: false);
        return element;
    }

    private void InsertAt(string position, Node node, bool asText)
    {
        switch (position)
        {
            case "beforebegin":
                _element.Parent?.InsertBefore(node, _element);
                break;
            case "afterbegin":
                _element.InsertBefore(node, _element.Children.FirstOrDefault());
                break;
            case "beforeend":
                _element.AppendChild(node);
                break;
            case "afterend":
                _element.Parent?.InsertBefore(node, _element.NextSibling);
                break;
        }
    }

    /// <summary>ChildNode.remove (§5.5) takes this node out of whatever holds it — a parent that is a
    /// document or a fragment counts, not only a parent element. On a select the same name takes an
    /// index instead, and the option at that place is what leaves the list (HTML §4.10.9).</summary>
    public void remove(object? index = null)
    {
        if (index != null && _element.TagName.Equals("SELECT", StringComparison.OrdinalIgnoreCase))
        {
            var options = _element.Children.OfType<Element>().ToList();
            var at = ToInt(index, -1);
            if (at >= 0 && at < options.Count) _element.RemoveChild(options[at]);
            return;
        }
        (_element.ParentNode as Node)?.RemoveChild(_element);
    }

    private static int ToInt(object? value, int fallback)
    {
        try
        {
            if (value == null) return fallback;
            var text = value.ToString() ?? "";
            return int.TryParse(text, out var parsed) ? parsed : fallback;
        }
        catch { return fallback; }
    }

    // ParentNode/ChildNode mixin (DOM 4 §5.5). 'replaceWith' takes the place of this node,
    // 'before'/'after' insert beside it, and each accepts strings (as text nodes), a fragment
    // (as its children), or plain nodes — the old ElementHost-only forms silently dropped text.
    public void replaceWith(params object?[] nodes)
    {
        var parent = _element.Parent;
        if (parent == null) return;
        var refNode = _element.NextSibling;
        parent.RemoveChild(_element);
        foreach (var n in nodes) InsertBeside(parent, n, refNode);
    }

    public void before(params object?[] nodes)
    {
        var parent = _element.Parent;
        if (parent == null) return;
        foreach (var n in nodes) InsertBeside(parent, n, _element);
    }

    public void after(params object?[] nodes)
    {
        var parent = _element.Parent;
        if (parent == null) return;
        var refNode = _element.NextSibling;
        foreach (var n in nodes) InsertBeside(parent, n, refNode);
    }

    private static void InsertBeside(Node parent, object? child, Node? refNode)
    {
        Node? node = child is string s ? new TextNode(s) : UnwrapNode(child);
        if (node == null) return;
        if (node is DocumentFragment frag)
        {
            foreach (var moved in frag.Children.ToList())
                parent.InsertBefore(moved, refNode);
            return;
        }
        parent.InsertBefore(node, refNode);
    }

    public bool hasAttributeNS(string? ns, string name)
    {
        return _element.HasAttributeNS(ns, name);
    }

    // 'dataset' (DOMStringMap) is answered by a JS accessor installed on the element prototypes in
    // the setup script, which returns a live Proxy over the 'data-*' attributes. The host carries
    // no 'dataset' member on purpose: a CLR property is resolved ahead of that prototype accessor
    // and would take 'delete el.dataset.x' back down to a no-op.

    public string dir
    {
        get => _element.GetAttribute("dir") ?? "";
        set => _element.SetAttribute("dir", value ?? "");
    }

    public string? lang
    {
        get => _element.GetAttribute("lang");
        set => _element.SetAttribute("lang", value);
    }

    public string? title
    {
        get => _element.GetAttribute("title");
        set => _element.SetAttribute("title", value);
    }

    public bool hidden
    {
        get => _element.GetAttribute("hidden") != null;
        set
        {
            if (value) _element.SetAttribute("hidden", "");
            else _element.RemoveAttribute("hidden");
        }
    }

    public string? contentEditable
    {
        get => _element.GetAttribute("contenteditable") ?? "inherit";
        set
        {
            if (value == "true" || value == "") _element.SetAttribute("contenteditable", "true");
            else if (value == "false") _element.SetAttribute("contenteditable", "false");
            else if (value == "inherit") _element.RemoveAttribute("contenteditable");
        }
    }

    public bool isContentEditable => _element.GetAttribute("contenteditable") == "true";

    public bool draggable
    {
        get => _element.GetAttribute("draggable") == "true";
        set => _element.SetAttribute("draggable", value ? "true" : "false");
    }

    /// <summary>HTML §7.4: the access key the markup carried. A reflected DOMString answers the empty
    /// string when the attribute is not there (measured), and the label the platform would show for it
    /// is the interface's own read, which this engine has no key to name.</summary>
    public string accessKey
    {
        get => _element.GetAttribute("accesskey") ?? "";
        set => _element.SetAttribute("accesskey", value ?? "");
    }

    public string accessKeyLabel => "";

    public int tabIndex
    {
        get => int.TryParse(_element.GetAttribute("tabindex"), out var i) ? i : 0;
        set => _element.SetAttribute("tabindex", value.ToString());
    }

    /// <summary>HTML §4.4.5: the shadow-part list is the token list of the 'part' attribute, and like
    /// 'sandbox' it declares no supported tokens of its own.</summary>
    public RelTokenListHost part => new(this, "part");

    /// <summary>HTML §4.12.5: the 'slot' attribute reflected. A reflected string reads as the empty
    /// string when the attribute is not there (measured), not as nothing at all.</summary>
    public string slot
    {
        get => _element.GetAttribute("slot") ?? "";
        set => _element.SetAttribute("slot", value ?? "");
    }

    /// <summary>HTML §6.2.4: the spellcheck state is inherited, and the default with nothing written
    /// anywhere above the element is true (measured: a plain div answers 'spellcheck' true). Writing it
    /// puts the attribute on the element itself, which is what the read then answers.</summary>
    public bool spellcheck
    {
        get
        {
            for (Acrux.Core.Dom.Node? node = _element; node != null; node = node.ParentElement)
            {
                var written = (node as Element)?.GetAttribute("spellcheck");
                if (written == null) continue;
                return !written.Equals("false", StringComparison.OrdinalIgnoreCase);
            }
            return true;
        }
        set => _element.SetAttribute("spellcheck", value ? "true" : "false");
    }

    /// <summary>HTML §5.5.2: the translate state is an enumerated yes/no attribute, absent meaning
    /// inherit from the parent (and true at the root). The IDL attribute is boolean: reading gives
    /// false only when the attribute is explicitly 'no'; writing puts 'yes' or 'no' on the element.</summary>
    public bool translate
    {
        get => _element.GetAttribute("translate") != "no";
        set => _element.SetAttribute("translate", value ? "yes" : "no");
    }

    // 'attachShadow' and 'shadowRoot' live with the shadow tree in ElementHost.Tables.cs.

    public int nodeType => 1;

    public string? nodeValue { get; set; }

    /// <summary>DOM §4.2.4: the attribute is put in with the empty value and taken off again, and the
    /// answer is whether it is there now. The second argument takes the toggling out of it: a present
    /// value puts the attribute in or leaves it there, an absent one takes it out or leaves it off. A
    /// name that could not be an attribute is refused before anything changes (measured: the sentence
    /// names the value it was given).</summary>
    public bool toggleAttribute(string name)
    {
        DomNames.RequireSettableAttributeName(name, "toggleAttribute", "Element");
        if (_element.HasAttribute(name))
        {
            _element.RemoveAttribute(name);
            return false;
        }
        _element.SetAttribute(name, "");
        return true;
    }

    public bool toggleAttribute(string name, object? force)
    {
        DomNames.RequireSettableAttributeName(name, "toggleAttribute", "Element");
        if (RangeHost.Truthy(force))
        {
            if (!_element.HasAttribute(name)) _element.SetAttribute(name, "");
            return true;
        }
        if (_element.HasAttribute(name)) _element.RemoveAttribute(name);
        return false;
    }

    public object? getAttributeNode(string name)
    {
        // The Attr an element answers is live and one-per-name: reading it twice gives the same
        // object, and writing through 'attr.value' writes the attribute.
        return _element.HasAttribute(name) ? AttributeHost.For(_element, name) : null;
    }

    public object? getAttributeNodeNS(string? ns, string name)
    {
        // The attribute for a namespace and a local name is the very object the map answers for it,
        // so 'getAttributeNodeNS(ns, "y") === attributes.getNamedItem("x:y")' holds (§4.3.6).
        var stored = _element.FindAttributeName(ns, name);
        return stored == null ? null : getAttributeNode(stored);
    }

    public object? setAttributeNode(object attr)
        => SetAttributeOn(_element, attr);

    public object? setAttributeNodeNS(object attr) => setAttributeNode(attr);

    /// <summary>DOM §4.3.4: the attribute becomes the element's own and the one it replaces is
    /// handed back. Both the element and its NamedNodeMap run through here, so the two ways of
    /// putting an Attr on cannot drift apart.</summary>
    internal static object? SetAttributeOn(Element element, object attr)
    {
        if (attr is not AttributeHost host)
            throw new DOMException("parameter 1 is not of type 'Attr'.", "TypeError");
        // An attribute that belongs to another element has to be taken off that element first;
        // the spec refuses the call instead of moving it behind the page's back.
        if (host.ownerElement != null && !ReferenceEquals(host.NativeOwner, element))
            throw new DOMException("The attribute is in use on another element.", "InvalidModificationError");
        var previous = element.HasAttribute(host.name) ? AttributeHost.For(element, host.name) : null;
        if (ReferenceEquals(previous, host)) return host;
        // The attribute that is taken off has to be detached before the new value goes on: its own
        // 'value' is read off the element, so writing first would hand the page an old attribute
        // holding the new value (§4.3.4).
        if (previous != null) AttributeHost.Release(previous);
        // The namespace the attribute carries goes on with it, so the element keeps answering
        // 'getAttributeNS' by the local name (§4.3.6).
        element.SetAttributeNS(host.namespaceURI, host.name, host.value ?? "");
        AttributeHost.Attach(element, host);
        return previous;
    }

    public object? removeAttributeNode(object attr)
    {
        if (attr is not AttributeHost host)
            throw new DOMException("parameter 1 is not of type 'Attr'.", "TypeError");
        if (!ReferenceEquals(host.NativeOwner, _element) || !host.IsAttached)
            throw new DOMException("The attribute is not an attribute of the element.", "NotFoundError");
        // The value is read while the attribute is still on the element: the Attr the page gets
        // back keeps the value it had, which is what the removal hands over (§4.3.6).
        AttributeHost.Release(host);
        _element.RemoveAttribute(host.name);
        return host;
    }

    public void normalize() => _element.Normalize();

    // The tree walk normalize() runs is the core's own (§3.3.6): it asks each child whether its data is
    // empty and whether the text node before it is also a text node, and a CDATA section is asked
    // neither — a second walk written here only drifted from the rules the core kept.

    // The three namespace helpers live with the table and URL reflections in ElementHost.Tables.cs,
    // where they read the declarations the ancestry carries (DOM §5.4).

    public bool isEqualNode(object? other)
    {
        // DOM §4.4: isEqualNode compares the node type, name, value, every attribute (by name→value,
        // order-independent) and the whole subtree — not just the tag name (measured: two <p> with
        // different text, or the same tag with a different attribute value, are NOT equal).
        return _element.IsEqualNode(ElementHost.UnwrapNode(other));
    }

    public bool isSameNode(object? other)
    {
        if (other is ElementHost host)
            return _element == host.NativeElement;
        return false;
    }

    public int compareDocumentPosition(object? other) => NodePositionOf(_element, UnwrapNode(other));

    /// <summary>DOM 4 §4.4.1: the bitmask describing the other node's position relative to this one
    /// (disconnected / preceding / following / contains / contained-by). The document-order half is
    /// found by walking both nodes' ancestor paths from the root and comparing the first position
    /// where they differ — the pair that never shared a tree reads as disconnected. A document answers
    /// it the same way an element does, so this is the one implementation both hosts use.</summary>
    internal static int NodePositionOf(Node self, Node? other)
    {
        if (other == null) return 0;
        if (ReferenceEquals(other, self)) return 0;
        const int Disconnected = 1, Preceding = 2, Following = 4, Contains = 8, ContainedBy = 16;
        const int ImplementationSpecific = 32;
        var mine = PathToRoot(self);
        var theirs = PathToRoot(other);
        int result = 0;
        if (mine.Count > 0 && theirs.Count > 0 && !ReferenceEquals(mine[0], theirs[0]))
        {
            // DOM §4.2.1: a pair from different trees is disconnected, and the reference adds the
            // implementation-specific bit plus one half of the order — the node that has a document to
            // itself reads as following the one that has none (measured: a node of the page against a
            // detached element is 37, the detached element answering about that node is 35, and two
            // detached elements read 37 either way).
            result |= Disconnected | ImplementationSpecific
                | (RootIsDocument(mine) || !RootIsDocument(theirs) ? Following : Preceding);
        }
        // DOM §4.4.1: containment carries its half of document order with it — a node that holds the
        // other comes before it, so the pair reads 20 (CONTAINED_BY|FOLLOWING) from the ancestor and
        // 10 (CONTAINS|PRECEDING) from the descendant (measured).
        if (theirs.Contains(self)) result |= ContainedBy | Following;
        if (mine.Contains(other)) result |= Contains | Preceding;
        if ((result & (Disconnected | Contains | ContainedBy)) == 0)
        {
            int n = Math.Min(mine.Count, theirs.Count);
            for (int i = 0; i < n; i++)
            {
                if (ReferenceEquals(mine[i], theirs[i])) continue;
                var parent = mine[i].Parent;
                if (parent != null)
                {
                    int ia = parent.Children.IndexOf(mine[i]);
                    int ib = parent.Children.IndexOf(theirs[i]);
                    result |= (ia < ib) ? Following : Preceding;
                }
                break;
            }
        }
        return result;
    }

    /// <summary>Whether the chain of parents ends at a document — that is, whether the node is in a
    /// tree at all rather than sitting on its own.</summary>
    // The chain is root first, so the head of it is the tree the node belongs to.
    private static bool RootIsDocument(List<Node> path)
        => path.Count > 0 && path[0] is Document;

    private static List<Node> PathToRoot(Node node)
    {
        var list = new List<Node>();
        for (var n = node; n != null; n = n.Parent) list.Add(n);
        list.Reverse();
        return list;
    }

    public object? getRootNode() => GetRootNodeCore(null);
    public object? getRootNode(object? options) => GetRootNodeCore(options);

    private object? GetRootNodeCore(object? options)
    {
        // DOM §4.2.1: the root of the tree the node lives in — the Document for a mounted node, the
        // shadow root for a node inside a shadow tree, the top-most ancestor for a detached one. With
        // 'composed' the shadow boundaries are crossed, which is the other root the interface names.
        var engine = JavaScriptEngine.Current ?? Engine;
        var composed = false;
        if (options != null)
        {
            var flag = ReadEngineOption(engine, options, "composed");
            composed = flag;
        }
        Node current = composed ? _element.ShadowIncludingRoot() : _element.GetRootNode();
        if (current is Document doc)
            return engine?.DocumentHost ?? (object)new DocumentHost(doc);
        if (current is ShadowRoot shadow)
            return JsIntegrationService.WrapAny(shadow);
        if (current is Element el)
            return engine?.IntegrationService?.WrapDomNode(el) as ElementHost ?? new ElementHost(el);
        return current;
    }

    public void setPointerCapture(int pointerId)
    {
        // Pointer Events §5.2.1: capture only sticks if the pointer is active (a pointerdown has
        // been seen for that id); an unknown pointer is a NotFoundError, and a valid one is the
        // element the pointer's events retarget to until release or pointerup.
        if (!PointerCapture.IsActive(pointerId))
            throw new DOMException(
                $"Failed to execute 'setPointerCapture' on 'Element': There is no active pointer with id {pointerId}.",
                "NotFoundError");
        PointerCapture.Set(_element, pointerId);
    }

    public void releasePointerCapture(int pointerId)
    {
        // §5.2.2: releasing an unknown pointer is a NotFoundError; releasing a captured one drops it.
        if (!PointerCapture.IsActive(pointerId))
            throw new DOMException(
                $"Failed to execute 'releasePointerCapture' on 'Element': There is no active pointer with id {pointerId}.",
                "NotFoundError");
        PointerCapture.Release(_element, pointerId);
    }

    public bool hasPointerCapture(int pointerId) => PointerCapture.Has(_element, pointerId);

    /// <summary>The 'type' the interface answers is a different reflection per family (HTML §4.10.5,
    /// §4.10.6, §4.10.9): an input reads its attribute and defaults to 'text', a button defaults to
    /// 'submit', a select derives its word from 'multiple' and never reads an attribute, and a
    /// textarea or an option answers the family's own name. The other families — link, script, style,
    /// source, track — answer the attribute the page wrote, which is the MIME hint they carry.</summary>
    public string? type
    {
        get
        {
            var tag = _element.TagName;
            var written = _element.GetAttribute("type");
            if (tag.Equals("SELECT", StringComparison.OrdinalIgnoreCase))
                return multiple ? "select-multiple" : "select-one";
            if (tag.Equals("TEXTAREA", StringComparison.OrdinalIgnoreCase)) return "textarea";
            if (tag.Equals("OPTION", StringComparison.OrdinalIgnoreCase)) return "option";
            if (tag.Equals("OPTGROUP", StringComparison.OrdinalIgnoreCase)) return "optgroup";
            // §4.10.19 and §4.10.17: the two elements whose 'type' is a fixed word rather than the
            // attribute the markup wrote.
            if (tag.Equals("FIELDSET", StringComparison.OrdinalIgnoreCase)) return "fieldset";
            if (tag.Equals("OUTPUT", StringComparison.OrdinalIgnoreCase)) return "output";
            if (tag.Equals("BUTTON", StringComparison.OrdinalIgnoreCase))
                return written is "reset" or "button" ? written : "submit";
            if (tag.Equals("INPUT", StringComparison.OrdinalIgnoreCase))
                return string.IsNullOrEmpty(written) ? "text" : written;
            return written;
        }
        set => inputType = value;
    }
    public string? inputType
    {
        get => _element.GetAttribute("type") ?? "text";
        set => _element.SetAttribute("type", value);
    }

    /// <summary>HTML §4.10.5: the state the control is in now, and the one its markup gave — a write to
    /// 'checked' leaves the 'defaultChecked' answer and the attribute behind.</summary>
    public bool inputChecked
    {
        get => _element.Checked;
        set => _element.Checked = value;
    }

    public bool defaultChecked
    {
        get => _element.DefaultChecked;
        set => _element.DefaultChecked = value;
    }

    public bool @checked
    {
        get => inputChecked;
        set => inputChecked = value;
    }

    /// <summary>HTML §4.10.5.1: a reflected DOMString, so the control with no placeholder written on it
    /// answers the empty string rather than nothing (measured).</summary>
    public string placeholder
    {
        get => _element.GetAttribute("placeholder") ?? "";
        set => _element.SetAttribute("placeholder", value ?? "");
    }

    public string? inputName
    {
        get => _element.GetAttribute("name");
        set => _element.SetAttribute("name", value);
    }

    /// <summary>'disabled' on the elements that own a stylesheet is sheet state the engine
    /// reads, not a reflected attribute (measured: setting it leaves hasAttribute('disabled')
    /// false), so it goes through the style engine instead of the attribute store. Every other
    /// element keeps the attribute-backed form-control behaviour.</summary>
    public bool disabled
    {
        get => IsSheetOwner ? _element.SheetDisabled
            : _element.HasAttribute("disabled") || InDisabledFieldset();
        set
        {
            if (IsSheetOwner)
            {
                _element.SheetDisabledState = value;
                Acrux.Core.Performance.DirtyState.AddSelf(_element,
                    Acrux.Core.Performance.DirtyFlags.Style | Acrux.Core.Performance.DirtyFlags.Layout |
                    Acrux.Core.Performance.DirtyFlags.Paint);
                DomMutationTracker.Notify();
            }
            else if (value) _element.SetAttribute("disabled", "");
            else _element.RemoveAttribute("disabled");
        }
    }

    /// <summary>HTML §4.10.4: a form control is disabled when it carries the attribute or is a
    /// descendant of a disabled fieldset — the fieldset's own disabled is what propagates to the
    /// controls inside it.</summary>
    private bool InDisabledFieldset()
    {
        for (var node = _element.ParentElement; node != null; node = node.ParentElement)
        {
            if (node.TagName.Equals("FIELDSET", StringComparison.OrdinalIgnoreCase)
                && node.HasAttribute("disabled")) return true;
        }
        return false;
    }

    private bool IsSheetOwner =>
        string.Equals(_element.TagName, "STYLE", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(_element.TagName, "LINK", StringComparison.OrdinalIgnoreCase);

    public bool readOnly
    {
        get => _element.HasAttribute("readonly");
        set
        {
            if (value) _element.SetAttribute("readonly", "");
            else _element.RemoveAttribute("readonly");
        }
    }

    public bool required
    {
        get => _element.HasAttribute("required");
        set
        {
            if (value) _element.SetAttribute("required", "");
            else _element.RemoveAttribute("required");
        }
    }

    public ulong inputWidth
    {
        get => ulong.TryParse(_element.GetAttribute("width"), out var v) ? v : 0;
        set => _element.SetAttribute("width", value.ToString());
    }

    public ulong inputHeight
    {
        get => ulong.TryParse(_element.GetAttribute("height"), out var v) ? v : 0;
        set => _element.SetAttribute("height", value.ToString());
    }

    /// <summary>HTML §4.10.6: 'select()' puts the whole value into the selection and tells the control
    /// it happened — both halves of what the reference does (a page reads the range back after it).</summary>
    public void select()
    {
        var text = System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
        _element.SelectionStart = 0;
        _element.SelectionEnd = text.Length;
        var evt = new ScriptEvent("select", this);
        DispatchEvent(evt);
    }

    // 'setRangeText', the selection members and the validation surface live with the rest of the form
    // control interface in ElementHost.Forms.cs.
    public void setSelectionRange(int start, int end, string? direction = null)
    {
        _element.SelectionStart = start;
        _element.SelectionEnd = end;
    }

    // ===== HTMLTextAreaElement specific =====
    // 'rows' lives with the table interfaces, which answer the collection a table and a section carry
    // and the number a text area does; 'cols' stays here because only the text area has it.
    public int cols
    {
        get => int.TryParse(_element.GetAttribute("cols"), out var v) ? v : 20;
        set => _element.SetAttribute("cols", value.ToString());
    }

    // ===== HTMLSelectElement specific =====
    public int selectedIndex
    {
        get
        {
            var chosen = SelectedOptionElements().FirstOrDefault();
            return chosen == null ? -1 : OptionElements().IndexOf(chosen);
        }
        set
        {
            var options = OptionElements();
            // An out-of-range index (past the last option, or negative) selects nothing — the getter
            // then answers -1 rather than falling back to the first option (measured: selectedIndex=5
            // and =-5 on a two-option select both answer -1).
            if (value < 0 || value >= options.Count)
            {
                _explicitDeselect = true;
                foreach (var opt in options) opt.RemoveAttribute("selected");
            }
            else
            {
                _explicitDeselect = false;
                for (int i = 0; i < options.Count; i++)
                {
                    if (i == value) options[i].SetAttribute("selected", "");
                    else options[i].RemoveAttribute("selected");
                }
            }
        }
    }

    private bool _explicitDeselect;

    /// <summary>HTML §4.10.9: the select's 'options' answers an HTMLOptionsCollection — the option
    /// list with the indexed and named reads a collection has, not a bare array.</summary>
    public object options => new JsOptionsCollection(_element, JavaScriptEngine.Current ?? Engine);

    /// <summary>HTML §4.10.9: the select answers its option list through the two reads a named
    /// collection has — the option at an index, and the option whose name (or id) is the one asked
    /// for. Both read the live list, so an option the page adds afterwards is in them.</summary>
    public object? item(object? index)
    {
        var list = OptionElements();
        var number = ToInt(index, -1);
        if (number < 0 || number >= list.Count) return null;
        return WrapWithCache(list[number]) ?? new ElementHost(list[number]);
    }

    public object? namedItem(object? name)
    {
        var wanted = Convert.ToString(name) ?? "";
        if (wanted.Length == 0) return null;
        foreach (var option in OptionElements())
        {
            if (string.Equals(option.GetAttribute("id"), wanted, StringComparison.Ordinal)
                || string.Equals(option.GetAttribute("name"), wanted, StringComparison.OrdinalIgnoreCase))
                return WrapWithCache(option) ?? new ElementHost(option);
        }
        return null;
    }

    public int selectLength => OptionElements().Count;

    /// <summary>HTML §4.10.9: the select's list of options is every option it contains, the ones
    /// inside an option group included, in tree order.</summary>
    private List<Element> OptionElements()
    {
        var list = new List<Element>();
        CollectOptions(_element, list);
        return list;
    }

    private static void CollectOptions(Node root, List<Element> into)
    {
        foreach (var child in root.Children.OfType<Element>())
        {
            var tag = child.TagName;
            if (tag.Equals("OPTION", StringComparison.OrdinalIgnoreCase)) into.Add(child);
            else if (tag.Equals("OPTGROUP", StringComparison.OrdinalIgnoreCase)) CollectOptions(child, into);
        }
    }

    /// <summary>Which options the select answers as chosen: the ones the page marked, and — for a
    /// single-choice select with nothing marked — its first option, which is what the reference
    /// reports before a page touches the list at all (measured: 'selectedIndex' is 0 and
    /// 'selectedOptions' holds one option for a fresh select with an option in it). An explicit
    /// selectedIndex = -1 suppresses that fallback until a page selects an option again.</summary>
    private List<Element> SelectedOptionElements()
    {
        var options = OptionElements();
        var marked = options.Where(o => o.HasAttribute("selected")).ToList();
        if (marked.Count > 0) return multiple ? marked : new List<Element> { marked[0] };
        if (!multiple && options.Count > 0 && !_explicitDeselect) return new List<Element> { options[0] };
        return marked;
    }

    // ===== HTMLFormElement specific =====
    public object[] formElements
    {
        get
        {
            var elements = new List<object>();
            CollectFormElements(_element, elements);
            return elements.ToArray();
        }
    }

    public int formLength => formElements.Length;

    /// <summary>HTML §4.10.22 and §4.10.10.4: a form and a select are both read as a list — the form's
    /// listed elements, the select's options — and that list is what the index walks. Any other element
    /// holds no list at all, so the index answers nothing. 'length' is the same list counted, and it is
    /// an accessor on each interface's own level (the host member would be read by every element).</summary>
    private object[] ListedElements()
    {
        var tag = _element.TagName;
        if (tag.Equals("FORM", StringComparison.OrdinalIgnoreCase)) return formElements;
        if (tag.Equals("SELECT", StringComparison.OrdinalIgnoreCase))
            return OptionElements().Select(o => JsIntegrationService.WrapAny(o)!).ToArray();
        return Array.Empty<object>();
    }

    public object? this[int index]
    {
        get
        {
            var listed = ListedElements();
            return index >= 0 && index < listed.Length ? listed[index] : null;
        }
    }

    /// <summary>HTMLFormElement.elements — the live list of the form's controls, with the reads a
    /// collection owns: 'length', the indexed read, 'item()' and 'namedItem()' (HTML §4.10.22).
    /// A non-form element answers an empty list.</summary>
    public object elements
    {
        // HTML §4.10.22 and §4.10.19: both the form and the fieldset answer their grouped controls, so
        // the same live collection serves either receiver; anything else holds no list.
        get => _element.TagName.Equals("FORM", StringComparison.OrdinalIgnoreCase)
               || _element.TagName.Equals("FIELDSET", StringComparison.OrdinalIgnoreCase)
            ? new JsFormControlsCollection(_element, JavaScriptEngine.Current ?? Engine)
            : Array.Empty<object>();
    }

    public string? formName
    {
        get => _element.GetAttribute("name");
        set => _element.SetAttribute("name", value);
    }

    /// <summary>HTML §4.10.22: the address a submission goes to — the attribute resolved against the
    /// document's base, or the document's own address when the markup named none (measured: a form with
    /// no action answers its page URL, never nothing).</summary>
    public string action
    {
        get => ResolveAgainstBase(_element.GetAttribute("action"));
        set => _element.SetAttribute("action", value ?? "");
    }

    public string? method
    {
        get => _element.GetAttribute("method") ?? "get";
        set => _element.SetAttribute("method", value);
    }

    public string? enctype
    {
        get => _element.GetAttribute("enctype") ?? "application/x-www-form-urlencoded";
        set => _element.SetAttribute("enctype", value);
    }

    // HTML §4.10.22: the form's three remaining reads. 'encodingType' is the other name the interface
    // gives the enctype, 'acceptCharset' and 'autocomplete' are reflected strings that answer the
    // empty value when the markup wrote none, and 'noValidate' is the boolean of the attribute of the
    // same name (measured: a plain form answers 'application/x-www-form-urlencoded', '', '' and false).
    public string encodingType
    {
        get => _element.GetAttribute("enctype") ?? "application/x-www-form-urlencoded";
        set => _element.SetAttribute("enctype", value ?? "");
    }

    public string acceptCharset
    {
        get => _element.GetAttribute("accept-charset") ?? "";
        set => _element.SetAttribute("accept-charset", value ?? "");
    }

    /// <summary>HTML §4.10.5: the input's autofill hint is the enumerated 'autocomplete' attribute,
    /// whose spelling on the interface carries the capital C — and the unset control answers the empty
    /// value, not nothing (measured). The form's own read is the lowercase one in the forms part.</summary>
    public string autoComplete
    {
        get
        {
            var written = (_element.GetAttribute("autocomplete") ?? "").ToLowerInvariant();
            return written is "on" or "off" ? written : "";
        }
        set
        {
            var written = (value ?? "").ToLowerInvariant();
            _element.SetAttribute("autocomplete", written is "on" or "off" ? written : "");
        }
    }

    public bool noValidate
    {
        get => _element.HasAttribute("novalidate");
        set
        {
            if (value) _element.SetAttribute("novalidate", "");
            else _element.RemoveAttribute("novalidate");
        }
    }

    /// <summary>HTML §4.10.22: the action a submission goes to is the attribute resolved against the
    /// document's base — an absolute address, or the document's own address when the markup (or the
    /// empty action) gives no other target (measured: a form with no action answers its page URL).
    /// A button/input's formAction reflects its own 'formaction' attribute, not the form's.</summary>
    public string formAction
    {
        get => IsFormControlTag
            ? ResolveAgainstBase(_element.GetAttribute("formaction"))
            : ResolveAgainstBase(_element.GetAttribute("action"));
        set => _element.SetAttribute(IsFormControlTag ? "formaction" : "action", value ?? "");
    }

    private bool IsFormControlTag => _element.TagName is "BUTTON" or "INPUT"
        or "SELECT" or "TEXTAREA" or "FIELDSET" or "OUTPUT" or "PROGRESS" or "METER" or "OBJECT";

    private string ResolveAgainstBase(string? raw)
    {
        var baseUrl = _element.OwnerDocument?.BaseUrl
            ?? Engine?.LocationHost?.href
            ?? JavaScriptEngine.Current?.LocationHost?.href;
        if (string.IsNullOrEmpty(raw)) return string.IsNullOrEmpty(baseUrl) ? "" : baseUrl;
        if (string.IsNullOrEmpty(baseUrl)) return raw;
        try { return new URLHost(raw, baseUrl).href; } catch { return raw; }
    }

    /// <summary>HTML §4.10.5.1: 'showPicker' opens the picker the control owns. Only the controls with a
    /// picker — the date and time kinds, colour, a list-backed field and a file or select — have one, and
    /// this engine draws no such panel, so a control that has none is refused the way a closed shadow
    /// tree or a disabled control is (HTML §4.10.5.1 'the element has no picker').</summary>
    public void showPicker()
    {
        var type = (_element.GetAttribute("type") ?? "text").ToLowerInvariant();
        var has = TagIs("SELECT", "INPUT") && type is "date" or "time" or "datetime-local" or "month"
            or "week" or "color" or "file";
        if (!has)
            throw new DOMException("Failed to execute 'showPicker' on 'HTMLInputElement': "
                + "the element has no picker to show.", "InvalidStateError");
    }

    public void submit()
    {
        // §4.10.22.3: submit() skips constraint validation but still fires a SubmitEvent.
        var evt = new ScriptEvent("submit", this) { Kind = "SubmitEvent" };
        DispatchEvent(evt);
    }

    public void formReset()
    {
        // Same §4.10.22.5 contract as reset(): the cancelable event fires first and a cancelled one
        // leaves the controls alone.
        var evt = new ScriptEvent("reset", this) { cancelable = true };
        if (!DispatchEvent(evt)) return;
        foreach (var el in DescendantsFormControls(_element))
            RestoreFormControl(el);
    }

    /// <summary>HTMLFormElement.requestSubmit (HTML §4.10.22.6): the form asks to be submitted the way
    /// a button would — the 'submit' event runs first and a cancelled one stops the submission, which
    /// is the difference from 'submit()' that the interface defines. A submitter that is not a control
    /// of this form is refused.</summary>
    public void requestSubmit(object? submitter = null)
    {
        if (submitter != null && submitter is not ElementHost)
            throw new DOMException("Failed to execute 'requestSubmit' on 'HTMLFormElement': parameter 1"
                                   + " is not of type 'HTMLElement'.", "TypeError");
        if (!_element.TagName.Equals("FORM", StringComparison.OrdinalIgnoreCase)) return;
        // §4.10.22.6: an invalid form (and not novalidate) fires 'invalid' on each failing control
        // and never reaches 'submit' — requestSubmit honours constraint validation, submit() does not.
        if (!FormValidity()) return;
        // The submitter is clicked first, and the form's own 'submit' runs after it — both through
        // the host's dispatch, so a listener the page wrote sees them and can cancel the second
        // (§4.10.22.6). The engine has no form navigation to run for a request that stands.
        if (submitter is ElementHost button)
        {
            var click = new ScriptEvent("click", button);
            button.DispatchEvent(click);
        }
        // §4.10.22.1: a form's submit event is a SubmitEvent, which is what carries the submitter.
        var evt = new ScriptEvent("submit", this) { cancelable = true, submitter = submitter, Kind = "SubmitEvent" };
        DispatchEvent(evt);
    }

    /// <summary>HTMLFormElement.reset (HTML §4.10.22.5): restore every contained control to the value
    /// its content attributes declare — a text input to its 'value', a checkbox/radio to 'checked', a
    /// select to its 'selected' option, a textarea to its text — then fire 'reset'. 'formReset' is the
    /// host's older spelling of the same reset; this is the name the interface carries.</summary>
    public void reset()
    {
        // §4.10.22.5: the reset event fires first and is cancelable — a listener that prevents default
        // leaves the controls at their current values, so the restore runs only when it is not cancelled.
        var evt = new ScriptEvent("reset", this) { cancelable = true };
        if (!DispatchEvent(evt)) return;
        foreach (var el in DescendantsFormControls(_element))
            RestoreFormControl(el);
    }

    private static IEnumerable<Element> DescendantsFormControls(Element root)
    {
        foreach (var child in root.Children.OfType<Element>())
        {
            var tag = child.TagName.ToLowerInvariant();
            if (tag is "input" or "select" or "textarea" or "button") yield return child;
            foreach (var d in DescendantsFormControls(child)) yield return d;
        }
    }

    private static void RestoreFormControl(Element el)
    {
        switch (el.TagName.ToLowerInvariant())
        {
            case "input":
                var type = (el.GetAttribute("type") ?? "text").ToLowerInvariant();
                if (type is "checkbox" or "radio")
                {
                    // The 'checked' property reads inputChecked, so reset must sync that field
                    // alongside the attribute or the page's read stays where it was unchecked.
                    if (el.HasAttribute("checked")) el.SetAttribute("checked", "");
                    else el.RemoveAttribute("checked");
                    if (WrapWithCacheStatic(el) is ElementHost host) host.inputChecked =
                        el.HasAttribute("checked");
                }
                else el.Value = el.GetAttribute("value") ?? "";
                break;
            case "textarea":
                el.TextContent = el.GetAttribute("value") ?? el.TextContent ?? "";
                break;
            case "select":
                foreach (var opt in el.Children.OfType<Element>())
                {
                    if (opt.HasAttribute("selected")) opt.SetAttribute("selected", "");
                    else opt.RemoveAttribute("selected");
                }
                break;
        }
    }

    // The constraint-validation members (checkValidity, reportValidity, validity,
    // setCustomValidity, validationMessage) are with the rest of the form control interface in
    // ElementHost.Forms.cs.

    // ===== HTMLCanvasElement specific =====
    public ulong canvasWidth
    {
        get => ulong.TryParse(_element.GetAttribute("width"), out var v) ? v : 150;
        set => _element.SetAttribute("width", value.ToString());
    }

    public ulong canvasHeight
    {
        get => ulong.TryParse(_element.GetAttribute("height"), out var v) ? v : 150;
        set => _element.SetAttribute("height", value.ToString());
    }

    public object? getContext(string type)
    {
        if (_element is HTMLCanvasElement canvas)
            return canvas.GetContext(type);
        return null;
    }

    /// <summary>HTML §4.8.3: the canvas's own pixels, encoded. A type the engine cannot write falls
    /// back to PNG and the data url says so; the quality is a number between 0 and 1 and is only
    /// read by the lossy formats. With no bitmap backend at all there are no pixels to encode, and
    /// the answer is the empty string rather than a data url that is not one.</summary>
    public string toDataURL(string? type = "image/png", object? quality = null)
    {
        var mime = EncodedType(type, out var format);
        double level = mime.Equals("image/png", StringComparison.OrdinalIgnoreCase)
            ? 100
            : quality is null ? 92
                : WebIdL.RequiredDouble(quality, 0, 1, "toDataURL", "HTMLCanvasElement") * 100;
        var image = (_element as HTMLCanvasElement)?.SnapshotForExport();
        if (image == null) return "";
        try
        {
            using var picked = image;
            using var data = picked.Encode(format, (int)Math.Clamp(level, 0, 100));
            return "data:" + mime + ";base64," + Convert.ToBase64String(data.ToArray());
        }
        catch (Exception) { return ""; }
    }

    /// <summary>HTML §4.8.3: the two words the encoder knows, and anything else is PNG.</summary>
    internal static string EncodedType(string? type, out SkiaSharp.SKEncodedImageFormat format)
    {
        if (!string.IsNullOrEmpty(type)
            && type.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase))
        {
            format = SkiaSharp.SKEncodedImageFormat.Jpeg;
            return "image/jpeg";
        }
        if (!string.IsNullOrEmpty(type)
            && type.Equals("image/webp", StringComparison.OrdinalIgnoreCase))
        {
            format = SkiaSharp.SKEncodedImageFormat.Webp;
            return "image/webp";
        }
        format = SkiaSharp.SKEncodedImageFormat.Png;
        return "image/png";
    }

    // ===== HTMLMediaElement specific =====
    // The four reads the engine can answer without a decoder stay here; the methods do not, because
    // the interface's own level carries them now — 'play' as the promise the reference hands back,
    // 'canPlayType' as the three-word answer it gives, and the frame callbacks with the handles they
    // return. A stub on the host hid those and answered 'undefined' for all of them.
    public bool paused => true;
    public bool ended => false;
    public double currentTime { get; set; }

    /// <summary>HTML §4.8.11.1: with no media loaded the duration is not a number at all — the
    /// reference answers NaN, which a page that compares it reads as false (measured:
    /// 'video.duration' on an element with nothing loaded is NaN).</summary>
    public double duration => double.NaN;

    public double volume { get; set; } = 1.0;
    public bool muted { get; set; }
    public string? mediaSrc
    {
        get => _element.GetAttribute("src");
        set => _element.SetAttribute("src", value);
    }

    // Generic attribute-backed src (works for script, img, iframe, media, etc.)
    public string? src
    {
        // The IDL is a URL, not the author's string: an absent attribute reads the empty string
        // (measured: a fresh image answers 'src' as ''), and a present one reads back resolved
        // against the document's base — 'file:///tmp/a.png' for markup that said 'a.png' (measured).
        get => AbsoluteOrNull(_element.GetAttribute("src") ?? "") ?? "";
        set => _element.SetAttribute("src", value ?? "");
    }

    // ===== HTMLAnchorElement / HTMLAreaElement specific =====
    // A hyperlink reflects its URL through the 'URL' interface (HTML §4.5.2): the content attribute is
    // the (possibly relative) author value, while 'href' and every part read that same value resolved
    // against the document's base URL. Each part the interface also lets the page WRITE rebuilds that
    // absolute URL and leaves the attribute holding the new whole — measured: 'a.pathname = "/other"'
    // keeps the search, the hash and the port and drops the old path, and 'a.hostname' keeps the port.
    public string href
    {
        get => HrefResolved()?.href ?? "";
        set => _element.SetAttribute("href", AbsoluteOrNull(value));
    }

    /// <summary>The URL the page wrote, read against the base the document carries: 'href' is settable
    /// with a relative value and the attribute ends up holding the absolute one.</summary>
    private string? AbsoluteOrNull(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        var baseUrl = BaseUrlForHref();
        try { return baseUrl == null ? value : new URLHost(value, baseUrl).href; }
        catch { return value; }
    }

    /// <summary>The address a relative href is read against: the document's base URL, which is the
    /// first base element's href when the page declared one (HTML §2.7.3) and its own address
    /// otherwise (measured: with 'base href="https://example.com/dir/index.html"' a link to
    /// '../up/x.html' resolves under example.com, not under the file the page was read from).</summary>
    private string? BaseUrlForHref()
    {
        var fromDocument = _element.OwnerDocument?.BaseUrl;
        if (!string.IsNullOrEmpty(fromDocument)) return fromDocument;
        var fromEngine = Engine?.LocationHost?.href ?? JavaScriptEngine.Current?.LocationHost?.href;
        return string.IsNullOrEmpty(fromEngine) ? null : fromEngine;
    }

    // Reading a link's URL answers nothing at all when the element has no 'href' to read (measured: a
    // fresh anchor's 'href' and every part of it are the empty string), while writing a part starts
    // from the document's own address, because that is the base the new URL is resolved against.
    private URLHost? HrefResolved(bool writtenPartStartsFromTheDocument = false)
    {
        var raw = _element.GetAttribute("href");
        try
        {
            var baseUrl = BaseUrlForHref();
            if (string.IsNullOrEmpty(raw))
                return writtenPartStartsFromTheDocument && !string.IsNullOrEmpty(baseUrl)
                    ? new URLHost(baseUrl!) : null;
            return string.IsNullOrEmpty(baseUrl) ? new URLHost(raw!) : new URLHost(raw!, baseUrl);
        }
        catch { return null; }
    }

    private const int PartProtocol = 0, PartHost = 1, PartHostname = 2, PartPort = 3,
        PartPathname = 4, PartSearch = 5, PartHash = 6;

    public string pathname
    {
        get => HrefResolved()?.pathname ?? "";
        set => ApplyHrefPart(PartPathname, value);
    }

    public string search
    {
        get => HrefResolved()?.search ?? "";
        set => ApplyHrefPart(PartSearch, value);
    }

    public string hash
    {
        get => HrefResolved()?.hash ?? "";
        set => ApplyHrefPart(PartHash, value);
    }

    public string protocol
    {
        get => HrefResolved()?.protocol ?? "";
        set => ApplyHrefPart(PartProtocol, value);
    }

    public string host
    {
        get => HrefResolved()?.host ?? "";
        set => ApplyHrefPart(PartHost, value);
    }

    public string hostname
    {
        get => HrefResolved()?.hostname ?? "";
        set => ApplyHrefPart(PartHostname, value);
    }

    public string port
    {
        get => HrefResolved()?.port ?? "";
        set => ApplyHrefPart(PartPort, value);
    }

    public string origin => HrefResolved()?.origin ?? "";

    /// <summary>The URL read from the parts the interface keeps, with one of them replaced, written
    /// back as the resolved form the reference leaves in the attribute (measured: 'a.href' after
    /// 'a.hash = "frag2"' is the same URL with the new fragment and no double '#').</summary>
    private void ApplyHrefPart(int which, string? replacement)
    {
        var url = HrefResolved(writtenPartStartsFromTheDocument: true);
        var proto = url?.protocol ?? "https:";
        var host = url?.hostname ?? "";
        var port = url?.port ?? "";
        var path = url?.pathname ?? "/";
        var search = url?.search ?? "";
        var hash = url?.hash ?? "";
        var text = replacement ?? "";
        switch (which)
        {
            case PartProtocol:
                proto = text.EndsWith(":", StringComparison.Ordinal) ? text : text + ":";
                break;
            case PartHost:
                var colon = text.LastIndexOf(':');
                if (colon > 0 && colon < text.Length - 1) { host = text.Substring(0, colon); port = text.Substring(colon + 1); }
                else { host = text; }
                break;
            case PartHostname: host = text; break;
            case PartPort: port = text; break;
            case PartPathname: path = text.StartsWith("/", StringComparison.Ordinal) ? text : "/" + text; break;
            case PartSearch:
                search = text.Length == 0 ? "" : (text.StartsWith("?", StringComparison.Ordinal) ? text : "?" + text);
                break;
            case PartHash:
                hash = text.Length == 0 ? "" : (text.StartsWith("#", StringComparison.Ordinal) ? text : "#" + text);
                break;
        }
        _element.SetAttribute("href", proto + "//" + host + (port.Length > 0 ? ":" + port : "")
                                   + path + search + hash);
    }

    /// <summary>The 'name' content attribute, reflected on the elements that carry a name
    /// (form controls, hyperlinks, frames). A reflected DOMString is the empty string when the
    /// attribute is not there — not null (measured: a form with no 'name' answers '').</summary>
    public string name
    {
        get => _element.GetAttribute("name") ?? "";
        set => _element.SetAttribute("name", value ?? "");
    }

    public string rel
    {
        get => _element.GetAttribute("rel") ?? "";
        set => _element.SetAttribute("rel", value ?? "");
    }

    public RelTokenListHost relList => _relList ??= new(this);

    /// <summary>HTML §4.10.5: the frame's sandboxing flags are the space-separated tokens of its
    /// 'sandbox' attribute, read and written through the same list interface 'classList' uses.</summary>
    public RelTokenListHost sandbox => new(this, "sandbox");

    // The frame and the picture sources reflect their own content attributes (HTML §4.10.5, §4.8.5):
    // a reflected DOMString answers the empty string when the attribute is not there, and the two
    // booleans the frame carries are the presence of the attribute, not its value.
    public string frameBorder
    {
        get => _element.GetAttribute("frameborder") ?? "";
        set => _element.SetAttribute("frameborder", value ?? "");
    }

    public bool allowFullscreen
    {
        get => _element.HasAttribute("allowfullscreen");
        set
        {
            if (value) _element.SetAttribute("allowfullscreen", "");
            else _element.RemoveAttribute("allowfullscreen");
        }
    }

    public string srcset
    {
        // 'srcset' is the author's candidate list, kept as it was written — the picture does not
        // resolve it into absolute addresses the way 'src' does (measured: 'a.webp' reads back as
        // 'a.webp'), while 'sizes' is the plain source-size string beside it.
        get => _element.GetAttribute("srcset") ?? "";
        set => _element.SetAttribute("srcset", value ?? "");
    }

    public string sizes
    {
        get => _element.GetAttribute("sizes") ?? "";
        set => _element.SetAttribute("sizes", value ?? "");
    }

    // Reflected content attributes the standard names directly on the element interface. A reflected
    // DOMString is the empty string when the attribute is not there — not null (measured: 'a.download',
    // 'a.target', 'a.type', 'a.shape' and 'a.coords' all answer '' on a link that does not carry them).
    public string download
    {
        get => _element.GetAttribute("download") ?? "";
        set => _element.SetAttribute("download", value ?? "");
    }

    public string alt
    {
        get => _element.GetAttribute("alt") ?? "";
        set => _element.SetAttribute("alt", value ?? "");
    }

    public string hreflang
    {
        get => _element.GetAttribute("hreflang") ?? "";
        set => _element.SetAttribute("hreflang", value ?? "");
    }

    /// <summary>HTML §4.5.2: the language the link points at, from the document's own content language
    /// when the attribute is missing.</summary>
    public string language
    {
        get => _element.GetAttribute("language") ?? "";
        set => _element.SetAttribute("language", value ?? "");
    }

    public string shape
    {
        get => _element.GetAttribute("shape") ?? "";
        set => _element.SetAttribute("shape", value ?? "");
    }

    public string coords
    {
        get => _element.GetAttribute("coords") ?? "";
        set => _element.SetAttribute("coords", value ?? "");
    }

    /// <summary>HTML §4.5.2: the referrer policy the link asks for, and the name the browsing context
    /// it opens is given, both reflected as the empty string when absent.</summary>
    public string referrerPolicy
    {
        get => _element.GetAttribute("referrerpolicy") ?? "";
        set => _element.SetAttribute("referrerpolicy", value ?? "");
    }

    /// <summary>HTML §4.5.2 and §4.10.11: the text the hyperlink says, and the text an option shows —
    /// the option's is its content with the runs of space the markup scattered folded together, which is
    /// what the option's value falls back to as well.</summary>
    public string text
    {
        get => TagIs(_element, "OPTION")
            ? CollapseSpaces(_element.TextContent ?? "")
            : _element.TextContent ?? "";
        set => _element.TextContent = value ?? "";
    }

    public bool multiple
    {
        get => _element.HasAttribute("multiple");
        set { if (value) _element.SetAttribute("multiple", ""); else _element.RemoveAttribute("multiple"); }
    }

    /// <summary>HTML §4.12.3: the template's content fragment. The parser fills a template's children
    /// the way it fills any other element, so the first time the fragment is asked for, those children
    /// move into it — which is where the specification keeps them, and why 'template.children' is read
    /// as empty while 'template.content.firstChild' holds the markup the page wrote. The fragment is
    /// the element's own, so 'tpl.content === tpl.content' holds.</summary>
    public object? __templateContent()
    {
        if (!_element.TagName.Equals("TEMPLATE", StringComparison.OrdinalIgnoreCase)) return null;
        if (_element is not Acrux.Core.Dom.Html.HTMLTemplateElement template) return null;
        return JsIntegrationService.WrapAny(TemplateContent(template));
    }

    /// <summary>HTML §4.12.3: the fragment a template keeps its markup in. The parser fills a
    /// template's children the way it fills any other element, so the first time the fragment is asked
    /// for — by 'content' or by 'innerHTML' — those children move into it, and afterwards both reads
    /// see the same list. The fragment is the element's own, so 'tpl.content === tpl.content' holds.</summary>
    internal static Acrux.Core.Dom.DocumentFragment TemplateContent(
        Acrux.Core.Dom.Html.HTMLTemplateElement template)
    {
        var fragment = template.Content;
        if (fragment.OwnerDocument == null) fragment.OwnerDocument = template.OwnerDocument;
        foreach (var child in template.Children.ToList()) fragment.AppendChild(child);
        return fragment;
    }

    /// <summary>HTMLSelectElement.selectedOptions — the options the select answers as chosen (§4.10.9).</summary>
    public object[] selectedOptions
        => SelectedOptionElements().Select(opt => WrapWithCache(opt) ?? new ElementHost(opt)).ToArray();

    /// <summary>HTML §4.10.3 and §4.10.17: a label's 'htmlFor' is the id it names, read as the string
    /// the attribute holds, while an output's is the list of ids it is about — the interface gives the
    /// two receivers different shapes (measured: an output's 'htmlFor' is a DOMTokenList of length 2).</summary>
    public object htmlFor
    {
        get
        {
            if (TagIs(_element, "OUTPUT"))
                return new DomTokenListHostByAttribute(this, "for");
            return _element.GetAttribute("for") ?? "";
        }
        set
        {
            var text = value?.ToString() ?? "";
            if (TagIs(_element, "OUTPUT"))
            {
                foreach (var token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    _element.SetAttribute("for", text);
                if (text.Length == 0) _element.RemoveAttribute("for");
                return;
            }
            _element.SetAttribute("for", text);
        }
    }

    public string target
    {
        get => _element.GetAttribute("target") ?? "";
        set => _element.SetAttribute("target", value ?? "");
    }

    // ===== HTMLImageElement specific =====
    public string? imgSrc
    {
        get => _element.GetAttribute("src");
        set => _element.SetAttribute("src", value);
    }

    public string? imgAlt
    {
        get => _element.GetAttribute("alt");
        set => _element.SetAttribute("alt", value);
    }

    // HTML width/height content attributes. On the elements the spec gives a *number* (an image's
    // display size and a canvas's bitmap) it answers the parsed integer — and the same element's
    // offsetWidth reads back the very number the attribute carried, the way the layout treats it. A
    // canvas's bitmap size carries the interface's own defaults (HTML §4.8.3: 300 by 150). On the
    // legacy elements — a frame, an object, an embed — and on every element where the attribute
    // carries no meaning at all, it is the attribute text (measured: an iframe answers '10' and an
    // image answers 20).
    public object width
    {
        get => NumericSizeElement ? (object)ParseIntAttr("width", CanvasDefaultWidth)
            : (_element.GetAttribute("width") ?? "");
        set => _element.SetAttribute("width", Convert.ToString(value) ?? "");
    }

    public object height
    {
        get => NumericSizeElement ? (object)ParseIntAttr("height", CanvasDefaultHeight)
            : (_element.GetAttribute("height") ?? "");
        set => _element.SetAttribute("height", Convert.ToString(value) ?? "");
    }

    private bool NumericSizeElement => TagIs("IMG", "CANVAS");
    private ulong CanvasDefaultWidth => TagIs("CANVAS") ? 300u : 0u;
    private ulong CanvasDefaultHeight => TagIs("CANVAS") ? 150u : 0u;

    private bool TagIs(params string[] names)
    {
        foreach (var n in names) if (string.Equals(_element.TagName, n, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private ulong ParseIntAttr(string name, ulong fallback = 0)
    {
        var raw = _element.GetAttribute(name) ?? "";
        var digits = new string(raw.TakeWhile(char.IsDigit).ToArray());
        return ulong.TryParse(digits, out var v) ? v : fallback;
    }

    public ulong imgWidth
    {
        get => ulong.TryParse(_element.GetAttribute("width"), out var v) ? v : 0;
        set => _element.SetAttribute("width", value.ToString());
    }

    public ulong imgHeight
    {
        get => ulong.TryParse(_element.GetAttribute("height"), out var v) ? v : 0;
        set => _element.SetAttribute("height", value.ToString());
    }

    public bool complete => true;
    public ulong naturalWidth => 0;
    public ulong naturalHeight => 0;

    // ===== HTMLIFrameElement specific =====
    public string? iframeSrc
    {
        get => _element.GetAttribute("src");
        set => _element.SetAttribute("src", value);
    }

    public string? srcdoc
    {
        get => _element.GetAttribute("srcdoc");
        set => _element.SetAttribute("srcdoc", value);
    }

    public object? contentDocument => null;
    public object? contentWindow => null;

    private static string KebabToCamel(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var parts = s.Split('-');
        for (int i = 1; i < parts.Length; i++)
            if (parts[i].Length > 0)
                parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i].Substring(1);
        return string.Join("", parts);
    }

    private void CollectFormElements(Element root, List<object> elements)
    {
        foreach (var child in root.Children.OfType<Element>())
        {
            var tag = child.TagName.ToLowerInvariant();
            if (tag is "input" or "select" or "textarea" or "button" or "output" or "datalist" or "progress" or "meter")
                elements.Add(WrapWithCache(child) ?? new ElementHost(child));
            CollectFormElements(child, elements);
        }
    }
}

/// <summary>DOMTokenList over the 'rel' content attribute (DOM 4 §3.3.5). A set of space-separated
/// tokens kept in the attribute; it is its own class because the element's 'classList' reads and
/// writes the 'class' attribute specifically and cannot stand in for 'rel'.</summary>
public class RelTokenListHost : IDomPrototypeHost
{
    private readonly ElementHost _element;
    private readonly string _attribute;
    public RelTokenListHost(ElementHost element, string attribute = "rel")
    {
        _element = element;
        _attribute = attribute;
    }
    private Element El => _element.NativeElement;
    private List<string> Tokens() =>
        (El.GetAttribute(_attribute) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
    private void SetTokens(List<string> t) => El.SetAttribute(_attribute, string.Join(" ", t));

    // 'relList' is the same interface as 'classList' — one level, which the page can see by comparing
    // the prototypes (measured: 'Object.getPrototypeOf(a.relList) === DOMTokenList.prototype').
    string[] IDomPrototypeHost.__domTypeChain => new[] { "DOMTokenList" };

    public int length => Tokens().Count;
    public string? this[int index] => item(index);
    public string? item(int index) { var t = Tokens(); return index >= 0 && index < t.Count ? t[index] : null; }
    public bool contains(string token) => Tokens().Contains(token);
    public void add(params string[] tokens)
    {
        foreach (var tok in tokens) DomTokens.Require(tok, "add");
        var t = Tokens();
        foreach (var tok in tokens) if (!string.IsNullOrEmpty(tok) && !t.Contains(tok)) t.Add(tok);
        SetTokens(t);
    }
    public void remove(params string[] tokens)
    {
        foreach (var tok in tokens) DomTokens.Require(tok, "remove");
        var t = Tokens();
        foreach (var tok in tokens) t.Remove(tok);
        SetTokens(t);
    }
    public bool toggle(string token)
    {
        DomTokens.Require(token, "toggle");
        var t = Tokens();
        if (t.Contains(token)) { t.Remove(token); SetTokens(t); return false; }
        t.Add(token); SetTokens(t); return true;
    }
    /// <summary>DOM §3.3.6: with the second argument the member stops toggling — the token is put in
    /// when it is present and taken out when it is absent, and the answer is whether the list holds it
    /// now.</summary>
    public bool toggle(string token, object? force)
    {
        DomTokens.Require(token, "toggle");
        var t = Tokens();
        if (RangeHost.Truthy(force))
        {
            if (!t.Contains(token)) { t.Add(token); SetTokens(t); }
            return true;
        }
        if (t.Contains(token)) { t.Remove(token); SetTokens(t); }
        return false;
    }
    public string value
    {
        get => El.GetAttribute("rel") ?? "";
        set => El.SetAttribute("rel", value ?? "");
    }
    public override string ToString() => value;
    public bool replace(string token, string newToken)
    {
        DomTokens.Require(token, "replace");
        DomTokens.Require(newToken, "replace");
        var t = Tokens();
        if (!t.Contains(token)) return false;
        t.Remove(token);
        if (!t.Contains(newToken)) t.Add(newToken);
        SetTokens(t);
        return true;
    }
    /// <summary>DOM §3.3.6: a 'rel' list is one of the lists that declares supported tokens, so the
    /// member answers here instead of refusing the way the class list does. Measured against the
    /// reference, which answers false for a link type it does hold and for one it does not.</summary>
    public bool supports(string token)
    {
        DomTokens.Require(token, "supports");
        return false;
    }
}

public class TextNodeWrapper : IDomPrototypeHost
{
    private readonly TextNode _node;
    public TextNodeWrapper(TextNode node) => _node = node;
    internal TextNode NativeNode => _node;

    // A CDATA section is the same shape as a text node with its own name, type and interface: the
    // reference gives '#cdata-section', 4 and a CDATASection at the end of the chain (DOM §4.3.8).
    private bool IsCData => _node is CDataSection;
    public string nodeName => IsCData ? "#cdata-section" : "#text";
    public string? textContent { get => _node.TextContent; set => _node.Data = value ?? ""; }
    public string? data { get => _node.TextContent; set => _node.Data = value ?? "null"; }
    public string? nodeValue { get => _node.TextContent; set => _node.Data = value ?? ""; }
    public int nodeType => IsCData ? 4 : 3;
    public string? wholeText => _node.WholeText;
    public object? ownerDocument
        => JsIntegrationService.WrapAny(_node.OwnerDocument) ?? JavaScriptEngine.Current?.IntegrationService?.Document;
    public string? __domType => IsCData ? "CDATASection" : "Text";
    public string baseURI => NodeBaseUri.For(_node);
    public string[] __domTypeChain => IsCData
        ? new[] { "EventTarget", "Node", "CharacterData", "Text", "CDATASection" }
        : new[] { "EventTarget", "Node", "Text" };
    public override string ToString() => DomHostString.Tagged(this);
    public ElementHost? parentElement
    {
        get
        {
            var p = _node.ParentElement;
            if (p == null) return null;
            var engine = JavaScriptEngine.Current;
            return engine?.IntegrationService?.WrapDomNode(p) as ElementHost ?? new ElementHost(p);
        }
    }
    public object? parentNode
    {
        get => JsIntegrationService.WrapAny(_node.Parent);
    }
    public object? nextSibling
    {
        get => JsIntegrationService.WrapAny(_node.NextSibling);
    }
    public object? previousSibling
    {
        get => JsIntegrationService.WrapAny(_node.PreviousSibling);
    }
    public object? cloneNode(bool deep = false)
    {
        var cloned = _node.CloneNode(deep);
        var engine = JavaScriptEngine.Current;
        return engine?.IntegrationService != null
            ? engine.IntegrationService.WrapDomNode((Node)cloned)
            : new TextNodeWrapper((TextNode)cloned);
    }
    public void remove() => _node.Parent?.RemoveChild(_node);

    // The Node members a text node answers like any other node of the tree (DOM §4.2): the wrappers
    // each interface owns has to carry them itself, since a page that reads one of these is refused by
    // the interface level rather than answered by a member that is not there.
    public bool isConnected => _node.IsConnected;
    public bool hasChildNodes() => _node.HasChildNodes();
    public void normalize() => _node.Normalize();
    public object? getRootNode() => JsIntegrationService.WrapAny(_node.GetRootNode());
    public bool isEqualNode(object? other) => _node.IsEqualNode(ElementHost.UnwrapNode(other));
    public bool isSameNode(object? other) => _node.IsSameNode(ElementHost.UnwrapNode(other));

    // A text node holds no children, and the reference does not refuse the reads that ask about them:
    // it answers an empty list and two nulls, the same shape an element with nothing in it gives
    // (measured: 'text.childNodes.length' is 0, 'text.childNodes.item(0)' is null, and a page walking
    // the tree never has to know which node type it reached).
    private JsNodeList? _emptyList;
    public JsNodeList childNodes => _emptyList ??= new JsNodeList(JavaScriptEngine.Current);
    public object? firstChild => null;
    public object? lastChild => null;

    // CharacterData mixin (DOM 4 §4.5): the mutating methods every text/comment node answers,
    // forwarded to the underlying node that already implements them.
    public int length => _node.Data?.Length ?? 0;
    public string? substringData(int offset, int count) => _node.SubstringData(offset, count);
    public void appendData(string data) => _node.AppendData(data);
    public void insertData(int offset, string data) => _node.InsertData(offset, data);
    public void deleteData(int offset, int count) => _node.DeleteData(offset, count);
    public void replaceData(int offset, int count, string data) => _node.ReplaceData(offset, count, data);

    /// <summary>DOM 4 §4.6: split this text node at an offset, returning the trailing node that
    /// is inserted as the next sibling (the original keeps the leading characters).</summary>
    public object? splitText(int offset)
    {
        var tail = _node.SplitText(offset);
        var host = JsIntegrationService.WrapAny((Node)tail);
        if (host is RangeHost range) LiveRangeAdjustments.Register(range);
        var engine = JavaScriptEngine.Current;
        return engine?.IntegrationService != null
            ? engine.IntegrationService.WrapDomNode((Node)tail)
            : new TextNodeWrapper(tail);
    }
}

public class CommentHost : IDomPrototypeHost
{
    private readonly CommentNode _node;
    public CommentHost(CommentNode node) => _node = node;
    internal CommentNode NativeNode => _node;
    public string nodeName => "#comment";
    public int nodeType => 8;
    public string? data { get => _node.Data; set => _node.Data = value ?? "null"; }
    public string? nodeValue { get => _node.Data; set => _node.Data = value ?? ""; }
    public string? textContent { get => _node.Data; set => _node.Data = value ?? ""; }
    public int length => _node.Data?.Length ?? 0;
    public object? ownerDocument
        => JsIntegrationService.WrapAny(_node.OwnerDocument) ?? JavaScriptEngine.Current?.IntegrationService?.Document;
    public string? __domType => "Comment";
    public string baseURI => NodeBaseUri.For(_node);
    public string[] __domTypeChain => new[] { "EventTarget", "Node", "CharacterData", "Comment" };
    public override string ToString() => DomHostString.Tagged(this);
    public object? parentNode
    {
        get => JsIntegrationService.WrapAny(_node.Parent);
    }
    public object? nextSibling
    {
        get => JsIntegrationService.WrapAny(_node.NextSibling);
    }
    public object? previousSibling
    {
        get => JsIntegrationService.WrapAny(_node.PreviousSibling);
    }
    public object? cloneNode(bool deep = false) => JsIntegrationService.WrapAny(_node.CloneNode(deep));
    public void remove() => _node.Parent?.RemoveChild(_node);

    // DOM §4.2: the node members a comment answers the same way a text node does — the wrapper has to
    // carry them, since a page that reads one is refused by the interface level otherwise. A comment
    // is a leaf: the child reads answer the empty, exactly as the reference gives them (measured:
    // 'comment.childNodes.length' is 0 and 'comment.firstChild' is null).
    private JsNodeList? _commentList;
    public JsNodeList childNodes => _commentList ??= new JsNodeList(JavaScriptEngine.Current);
    public object? firstChild => null;
    public object? lastChild => null;
    public bool hasChildNodes() => false;
    // A comment is a leaf, so its walk finds nothing — except that §3.3.6 asks the first question of the
    // node itself, and a comment whose data is the empty string detaches itself when normalized.
    public void normalize() => _node.Normalize();
    public bool isConnected => _node.IsConnected;
    public object? getRootNode() => JsIntegrationService.WrapAny(_node.GetRootNode());
    public bool isEqualNode(object? other) => _node.IsEqualNode(ElementHost.UnwrapNode(other));
    public bool isSameNode(object? other) => _node.IsSameNode(ElementHost.UnwrapNode(other));

    // CharacterData mixin (DOM 4 §4.5) — a comment answers the same methods a text node does.
    public string substringData(int offset, int count) => _node.SubstringData(offset, count);
    public void appendData(string data) => _node.AppendData(data);
    public void insertData(int offset, string data) => _node.InsertData(offset, data);
    public void deleteData(int offset, int count) => _node.DeleteData(offset, count);
    public void replaceData(int offset, int count, string data) => _node.ReplaceData(offset, count, data);
    public ElementHost? parentElement
    {
        get
        {
            var p = _node.ParentElement;
            if (p == null) return null;
            var engine = JavaScriptEngine.Current;
            return engine?.IntegrationService?.WrapDomNode(p) as ElementHost ?? new ElementHost(p);
        }
    }
}

public class DomTokenListHost : IDomPrototypeHost
{
    private readonly ElementHost _element;
    public DomTokenListHost(ElementHost element) => _element = element;

    // The page reads the list as the interface it is: 'el.classList instanceof DOMTokenList' and the
    // iterable face the script puts on that level both follow from the stamp.
    string[] IDomPrototypeHost.__domTypeChain => new[] { "DOMTokenList" };

    public int length => _element.NativeElement.ClassList.Length;

    /// <summary>DOM §3.3.6: the named getter, so a page may read a token by its index as well as with
    /// 'item'.</summary>
    public string? this[int index] => _element.classList_item(index);

    public void add(params string[] classNames)
    {
        // Every token is checked before the first one reaches the attribute, so a list is never left
        // holding part of a refused call.
        foreach (var cn in classNames) DomTokens.Require(cn, "add");
        foreach (var cn in classNames) _element.classList_add(cn);
    }
    public void remove(params string[] classNames)
    {
        foreach (var cn in classNames) DomTokens.Require(cn, "remove");
        foreach (var cn in classNames) _element.classList_remove(cn);
    }
    public bool contains(string className) => _element.classList_contains(className);
    public bool toggle(string className)
    {
        DomTokens.Require(className, "toggle");
        return _element.classList_toggle(className);
    }
    /// <summary>DOM §3.3.6: with the second argument the member stops toggling — the token is put in
    /// when it is present and taken out when it is absent, and what comes back is whether the list
    /// holds it now.</summary>
    public bool toggle(string className, object? force)
    {
        DomTokens.Require(className, "toggle");
        if (RangeHost.Truthy(force))
        {
            if (!_element.classList_contains(className)) _element.classList_add(className);
            return true;
        }
        if (_element.classList_contains(className)) _element.classList_remove(className);
        return false;
    }
    public string? item(int index) => _element.classList_item(index);
    // DOMTokenList is a set of tokens that serialises as the space-separated class attribute;
    // 'value' is that string and 'toString' is what a page gets from String(el.classList).
    public string value
    {
        get => string.Join(" ", _element.NativeElement.ClassList);
        set => _element.className = value ?? "";
    }
    public override string ToString() => value;
    public bool replace(string token, string newToken)
    {
        DomTokens.Require(token, "replace");
        DomTokens.Require(newToken, "replace");
        if (!_element.classList_contains(token)) return false;
        _element.classList_remove(token);
        _element.classList_add(newToken);
        return true;
    }
}

public class ScriptEvent : IDomPrototypeHost, IDomEnumerableHost
{
    /// <summary>The interface this event reads as (DOM §4.5.2, UI Events §2 and the families built on
    /// top of them). A page that calls 'new WheelEvent(...)' asks the document for an event of that
    /// kind, and the kind is what stamps the wrapper with that interface's prototype — so
    /// 'wheel instanceof WheelEvent' and '[object WheelEvent]' both follow from it.</summary>
    internal string Kind = "Event";

    /// <summary>The name the interface reads as, carried on the object itself so a page that reaches
    /// through the interface — 'Event.prototype.type' read off the level, or a getter called with the
    /// level as its receiver — can tell an event from anything else standing on the same prototype
    /// (DOM §2.9, measured: such a read is 'TypeError: Illegal invocation').</summary>
    public string __domType => Kind;

    string[] IDomPrototypeHost.__domTypeChain =>
        Kind == "Event" ? new[] { "Event" } : new[] { "Event", Kind };

    /// <summary>DOM §2.9: the trusted flag is the one member an event carries on itself rather than
    /// behind its interface — the reference enumerates exactly this one name off any event, constructed
    /// or dispatched (measured: 'Object.keys(new Event("x"))' is ['isTrusted']).</summary>
    string[] IDomEnumerableHost.__domOwnKeys => new[] { "isTrusted" };

    /// <summary>The event reads as the interface its kind names (measured: 'String(new WheelEvent())'
    /// is '[object WheelEvent]'), which is the last level of the chain it is stamped with.</summary>
    public override string ToString() => DomHostString.Tagged(this);

    public string type { get; set; }
    // DOM §2.3.5: 'target' is where the event was dispatched and 'currentTarget' the node whose
    // listeners are running right now — both are set by the walk, not by whoever built the event, and
    // both are nil again once it has finished (measured: 'eventPhase' is 0 and the two are null after a
    // dispatch returns). The current target is the document for a listener registered on it, so the
    // pair is held as 'object'.
    public object? target { get; set; }
    public object? currentTarget { get; set; }
    public bool bubbles { get; set; } = true;
    public bool cancelable { get; set; } = true;
    // DOM §2.3.5: the page reads this as 'defaultPrevented' — the name the interface member carries.
    public bool defaultPrevented { get; private set; }
    public long timeStamp { get; }
    public int eventPhase { get; set; }
    public object? detail { get; set; }
    public bool composed { get; set; } = false;

    /// <summary>Pointer Events §5.2.1: the pointer id a pointer event was built with. The active-pointer
    /// set and setPointerCapture key on it, so the bridge reads it off the event rather than re-deriving
    /// it; a non-pointer event leaves it 0, the synthetic pointer that is active of its own.</summary>
    public int pointerId { get; set; } = 0;
    // SubmitEvent §4.10.22.1: the submitter is the control named by requestSubmit (or the button the
    // user clicked). A form's own 'submit' built by submit() has none, so it reads null.
    public object? submitter { get; set; }
    // DOM §2.9: an event the engine raised is trusted; the constructor the page calls turns that
    // over, so an event built in script answers false.
    public bool isTrusted { get; set; } = true;
    // DOM §2.9.4: the legacy cancellation flag and the oldest name of the target are both answered
    // from the state the event already keeps, so neither is a member of the event itself — they read
    // through accessors on the interface ('!defaultPrevented' and 'target').
    // DOM §2.9: the legacy flag is the other face of 'stopPropagation', not the negation of
    // 'bubbles' — an event built with no flags answers false (measured), and writing true stops the
    // walk the way the method does.
    public bool cancelBubble
    {
        get => PropagationStopped;
        set { if (value) stopPropagation(); }
    }

    // Keyboard event properties
    public string? key { get; set; }
    /// <summary>Two interfaces carry this name with two different types: a keyboard event's 'code' is the
    /// name of the physical key (UI Events §4.6.1) and a close event's is the status number the connection
    /// closed with (WebSockets §7.1.6). One bag of members sits behind both, and the interop hands a number
    /// over as its spelling, so the read gives each interface back the type its own declaration names.</summary>
    public object? code
    {
        get => Kind == "CloseEvent" && _code is string written && IsAllDigits(written)
            ? (double)long.Parse(written, System.Globalization.CultureInfo.InvariantCulture)
            : _code;
        set => _code = value;
    }

    private object? _code;

    private static bool IsAllDigits(string text)
    {
        if (text.Length == 0) return false;
        foreach (var c in text) if (!char.IsAsciiDigit(c)) return false;
        return true;
    }
    public bool ctrlKey { get; set; }
    public bool shiftKey { get; set; }
    public bool altKey { get; set; }
    public bool metaKey { get; set; }
    public bool repeat { get; set; }
    public bool isComposing { get; set; }
    public int keyCode { get; set; }
    public int which { get; set; }
    // UI Events §4.1: the character code is a number, and a keyboard event built by the page carries
    // no character at all — the zero the reference answers.
    public int charCode { get; set; }

    // Mouse event properties
    public double clientX { get; set; }
    public double clientY { get; set; }
    public double screenX { get; set; }
    public double screenY { get; set; }
    public int button { get; set; }
    public int buttons { get; set; }
    public ElementHost? relatedTarget { get; set; }

    // Wheel event properties
    public double deltaX { get; set; }
    public double deltaY { get; set; }
    public double deltaZ { get; set; }
    public int deltaMode { get; set; }

    // Animation event properties (CSS Animations 1 §4.1)
    public string animationName { get; set; } = "";
    public double elapsedTime { get; set; }
    public string pseudoElement { get; set; } = "";

    // Transition event properties (CSS Transitions 1 §6)
    public string propertyName { get; set; } = "";

    // TimeEvent.currentTime, shared by both families (Web Animations §4.7)
    public double currentTime { get; set; }

    public ScriptEvent(string type, ElementHost? target)
    {
        this.type = type;
        this.target = target;
        timeStamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    /// <summary>DOM §2.3.6: the flag is only set for an event that can be cancelled, and it is the
    /// event's own 'cancelable' that says whether it can be.</summary>
    public void preventDefault()
    {
        // DOM §2.7: a preventDefault inside a passive listener is ignored — the host sets this flag
        // around the invocation (measured: preventDefault in a {passive:true} listener leaves the
        // event un-canceled).
        if (InPassiveListener) return;
        if (cancelable) defaultPrevented = true;
    }

    /// <summary>DOM §2.7: true while a listener registered with <c>{passive:true}</c> is running, so a
    /// preventDefault() the page calls inside it is dropped. The host sets it around each invocation.</summary>
    internal bool InPassiveListener;

    internal bool PropagationStopped;
    internal bool ImmediateStopped;

    /// <summary>DOM §2.12: the dispatch flag — an event that is already on its way cannot be sent again
    /// until that walk has finished, and it is what the path the event carries belongs to.</summary>
    internal bool Dispatching;

    /// <summary>DOM §2.12: a walk starts from no stop and no cancellation, so an event a page dispatches
    /// a second time answers for the second walk alone.</summary>
    internal void BeginDispatch()
    {
        PropagationStopped = false;
        ImmediateStopped = false;
        defaultPrevented = false;
        Dispatching = true;
    }

    /// <summary>Measured: once the dispatch has returned the event reports no phase, no target and no
    /// current target any more — the walk it described is over.</summary>
    internal void EndDispatch()
    {
        Dispatching = false;
        eventPhase = 0;
        target = null;
        currentTarget = null;
    }

    // A walk that a script-side target runs — a plain 'EventTarget', a node the engine books in the
    // page's own bag — is the same algorithm with a different owner, so it asks the event for the rules
    // the engine's own walk keeps: the clean start, the flag a re-entrant send is refused by, and the
    // difference between the two stops (§2.9, §2.10, §2.12). They are members on the event rather than
    // a second copy of the state, and they are not what the interface shows a page.
    public void __acruxBeginDispatch() => BeginDispatch();
    public void __acruxEndDispatch() => EndDispatch();
    public bool __acruxImmediateStopped => ImmediateStopped;

    /// <summary>DOM §2.9.9: the path the walk computed belongs to the event for as long as the walk
    /// lasts, and it is handed to the script side to keep — the last node on it is the window, which the
    /// engine has no host for (§2.12). Reading it off the walk rather than rebuilding it from wherever a
    /// listener happens to stand is what makes every listener of one dispatch answer the same list.</summary>
    internal void CarryPath(JavaScriptEngine? engine, List<object>? walk, bool withWindow = false)
    {
        if (engine == null) return;
        engine.IntegrationService?.CallGlobal("__acruxSetEventPath", this,
            walk == null ? null : walk.ToArray(), withWindow);
    }

    /// <summary>DOM §2.10: the two stops set flags on the event; the flag the event was built with is
    /// what 'bubbles' keeps answering afterwards, so neither method may write it. A walk that stops the
    /// event asks the stop flags, which is what the dispatch already does.</summary>
    public void stopPropagation() => PropagationStopped = true;

    public void stopImmediatePropagation()
    {
        PropagationStopped = true;
        ImmediateStopped = true;
    }
    public void initEvent(string type, bool bubbles = true, bool cancelable = true)
    {
        this.type = type;
        this.bubbles = bubbles;
        this.cancelable = cancelable;
    }
    public void initUIEvent(string type, bool bubbles = true, bool cancelable = true, object? view = null, int detail = 0)
    {
        this.type = type;
        this.bubbles = bubbles;
        this.cancelable = cancelable;
        this.detail = detail;
    }
    public void initCustomEvent(string type, bool bubbles = true, bool cancelable = true, object? detail = null)
    {
        this.type = type;
        this.bubbles = bubbles;
        this.cancelable = cancelable;
        this.detail = detail;
    }
    public void initMouseEvent(string type, bool bubbles = true, bool cancelable = true, object? view = null, int detail = 0, int screenX = 0, int screenY = 0, int clientX = 0, int clientY = 0, bool ctrlKey = false, bool altKey = false, bool shiftKey = false, bool metaKey = false, int button = 0, object? relatedTarget = null)
    {
        this.type = type;
        this.bubbles = bubbles;
        this.cancelable = cancelable;
        this.detail = detail;
        this.screenX = screenX;
        this.screenY = screenY;
        this.clientX = clientX;
        this.clientY = clientY;
        this.ctrlKey = ctrlKey;
        this.altKey = altKey;
        this.shiftKey = shiftKey;
        this.metaKey = metaKey;
        this.button = button;
    }
}

/// <summary>DOM §4.3.5: a processing instruction is a node a page can make and read, with the
/// target it was made from and the data after it. In an HTML document it is only ever something
/// the script builds — the parser never gives one — but the object behaves the same either way.</summary>
public class ProcessingInstructionHost : IDomPrototypeHost
{
    private readonly ProcessingInstruction _node;

    public ProcessingInstructionHost(ProcessingInstruction node) => _node = node;

    internal ProcessingInstruction NativeNode => _node;

    public string target => _node.Target;
    public string nodeName => _node.Target;
    public int nodeType => 7;
    public string? data { get => _node.Data; set => _node.Data = value ?? "null"; }
    public string? nodeValue { get => _node.Data; set => _node.Data = value ?? ""; }
    public string? textContent { get => _node.Data; set => _node.Data = value ?? ""; }
    public int length => _node.Data?.Length ?? 0;
    // A processing instruction is character data, so §3.3.6 asks it the question it asks a text node or
    // a comment: with empty data it leaves the tree.
    public void normalize() => _node.Normalize();
    public string[] __domTypeChain => new[] { "EventTarget", "Node", "CharacterData", "ProcessingInstruction" };
    public override string ToString() => DomHostString.Tagged(this);
    public string baseURI => NodeBaseUri.For(_node);
    public object? ownerDocument
        => JsIntegrationService.WrapAny(_node.OwnerDocument) ?? JavaScriptEngine.Current?.IntegrationService?.Document;
    public object? parentNode => JsIntegrationService.WrapAny(_node.Parent);
    public ElementHost? parentElement
    {
        get
        {
            var p = _node.ParentElement;
            if (p == null) return null;
            var engine = JavaScriptEngine.Current;
            return engine?.IntegrationService?.WrapDomNode(p) as ElementHost ?? new ElementHost(p);
        }
    }
    public object? previousSibling => JsIntegrationService.WrapAny(_node.PreviousSibling);
    public object? nextSibling => JsIntegrationService.WrapAny(_node.NextSibling);
    // A processing instruction is a leaf: it has a child list, and it is always empty (§4.3.5).
    public object[] childNodes => Array.Empty<object>();
    public object? firstChild => null;
    public object? lastChild => null;
    public bool hasChildNodes() => false;
    public object? cloneNode(bool deep = false) => JsIntegrationService.WrapAny(_node.CloneNode(deep));
    public void remove() => _node.Parent?.RemoveChild(_node);

    // CharacterData mixin (DOM 4 §4.5) — the same methods a text and a comment node answer.
    public string substringData(int offset, int count) => _node.SubstringData(offset, count);
    public void appendData(string data) => _node.AppendData(data);
    public void insertData(int offset, string data) => _node.InsertData(offset, data);
    public void deleteData(int offset, int count) => _node.DeleteData(offset, count);
    public void replaceData(int offset, int count, string data) => _node.ReplaceData(offset, count, data);
}

public class DatasetHost : System.Dynamic.DynamicObject
{
    private readonly Element _element;

    public DatasetHost(Element element) => _element = element;

    public override bool TryGetMember(System.Dynamic.GetMemberBinder binder, out object? result)
    {
        var attrName = ToDataDash(binder.Name);
        result = _element.GetAttribute(attrName);
        return true;
    }

    public override bool TrySetMember(System.Dynamic.SetMemberBinder binder, object? value)
    {
        var attrName = ToDataDash(binder.Name);
        if (value == null)
            _element.RemoveAttribute(attrName);
        else
            _element.SetAttribute(attrName, value.ToString() ?? "");
        return true;
    }

    public override bool TryDeleteMember(System.Dynamic.DeleteMemberBinder binder)
    {
        var attrName = ToDataDash(binder.Name);
        _element.RemoveAttribute(attrName);
        return true;
    }

    public bool Has(string name) => _element.GetAttribute(ToDataDash(name)) != null;

    public string? Get(string name) => _element.GetAttribute(ToDataDash(name));

    public void Set(string name, string? value)
    {
        if (value == null)
            _element.RemoveAttribute(ToDataDash(name));
        else
            _element.SetAttribute(ToDataDash(name), value);
    }

    private static string ToDataDash(string camelCase)
    {
        if (string.IsNullOrEmpty(camelCase)) return "data-";
        var sb = new System.Text.StringBuilder("data-");
        foreach (var ch in camelCase)
        {
            if (char.IsUpper(ch))
            {
                sb.Append('-');
                sb.Append(char.ToLowerInvariant(ch));
            }
            else
            {
                sb.Append(ch);
            }
        }
        return sb.ToString();
    }
}

/// <summary>The rectangle a geometry read answers (CSSOM View §2.3, Geometry Interfaces §5). It is
/// stamped with the DOMRect level the script declares, so the tag, 'rect instanceof DOMRect' and
/// 'toJSON' all read from the interface (measured: a box's rectangle prints [object DOMRect] and its
/// JSON is the eight numbers in the order x, y, width, height, top, right, bottom, left).</summary>
public class DomRect : IDomPrototypeHost
{
    public float x { get; }
    public float y { get; }
    public float width { get; }
    public float height { get; }
    public float top => y;
    public float right => x + width;
    public float bottom => y + height;
    public float left => x;

    string[] IDomPrototypeHost.__domTypeChain => new[] { "DOMRectReadOnly", "DOMRect" };

    public string? __domType => "DOMRect";

    public override string ToString() => DomHostString.Tagged(this);

    /// <summary>The eight numbers the interface serialises, in the order its own JSON answers.</summary>
    public object toJSON() => new Dictionary<string, object>
    {
        ["x"] = x, ["y"] = y, ["width"] = width, ["height"] = height,
        ["top"] = top, ["right"] = right, ["bottom"] = bottom, ["left"] = left
    };

    public DomRect(float x, float y, float width, float height)
    {
        this.x = x;
        this.y = y;
        this.width = width;
        this.height = height;
    }
}

