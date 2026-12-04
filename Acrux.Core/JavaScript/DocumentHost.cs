using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Acrux.Core.Css;
using Acrux.Core.Dom;
using DomDocument = Acrux.Core.Dom.Document;
using DomElement = Acrux.Core.Dom.Element;

namespace Acrux.Core.JavaScript;

public class DocumentHost : IDomPrototypeHost
{
    private readonly DomDocument _document;
    private ElementHost? _documentElementHost;
    private ElementHost? _bodyHost;
    private SelectionHost? _selection;
    private CookieStore? _ownCookies;
    internal JavaScriptEngine? Engine { get; set; }

    /// <summary>HTML §8.4: 'document.cookie' is a door onto the store, not a field of the document. The
    /// string a page writes is one name-value pair followed by the attributes the pairing syntax knows,
    /// and the string a page reads is the names and values of the cookies its OWN address would be sent
    /// with — so a cookie written under a path the document is not inside, or under a domain the host
    /// does not sit in, is not read back, and no attribute ever shows in the read (RFC 6265 §5.2-§5.4).</summary>
    public string cookie
    {
        get
        {
            var (host, path, secure) = CookieAddress();
            return CookieJar.Read(host, secure, path);
        }
        set
        {
            var (host, path, secure) = CookieAddress();
            CookieJar.Write(host, secure, path, value);
        }
    }

    private CookieStore CookieJar => Engine?.Cookies ?? (_ownCookies ??= new CookieStore());

    /// <summary>The three things the store keys a document's writes by. The address the document carries
    /// is the one that counts, with the location behind it for a document the shell has not placed yet;
    /// the trustworthiness follows the scheme, which is the same rule the window's 'isSecureContext'
    /// answers by.</summary>
    private (string Host, string Path, bool Secure) CookieAddress()
    {
        var href = _document.Url;
        if (string.IsNullOrEmpty(href)) href = Engine?.LocationHost?.href ?? "";
        var host = "";
        var path = "/";
        var scheme = "";
        try
        {
            if (!string.IsNullOrEmpty(href))
            {
                var url = new URLHost(href);
                host = url.hostname;
                path = string.IsNullOrEmpty(url.pathname) ? "/" : url.pathname;
                scheme = url.protocol.TrimEnd(':');
            }
        }
        catch
        {
            // An address that is not one leaves the store writing for an empty host under the root path,
            // which is what a document with no URL at all is given.
        }
        var secure = scheme is "https" or "wss" or "file" or "acrux"
            || host is "localhost" or "127.0.0.1" or "[::1]" or "";
        return (host, path, secure);
    }

    public DocumentHost(Document document)
    {
        _document = document;
        Engine = JavaScriptEngine.Current;
        JsIntegrationService.FixProto(this);
    }

    public Document NativeDocument => _document;

    public ElementHost? documentElement
    {
        get
        {
            var root = _document.DocumentElement;
            if (root == null) return null;
            // The cached host only answers while it IS the root the document holds: a page that takes
            // the root out or puts another in its place reads the element that is there now (§3.2, §4.1).
            if (!ReferenceEquals(_documentElementHost?.NativeElement, root))
                _documentElementHost = WrapElement(root);
            return _documentElementHost;
        }
    }

    public ElementHost? body
    {
        get
        {
            if (_document.Body == null) return null;
            if (_bodyHost == null || _bodyHost.NativeElement != _document.Body)
                _bodyHost = WrapElement(_document.Body);
            return _bodyHost;
        }
        set
        {
            if (value != null)
                _document.Body = value.NativeElement;
        }
    }

    public ElementHost? head
    {
        get
        {
            if (_document.Head == null) return null;
            return WrapElement(_document.Head);
        }
    }

    public string title
    {
        // A document with no title element has no title, and the IDL says so with the empty string
        // rather than with nothing at all (measured: an iframe's document answers '' for 'title').
        get => _document.Title ?? "";
        set => _document.Title = value;
    }

    public string URL => _document.Url;
    public string documentURI => _document.Url;
    public string? baseURI => NodeBaseUri.For(_document);

    // HTML §2.6.2: the mode the parser's doctype decision left the document in. A document with no
    // doctype is in quirks mode and says 'BackCompat' (measured: the reference answers that for
    // 'parseFromString('<p>', 'text/html')' and 'CSS1Compat' once the doctype is there).
    public string? compatMode => _document.QuirksMode ? "BackCompat" : "CSS1Compat";

    // A Document is a Node (DOM 4 §4), so it reports nodeType 9 and '#document' like any other,
    // and its documentElement is the root element under it.
    public int nodeType => 9;
    public string nodeName => "#document";
    public Node? parentNode => null;
    public Node? ownerDocument => null;

    // A Document is a Node, so it carries the child-node accessors too. Its only element child is
    // the document element; the rest (doctype, comments) are non-element children. The element read is
    // the live HTMLCollection the interface names, not a snapshot array (HTML §4.5.4).
    public object children => new JsLiveElementList(
        () => _document.Children.OfType<DomElement>().ToList(), "HTMLCollection");
    /// <summary>DOM §4.1: a document is a node, and the child reads answer the live list rather than
    /// a snapshot array (measured: 'document.childNodes' is a NodeList holding the doctype and the
    /// document element).</summary>
    private JsNodeList? _childNodesList;
    public JsNodeList childNodes => _childNodesList ??= new JsNodeList(_document, Engine);
    // The tree reads a document answers as well as an element does (§4.1): 'document.firstChild' is
    // the doctype on a page the parser built, and 'previousSibling' of the root is how a page finds it.
    public object? firstChild => WrapAnyDocumentNode(_document.Children.FirstOrDefault());
    public object? lastChild => WrapAnyDocumentNode(_document.Children.LastOrDefault());
    public object? parentElement => null;
    public object? nextSibling => null;
    public object? previousSibling => null;
    public ElementHost? firstElementChild => _document.DocumentElement != null ? WrapElement(_document.DocumentElement) : null;
    public ElementHost? lastElementChild => firstElementChild;
    public int childElementCount => _document.Children.OfType<DomElement>().Count();

    private object? WrapAnyDocumentNode(Node n) => JsIntegrationService.WrapAny(n);
    public string? textContent
    {
        get => _document.TextContent;
        set => _document.TextContent = value;
    }

    public object? location => Engine?.LocationHost;

    // An XML document is read through the interface that names it (DOM §3.2): the tag, the prototype
    // the page walks and the 'instanceof' answer all follow from the document's own kind, and an HTML
    // one keeps the interface it has always answered.
    public string __domType => _document.IsHtmlDocument ? "HTMLDocument" : "XMLDocument";

    public string[] __domTypeChain => _document.IsHtmlDocument
        ? new[] { "EventTarget", "Node", "Document", "HTMLDocument" }
        : new[] { "EventTarget", "Node", "Document", "XMLDocument" };
    public override string ToString() => DomHostString.Tagged(this);
    public string? characterSet => "UTF-8";
    // DOM §3.2: the content type is the one the document was built with — 'text/html' for the page the
    // shell navigated to, and what 'DOMParser.parseFromString' or 'createDocument' was given for the
    // ones a script made.
    public string? contentType => _document.ContentType;
    /// <summary>DOM §3.2.1: the three members an XML document answers. The declaration the engine read
    /// carries the version the XML specification is written against, and the encoding it names is the
    /// one the reader settled on — but the text is handed over already decoded, so the document keeps
    /// no encoding of its own and the member reads null, which is what a document built from a string
    /// answers on the reference too (measured).</summary>
    public string? xmlVersion => _document.IsHtmlDocument ? null : "1.0";
    public string? xmlEncoding => null;
    // DOM §4.3.3: a document the HTML parser built carries no standalone declaration, and the read is a
    // boolean rather than an absence (measured: 'typeof document.xmlStandalone' is 'boolean').
    public bool xmlStandalone => false;
    public bool strictErrorChecking => false;

    // ===== Document collections =====
    /// <summary>HTML §4.10.21: the document collections answer an HTMLCollection — live, itemised and
    /// named — rather than the array a plain CLR array shows as (measured: 'String(document.forms)' is
    /// '[object HTMLCollection]' and 'document.forms.item(0)' is the form).</summary>
    public JsLiveElementList anchors => new(() => _document.GetElementsByTagName("a")
        .Where(e => e.HasAttribute("name") || e.HasAttribute("id")).ToList());

    public JsLiveElementList forms => new(() => _document.GetElementsByTagName("form"));

    public JsLiveElementList images => new(() => _document.GetElementsByTagName("img"));

    public JsLiveElementList links => new(() => _document.GetElementsByTagName("a")
        .Where(e => e.HasAttribute("href")).ToList());

    public JsLiveElementList scripts => new(() => _document.GetElementsByTagName("script"));

    public JsLiveElementList embeds => new(() => _document.GetElementsByTagName("embed"));

    /// <summary>HTML §4.10.21: 'plugins' is the same collection under its historical name.</summary>
    public JsLiveElementList plugins => embeds;

    public ElementHost? getElementById(string id)
    {
        if (_document.DocumentElement == null) return null;
        var el = FindElementById(_document.DocumentElement, id);
        return el != null ? WrapElement(el) : null;
    }

    public object? querySelector(string selector)
    {
        // The selector is checked before the document is even looked at: an empty document still
        // refuses a text the grammar does not read (measured).
        CssSelectorMatcher.ParseForQuery(selector, "querySelector", "Document");
        if (_document.DocumentElement == null) return null;
        // A document query is anchored at the root element and its candidate list starts with it:
        // 'document.querySelectorAll("html")' answers with one element, and ':scope' inside such a
        // query means that element (both measured).
        var el = CssSelectorMatcher.FirstDescendant(_document.DocumentElement, selector,
            _document.DocumentElement, includeRoot: true);
        return el != null ? WrapElement(el) : null;
    }

    public object querySelectorAll(string selector)
    {
        CssSelectorMatcher.ParseForQuery(selector, "querySelectorAll", "Document");
        if (_document.DocumentElement == null) return new object[0];
        // DOM 4 §4.2.4: querySelectorAll answers a STATIC NodeList — the nodes it matched at the
        // moment it ran, never re-walked. A live list would grow when the page later added a
        // matching element, which the reference does not do (measured).
        var list = new List<Element>();
        CssSelectorMatcher.CollectDescendants(_document.DocumentElement, selector, list,
            _document.DocumentElement, includeRoot: true);
        return new JsNodeList(list.Cast<Node>().ToList(), Engine);
    }

    public object getElementsByTagName(string tagName)
    {
        if (_document.DocumentElement == null) return new object[0];
        // The document's search covers every element, the root included (HTML §4.5.4, measured:
        // 'document.getElementsByTagName("*")[0]' is the html element), so the live list is built from
        // the document's own walk rather than from a descendant scan.
        return new JsLiveElementList(() => _document.GetElementsByTagName(tagName));
    }

    public object getElementsByClassName(string className)
    {
        if (_document.DocumentElement == null) return new object[0];
        return new JsLiveElementList(() => _document.GetElementsByClassName(className));
    }

    /// <summary>DOM §4.4.4: the document's namespaced lookup covers the whole tree, the document
    /// element included, and compares both halves of the query exactly (see ElementHost).</summary>
    public object getElementsByTagNameNS(string? namespaceUri, string? localName)
    {
        if (_document.DocumentElement == null) return new object[0];
        return new JsLiveElementList(() => ElementHost.NamespacedUnder(_document, namespaceUri, localName, true));
    }

    public object getElementsByName(string name)
    {
        if (_document.DocumentElement == null) return new object[0];
        return new JsHtmlCollection(_document.DocumentElement, Engine, null, null, name, "NodeList");
    }

    public ElementHost createElement(string tagName)
    {
        DomNames.RequireTagName(tagName, "createElement", "Document");
        var el = _document.CreateElement(tagName);
        var host = WrapElement(el) ?? new ElementHost(el);
        // A name the page registered is constructed as it is made, while it is still outside the
        // tree — the constructor sees the element before any attribute does (Custom Elements §1).
        CustomElements.Constructed(el);
        return host;
    }

    public ElementHost createElementNS(string? ns, string tagName)
    {
        DomNames.RequireQualifiedName(tagName, "createElementNS", "Document", element: true);
        // The name is taken apart where the element is made: a qualified name carries a prefix and a
        // local name, the case an element keeps is the document's business, and an element in the
        // HTML namespace is the only one folded to the uppercase spelling (DOM §4.2.1, measured:
        // 'svg:circle' reads 'svg:circle' from tag name, 'x:Y' in the HTML namespace reads 'X:Y').
        var el = _document.CreateElementNS(ns, tagName);
        var host = WrapElement(el) ?? new ElementHost(el);
        CustomElements.Constructed(el);
        return host;
    }


    /// <summary>Whether this is an HTML document — the difference that decides case-folded names and
    /// which node kinds the document will make at all.</summary>
    private bool IsHtmlDocument =>
        _document.ContentType is null
        || _document.ContentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase);

    // A node the page made belongs to the document that made it from the moment it is made, not
    // only once it reaches the tree (DOM §4.1), so 'doc.createComment('x').ownerDocument === doc'
    // holds for a document the page built with the implementation as much as for the page's own.
    private T WithOwner<T>(T node) where T : Node
    {
        node.OwnerDocument = _document;
        return node;
    }

    public TextNodeWrapper createTextNode(string text)
        => (TextNodeWrapper)JsIntegrationService.WrapAny(WithOwner(new TextNode(text)))!;

    public object? createComment(string data) => JsIntegrationService.WrapAny(WithOwner(new CommentNode(data)));

    public object? createDocumentFragment() => JsIntegrationService.WrapAny(WithOwner(new DocumentFragment()));

    /// <summary>DOM §4.3.8: a CDATA section carries text the parser was meant to read as-is, so an
    /// HTML document — where nothing is read that way — refuses to make one. An XML document gives a
    /// node that is a Text with its own name and type.</summary>
    public object? createCDATASection(string data)
    {
        // DOM §4.3.8: an HTML document has no CDATA content model, so it refuses to make one.
        if (IsHtmlDocument)
            throw new DOMException("Failed to execute 'createCDATASection' on 'Document': This "
                                   + "operation is not supported for HTML documents.", "NotSupportedError");
        // ']]>' is the delimiter the section ends at, so it cannot appear inside one (§4.3.8).
        if (data.Contains("]]>", StringComparison.Ordinal))
            throw new DOMException("Failed to execute 'createCDATASection' on 'Document': String "
                                   + "cannot contain ']]>' since that is the end delimiter of a CData section.",
                                   "InvalidCharacterError");
        return JsIntegrationService.WrapAny(WithOwner(new CDataSection(data)));
    }

    /// <summary>DOM §4.3.5: only the target is held to the XML name rule — the data after it is
    /// whatever the page wrote ('createProcessingInstruction('t','a<b')' is accepted, measured).</summary>
    public object? createProcessingInstruction(string target, string data)
    {
        DomNames.RequireXmlName(target, "createProcessingInstruction", "Document");
        return JsIntegrationService.WrapAny(WithOwner(new ProcessingInstruction(target, data)));
    }

    public object? createAttribute(string name)
    {
        DomNames.RequireLocalName(name, "createAttribute", "Document");
        return new AttributeHost(name, document: _document);
    }

    public object? createAttributeNS(string? ns, string name)
    {
        DomNames.RequireQualifiedName(name, "createAttributeNS", "Document", element: false);
        return new AttributeHost(name, "", ns, _document);
    }

    public ElementHost? getElementByClassName(string className)
    {
        var coll = getElementsByClassName(className);
        if (coll is JsHtmlCollection htmlColl)
        {
            foreach (var item in htmlColl)
                return item as ElementHost;
        }
        return null;
    }

    public bool hasFocus() => true;

    public string? write(string text)
    {
        if (_document.Body != null && !string.IsNullOrEmpty(text))
        {
            var nodes = HtmlParser.ParseFragment(text, "body");
            foreach (var node in nodes)
            {
                _document.Body.AppendChild(node);
            }
            var engine = JavaScriptEngine.Current;
            engine?.MarkDirty();
        }
        return null;
    }

    public string? writeln(string text)
    {
        return write(text + "\n");
    }

    /// <summary>CSSOM Views §3.5: the document answers the point test from the layout tree, and the
    /// answer is the element the page shows at that point — the host of a shadow tree, not a node
    /// inside it.</summary>
    public ElementHost? elementFromPoint(double x, double y)
    {
        var hit = _document.ElementFromPoint(x, y);
        return hit != null ? WrapElement(hit) : null;
    }

    public object[] elementsFromPoint(double x, double y)
    {
        var hits = _document.ElementsFromPoint(x, y);
        var made = new object[hits.Count];
        for (var i = 0; i < hits.Count; i++) made[i] = WrapElement(hits[i])!;
        return made;
    }

    /// <summary>DOM §4.4 (ParentNode): the document builds trees the same way an element does, so the
    /// mixin's three methods are here rather than only on an element — a page that calls
    /// 'document.append(frag)' before the body exists expects the nodes to land on the document.</summary>
    public void append(params object?[] nodes)
    {
        var incoming = new List<Acrux.Core.Dom.Node>();
        foreach (var n in nodes) ElementHost.CollectChildNodes(n, incoming);
        foreach (var n in incoming) _document.AppendChild(n);
    }

    public void prepend(params object?[] nodes)
    {
        // The list the page hands over keeps its order at the front of the tree, so it is flattened
        // first and then laid down from its last member to its first (ParentNode, §4.2.6).
        var incoming = new List<Acrux.Core.Dom.Node>();
        foreach (var n in nodes) ElementHost.CollectChildNodes(n, incoming);
        for (var i = incoming.Count - 1; i >= 0; i--)
            _document.InsertBefore(incoming[i], _document.Children.FirstOrDefault());
    }

    public void replaceChildren(params object?[] nodes)
    {
        var incoming = new List<Acrux.Core.Dom.Node>();
        foreach (var n in nodes) ElementHost.CollectChildNodes(n, incoming);
        _document.ReplaceAllWith(incoming);
    }

    /// <summary>DOM §4.4.1: a document is a node, so the four mutation methods reach its children the
    /// same way they reach an element's — and the tree a document allows is the one the reference
    /// guards by name (measured: 'document.appendChild(secondElement)' is a HierarchyRequestError
    /// reading 'Only one element on document allowed.').</summary>
    public object? appendChild(object? child)
    {
        var node = ElementHost.NodeArgument(child, "appendChild", 1);
        _document.AppendChild(node);
        return child;
    }

    public object? insertBefore(object? newChild, object? refChild)
    {
        var node = ElementHost.NodeArgument(newChild, "insertBefore", 1);
        Node? refNode = refChild == null ? null : ElementHost.UnwrapNode(refChild);
        _document.InsertBefore(node, refNode);
        return newChild;
    }

    public object? removeChild(object? child)
    {
        var node = ElementHost.NodeArgument(child, "removeChild", 1);
        _document.RemoveChild(node);
        return child;
    }

    public object? replaceChild(object? newChild, object? oldChild)
    {
        var newNode = ElementHost.NodeArgument(newChild, "replaceChild", 1);
        var oldNode = ElementHost.NodeArgument(oldChild, "replaceChild", 2);
        _document.ReplaceChild(newNode, oldNode);
        return oldChild;
    }

    /// <summary>DOM §4.1: 'document.contains(other)' is the ancestor question asked from the root of
    /// the tree — a node the document holds, including its own document element, answers true.</summary>
    public bool contains(object? other)
    {
        if (other is null || other is AttributeHost) return false;
        var node = ElementHost.NodeArgument(other, "contains", 1);
        for (var current = node; current != null; current = current.ParentNode)
            if (ReferenceEquals(current, _document)) return true;
        return false;
    }

    /// <summary>DOM §4.2.1: a document is a node, so it answers the position of another one the same
    /// way an element does — 'document.compareDocumentPosition(el)' is CONTAINED_BY|FOLLOWING (20) and
    /// the element reads it back as CONTAINS|PRECEDING (10) (measured).</summary>
    public int compareDocumentPosition(object? other)
        => ElementHost.NodePositionOf(_document, ElementHost.UnwrapNode(other));

    public ElementHost? activeElement
    {
        get
        {
            var active = _document.ActiveElement;
            if (active != null) return WrapElement(active);
            if (_document.Body != null) return WrapElement(_document.Body);
            return null;
        }
    }

    public string readyState => "complete";

    public float scrollWidth
    {
        get
        {
            var el = _document.DocumentElement;
            if (el != null && el.LayoutBox != null)
                return Math.Max(el.ScrollWidth, 0f);
            var body = _document.Body;
            if (body != null && body.LayoutBox != null)
                return Math.Max(body.ScrollWidth, 0f);
            return 0f;
        }
    }

    public float scrollHeight
    {
        get
        {
            var el = _document.DocumentElement;
            if (el != null && el.LayoutBox != null)
                return Math.Max(el.ScrollHeight, 0f);
            var body = _document.Body;
            if (body != null && body.LayoutBox != null)
                return Math.Max(body.ScrollHeight, 0f);
            return 0f;
        }
    }

    public float scrollTop => 0f;
    public float scrollLeft => 0f;

    /// <summary>HTML §7.5.2: 'document.domain' answers the URL's host (the origin's registrable
    /// domain); a file:// URL has no host, so it answers the empty string (measured).</summary>
    public string domain
    {
        get
        {
            var parsed = WhatwgUrl.Parse(_document.Url, null, out _);
            return parsed?.Host ?? "";
        }
        set { }
    }

    public string referrer => "";

    public string lastModified => DateTime.Now.ToString();

    public string? inputEncoding => "UTF-8";

    public string? charset => "UTF-8";

    public string? defaultCharset => "UTF-8";

    /// <summary>HTML §13.2.2: the document's 'dir' is the attribute on its root element, and a document
    /// whose root does not carry it answers the empty string (measured) rather than a direction the
    /// engine picked for it.</summary>
    public string dir
    {
        get => _document.DocumentElement?.GetAttribute("dir") ?? "";
        set
        {
            var root = _document.DocumentElement;
            if (root == null) return;
            if (string.IsNullOrEmpty(value)) root.RemoveAttribute("dir");
            else root.SetAttribute("dir", value);
        }
    }

    public string visibilityState => "visible";

    /// <summary>HTML §13.2.2: the document is hidden exactly when it is not visible.</summary>
    public bool hidden => visibilityState != "visible";

    /// <summary>DOM §5.4: a document answers the namespace axis from its root element, which is where
    /// the declarations an XML document carries sit.</summary>
    public string? lookupNamespaceURI(string? prefix)
        => Acrux.Core.JavaScript.NamespaceAxis.LookupNamespace(_document.DocumentElement, prefix);

    public string? lookupPrefix(string? ns)
        => Acrux.Core.JavaScript.NamespaceAxis.LookupPrefix(_document.DocumentElement, ns);

    public bool isDefaultNamespace(string? ns)
        => Acrux.Core.JavaScript.NamespaceAxis.IsDefaultNamespace(_document.DocumentElement, ns);

    public object? doctype
    {
        get
        {
            // The doctype is a node, so it comes back as the one object the identity map keeps for
            // it — 'document.doctype === document.doctype' holds the way it does for any other node.
            var docType = _document.Children.OfType<DocumentTypeNode>().FirstOrDefault();
            return docType != null ? JsIntegrationService.WrapAny(docType) : null;
        }
    }

    public object implementation
        => _implementation ??= new DOMImplementationHost(JavaScriptEngine.Current ?? Engine);

    private object? _implementation;

    /// <summary>DOM 4 §4.7.7: a TreeWalker over the subtree, live — every step reads the tree as it
    /// stands, so a node the page inserted between two steps is walked through. The mask and the
    /// page's filter decide what a step answers; a rejected node prunes its subtree here.</summary>
    /// <remarks>
    /// The page reaches this through 'Document.prototype.createTreeWalker', which is script-side on
    /// purpose: it is the last place the filter is still the page's own object (a value handed to a
    /// host method arrives converted, and 'walker.filter' must answer the original), and what gets
    /// through here is the id that registration answered.
    /// </remarks>
    public object __makeTreeWalker(object? root, double whatToShow = 4294967295d, int filterId = 0)
    {
        var node = NodeTraverserHost.RequireRoot(root, "createTreeWalker");
        return new TreeWalkerHost(node, NodeTraverserHost.ToMask(whatToShow), filterId,
            JavaScriptEngine.Current ?? Engine);
    }

    /// <summary>DOM 4 §4.7.3: a NodeIterator over the subtree. It offers its root as the first
    /// candidate, where a walker starts one step after it, and a rejected node only steps over
    /// itself — an iterator does not prune.</summary>
    public object __makeNodeIterator(object? root, double whatToShow = 4294967295d, int filterId = 0)
    {
        var node = NodeTraverserHost.RequireRoot(root, "createNodeIterator");
        return new NodeIteratorHost(node, NodeTraverserHost.ToMask(whatToShow), filterId,
            JavaScriptEngine.Current ?? Engine);
    }

    /// <summary>DOM §3.4: a range is a pair of boundary points the page can move, and a fresh one
    /// starts collapsed at the document — before any node it could cover.</summary>
    public RangeHost createRange() => RangeHost.Adopt(new RangeHost(_document, 0, _document, 0));

    /// <summary>HTML §2.5.3.4: one selection per document, holding at most the range the page put
    /// in it. It answered null, so a script that reached for the cursor had nothing to hold. The
    /// document is given to it because a range whose content is not in this document is ignored.</summary>
    public object? getSelection()
    {
        if (_selection == null)
        {
            _selection = new SelectionHost(_document);
            JsIntegrationService.FixProto(_selection);
        }
        return _selection;
    }

    /// <summary>DOM §4.5: adoption takes the node out of the tree it was in and gives it to this
    /// document, and the object the page handed in is the object that comes back — now answering this
    /// document as its owner. Any kind of node can be adopted; a document itself cannot (§4.5).</summary>
    public object? adoptNode(object? node)
    {
        var native = ElementHost.UnwrapNode(node);
        if (native is Document)
            throw new DOMException("Failed to execute 'adoptNode' on 'Document': The node provided "
                                   + "is of type '#document', which may not be adopted.", "NotSupportedError");
        if (native == null) return node;
        native.Remove();
        native.OwnerDocument = _document;
        return node;
    }

    /// <summary>DOM §4.5: an import is a clone that belongs to this document — the node the page
    /// handed in keeps its own document, and the copy the call answers is a new object.</summary>
    public object? importNode(object? node, bool deep = false)
    {
        var native = ElementHost.UnwrapNode(node);
        if (native == null)
        {
            // An attribute is a node for every purpose but the tree, and it reaches the page as the
            // Attr wrapper rather than a CLR node — its import is a copy of what it holds.
            if (node is AttributeHost attr)
            {
                var copy = new AttributeHost(attr.name, attr.value, attr.namespaceURI, _document);
                JsIntegrationService.FixProto(copy);
                return copy;
            }
            throw new DOMException("Failed to execute 'importNode' on 'Document': parameter 1 is not "
                                   + "of type 'Node'.", "TypeError");
        }
        var imported = native.CloneNode(deep);
        imported.OwnerDocument = _document;
        return JsIntegrationService.WrapAny(imported);
    }

    public void normalizeDocument()
    {
        _document.Normalize();
    }

    public void open()
    {
    }

    public void close()
    {
    }

    /// <summary>DOM §2.7: the flags arrive as values, the same way they do for an element — the page's
    /// options dictionary is read on the script side, which keeps the object it may hold (a signal)
    /// alive and hands over the token its own probe answers. A document listener is booked with the
    /// bridge that walks the tree, and the bridge keeps the same three rules for it that the element
    /// does: the leg it belongs to, 'once' taking it out after it has run, and an aborted controller
    /// taking it out before it runs (measured: a window listener written with 'once' answers one
    /// dispatch, not two).</summary>
    public void addEventListenerFlags(string type, object callback, bool useCapture, bool once,
        bool passive, int signalToken)
    {
        var engine = JavaScriptEngine.Current ?? Engine;
        if (engine == null) return;

        var integration = engine.IntegrationService;
        if (integration != null)
        {
            integration.EventBridge.AddListener(type, callback, useCapture, once,
                passive: passive, signal: null, signalToken: signalToken);
        }
        else
        {
            var cbId = engine.StoreCallbackRef(callback);
        }
    }

    /// <summary>The capture leg of a walk that started below the document (DOM §2.5) — the document
    /// comes first, before the element ancestors, and the window shares its bag.</summary>
    internal void DispatchCapturePhase(ScriptEvent evt)
    {
        var engine = JavaScriptEngine.Current ?? Engine;
        engine?.IntegrationService?.EventBridge.InvokeCapturePhase(evt.type, evt);
    }

    /// <summary>The leg that closes the walk: the document is the last node on the path, so the
    /// listeners that were not written for the capture run here, and the inline handler the document
    /// element carries with them (DOM §2.9, §2.8).</summary>
    internal void DispatchDocumentTail(ScriptEvent evt)
    {
        var engine = JavaScriptEngine.Current ?? Engine;
        engine?.IntegrationService?.EventBridge.InvokeBubblePhase(evt.type, evt);
        RunInlineHandler(engine, evt);
    }

    private void RunInlineHandler(JavaScriptEngine? engine, ScriptEvent evt)
    {
        if (engine == null || _document.DocumentElement == null) return;
        var attr = _document.DocumentElement.GetAttribute("on" + evt.type);
        if (string.IsNullOrEmpty(attr)) return;
        try { engine.Evaluate(attr); }
        catch { }
    }

    public void removeEventListener(string type, object callback)
    {
        removeEventListener(type, callback, null);
    }

    public void removeEventListener(string type, object callback, object? options)
    {
        var engine = JavaScriptEngine.Current ?? Engine;
        if (engine?.IntegrationService != null)
        {
            engine.IntegrationService.EventBridge.RemoveListener(type, callback);
        }
    }

    public void dispatchEvent(ScriptEvent evt)
    {
        var engine = JavaScriptEngine.Current ?? Engine;
        if (engine == null) return;

        var integration = engine.IntegrationService;
        if (integration != null)
        {
            integration.EventBridge.DispatchEvent(evt.type, evt);
        }

        // The inline handler the document element carries is part of the document's own answer.
        RunInlineHandler(engine, evt);
    }

    /// <summary>Fullscreen §5: 'fullscreenEnabled' is an attribute of the document, not a method a
    /// page calls, and it says whether the document may ask — the reference answers true for a page
    /// that has never entered fullscreen, because it is the permission the flag carries rather than
    /// the state (measured: 'document.fullscreenEnabled' is true while 'document.fullscreen' and
    /// 'document.fullscreenElement' stay false and null).</summary>
    public bool fullscreenEnabled => true;



    public string? currentScript => null;

    /// <summary>The sheets the document contributes, in document order (CSSOM §5.2).
    /// Only the elements whose sheet the style engine actually loaded own one, so a
    /// <c>style</c> a script appended appears here once the next recompute has collected
    /// it, and a disabled or removed one disappears with it.</summary>
    public object styleSheets => new LiveListHost("StyleSheetList", () => SheetArray);

    internal object[] SheetArray
    {
        get
        {
            // A sheet a script just created only exists once the style engine has parsed the
            // element, so the list forces the pending pass first — otherwise the <style> that
            // is three statements old is missing from the very list that is supposed to hold it.
            Engine?.FlushForRead();
            var sheets = new List<object>();
            var stack = new Stack<DomElement>();
            var root = _document.DocumentElement;
            if (root != null) stack.Push(root);
            while (stack.Count > 0)
            {
                var element = stack.Pop();
                if (element.AssociatedStyleSheet != null)
                    sheets.Add(CssStyleSheetHost.ViewOf(element, WrapElement));
                var children = element.Children;
                for (int i = children.Count - 1; i >= 0; i--)
                    if (children[i] is DomElement child)
                        stack.Push(child);
            }
            return sheets.ToArray();
        }
    }

    /// <summary>The document's adopted style sheets (CSSOM §5.2.2). A page installs the
    /// constructed sheets it made with <c>document.adoptedStyleSheets = [sheet]</c>, and they
    /// cascade after the sheets its own elements contribute. Measured in the reference engine:
    /// the very sheet object that went in comes back out, and the adopted list is <em>not</em>
    /// part of <c>document.styleSheets</c>.</summary>
    public object?[] adoptedStyleSheets
    {
        get
        {
            var contents = _document.AdoptedStyleSheets;
            var views = new object?[contents.Count];
            for (int i = 0; i < contents.Count; i++)
                views[i] = contents[i].CssomView ?? new CssStyleSheetHost(contents[i]);
            return views;
        }
        set
        {
            var adopted = new List<Acrux.Core.Css.Rules.StyleSheetContents>();
            if (value != null)
            {
                for (int i = 0; i < value.Length; i++)
                {
                    var host = value[i] as CssStyleSheetHost;
                    if (host == null)
                        // A member that is not a stylesheet at all is refused by the IDL before the
                        // list is read, so nothing is adopted (measured: '[null]' and '[{}]' both
                        // answer TypeError, and the previous list is still in place afterwards).
                        throw new Acrux.Core.Dom.DOMException(
                            "Failed to set the 'adoptedStyleSheets' property on 'Document': "
                            + "Failed to convert value to 'CSSStyleSheet'.", "TypeError");
                    // Only a sheet the script constructed itself can be adopted; a sheet an
                    // element owns is already in the cascade through that element, and the
                    // reference engine refuses the duplicate (measured: NotAllowedError).
                    if (!host.IsConstructed)
                        throw new Acrux.Core.Dom.DOMException(
                            "Failed to set the 'adoptedStyleSheets' property on 'Document': "
                            + "Can't adopt non-constructed stylesheets.", "NotAllowedError");
                    var sheet = host.NativeSheet;
                    if (sheet != null) adopted.Add(sheet);
                }
            }
            _document.AdoptedStyleSheets = adopted;
            // The adopted list is style input for the whole document, so the next read has to
            // recompute — including when the new list is empty, which un-applies the sheets the
            // old one held. Marking the root covers the live pipeline, where no element of the
            // page changed and nothing else would notice.
            var root = _document.DocumentElement;
            if (root != null)
                Acrux.Core.Performance.DirtyState.AddSelf(root,
                    Acrux.Core.Performance.DirtyFlags.Style | Acrux.Core.Performance.DirtyFlags.Layout |
                    Acrux.Core.Performance.DirtyFlags.Paint);
            DomMutationTracker.Notify();
        }
    }
    /// <summary>What the second argument of <c>getComputedStyle</c> named.</summary>
    private enum PseudoArgument { Element, Before, After, FirstLine, FirstLetter, Marker, Selection, Placeholder, Unknown }

    /// <summary>The pseudo-element a page asked for, or <see cref="PseudoArgument.Unknown"/> when
    /// the string names none. One or two colons both parse (measured), and a bare name parses too
    /// — <c>'before'</c> answers like the pseudo-element it stands for rather than like a name that
    /// matches nothing.</summary>
    private static PseudoArgument ResolvePseudoArgument(string? pseudoElt)
    {
        var text = (pseudoElt ?? "").Trim().TrimStart(':');
        if (text.Length == 0) return PseudoArgument.Element;
        return text.ToLowerInvariant() switch
        {
            "before" => PseudoArgument.Before,
            "after" => PseudoArgument.After,
            "first-line" or "firstline" => PseudoArgument.FirstLine,
            "first-letter" or "firstletter" => PseudoArgument.FirstLetter,
            "marker" => PseudoArgument.Marker,
            "selection" => PseudoArgument.Selection,
            "placeholder" => PseudoArgument.Placeholder,
            _ => PseudoArgument.Unknown,
        };
    }

    /// <summary>The declarations the cascade collected for that pseudo-element, or null when the
    /// page wrote none — a generated box with no rule of its own still has a style to report.</summary>
    private static Dictionary<string, string>? PseudoDeclarations(Acrux.Core.Dom.Element element,
        PseudoArgument pseudo) => pseudo switch
        {
            PseudoArgument.Before => element.BeforeStyles,
            PseudoArgument.After => element.AfterStyles,
            PseudoArgument.FirstLine => element.FirstLineStyles,
            PseudoArgument.FirstLetter => element.FirstLetterStyles,
            PseudoArgument.Marker => element.MarkerStyles,
            PseudoArgument.Selection => element.SelectionStyles,
            PseudoArgument.Placeholder => element.PlaceholderStyles,
            _ => null,
        };

    public object getComputedStyle(ElementHost? element, string? pseudoElt = null)
    {
        // The IDL takes an Element, so anything else is a wrong argument rather than an element
        // with no styles — the reference engine answers with a TypeError whose message starts at
        // the sentence and names the parameter (measured: e.name is 'TypeError' and e.message is
        // "Failed to execute 'getComputedStyle' on 'Window': parameter 1 is not of type 'Element'.").
        if (element == null)
            throw new Acrux.Core.Dom.DOMException(
                "Failed to execute 'getComputedStyle' on 'Window': parameter 1 is not of type 'Element'.",
                "TypeError");

        // A computed style read is a style change event in disguise: whatever the
        // script did to the DOM earlier in the same tick has to be resolved first,
        // or the page reads the previous frame's values.
        Engine?.FlushForRead();

        // The second argument asks for the style of a generated box instead. One colon or two
        // means the same pseudo-element (measured), and a name that is no pseudo-element at all
        // answers an empty block — every property reads the empty string, which is how
        // 'getComputedStyle(el, "::bogus").color' was measured.
        var pseudo = ResolvePseudoArgument(pseudoElt);
        if (pseudo == PseudoArgument.Unknown)
            return new ComputedStyleHost(new Dictionary<string, string>(), null, null);
        if (pseudo != PseudoArgument.Element
            && element.NativeElement.ComputedStyle is { } origin)
        {
            // The generated box inherits from the element it came from and takes the initial
            // value of everything else, including 'auto' for its own box sizes — which is also
            // why no layout object is handed to the view (measured: '::before' of a 30px-wide
            // element answers 'auto' where the element answers its used width).
            bool generatesBox = pseudo is PseudoArgument.Before or PseudoArgument.After;
            var generated = Acrux.Core.Css.PseudoStyleMerger.MergeForGeneratedBox(
                origin, PseudoDeclarations(element.NativeElement, pseudo), element.NativeElement,
                generatesBox);
            // Only ::before and ::after are generated boxes: a marker and a line fragment report
            // 'content' as the property's initial 'normal' (measured).
            return new ComputedStyleHost(new Dictionary<string, string>(), generated,
                element.NativeElement, generatedBox: generatesBox);
        }

        var computedStyle = element.NativeElement.ComputedStyle;
        if (computedStyle == null)
            // An element the cascade has never styled — one that is not in a document — has no
            // computed values to report: every property reads back the empty string and the view
            // lists nothing (measured: 'getComputedStyle(document.createElement("div")).display'
            // is '' and its 'length' is 0, while an element in the tree whose own 'display' is
            // 'none' still answers its whole computed style). A map of invented UA defaults would
            // show a script a box the engine never worked out.
            return new ComputedStyleHost(new Dictionary<string, string>(), null, null);
        var props = new Dictionary<string, string>
        {
            ["box-sizing"] = computedStyle.BoxSizing.ToCssString(),
            // A length is resolved at computed-value time (CSS Values 3 §7), so a box
            // authored 'width: 10em' answers in pixels against its own 12px font. A box
            // size additionally clamps: nothing is never narrower than nothing.
            ["width"] = computedStyle.ComputedSizeCss(computedStyle.Width),
            ["height"] = computedStyle.ComputedSizeCss(computedStyle.Height),
            ["display"] = computedStyle.DisplayCssText,
            ["position"] = computedStyle.Position.ToCssString(),
            ["float"] = Dom.CssEnumFormatter.CssKeywordFromEnum(computedStyle.Float.ToString()),
            ["clear"] = Dom.CssEnumFormatter.CssKeywordFromEnum(computedStyle.Clear.ToString()),
            ["color"] = CssColorText.FromColor(computedStyle.Color),
            ["font-family"] = computedStyle.FontFamily ?? "",
            ["font-size"] = $"{computedStyle.FontSize}px",
            ["font-weight"] = ((int)computedStyle.FontWeight).ToString(),
            ["font-style"] = computedStyle.FontStyleCssText,
            ["line-height"] = computedStyle.LineHeightCssText,
            ["text-align"] = computedStyle.TextAlignLegacyKeyword ?? Dom.CssEnumFormatter.CssKeywordFromEnum(computedStyle.TextAlign.ToString()),
            ["text-decoration"] = Dom.CssEnumFormatter.CssKeywordFromEnum(computedStyle.TextDecoration.ToString()),
            ["white-space"] = Dom.CssEnumFormatter.CssKeywordFromEnum(computedStyle.WhiteSpace.ToString()),
            ["word-break"] = Dom.CssEnumFormatter.CssKeywordFromEnum(computedStyle.WordBreak.ToString()),
            ["overflow-wrap"] = Dom.CssEnumFormatter.CssKeywordFromEnum(computedStyle.OverflowWrap.ToString()),
            ["visibility"] = Dom.CssEnumFormatter.CssKeywordFromEnum(computedStyle.Visibility.ToString()),
            ["overflow"] = Dom.CssEnumFormatter.CssKeywordFromEnum(computedStyle.Overflow.ToString()),
            ["opacity"] = computedStyle.Opacity.ToString(),
            ["z-index"] = computedStyle.ZIndex?.ToString() ?? "auto",
            ["background-color"] = computedStyle.BackgroundColor.HasValue
                ? CssColorText.FromColor(computedStyle.BackgroundColor.Value)
                : CssColorText.Transparent,
            ["margin-top"] = computedStyle.ComputedLengthCss(computedStyle.MarginTop),
            ["margin-right"] = computedStyle.ComputedLengthCss(computedStyle.MarginRight),
            ["margin-bottom"] = computedStyle.ComputedLengthCss(computedStyle.MarginBottom),
            ["margin-left"] = computedStyle.ComputedLengthCss(computedStyle.MarginLeft),
            ["padding-top"] = computedStyle.ComputedLengthCss(computedStyle.PaddingTop),
            ["padding-right"] = computedStyle.ComputedLengthCss(computedStyle.PaddingRight),
            ["padding-bottom"] = computedStyle.ComputedLengthCss(computedStyle.PaddingBottom),
            ["padding-left"] = computedStyle.ComputedLengthCss(computedStyle.PaddingLeft),
            ["border-top-width"] = $"{computedStyle.BorderTopWidth}px",
            ["border-right-width"] = $"{computedStyle.BorderRightWidth}px",
            ["border-bottom-width"] = $"{computedStyle.BorderBottomWidth}px",
            ["border-left-width"] = $"{computedStyle.BorderLeftWidth}px",
            ["flex-direction"] = Dom.CssEnumFormatter.CssKeywordFromEnum(computedStyle.FlexDirection.ToString()),
            ["flex-wrap"] = Dom.CssEnumFormatter.CssKeywordFromEnum(computedStyle.FlexWrap.ToString()),
            ["justify-content"] = Dom.CssEnumFormatter.CssKeywordFromEnum(computedStyle.JustifyContent.ToString()),
            ["align-items"] = Dom.CssEnumFormatter.CssKeywordFromEnum(computedStyle.AlignItems.ToString())
        };

        return new ComputedStyleHost(props, element.NativeElement.ComputedStyle, element.NativeElement);
    }

    /// <summary>HTML §2.8.2: the legacy 'createEvent' answers by event family, and the same door is
    /// what a page-built event comes through — the family is recorded on the event so its wrapper can
    /// be stamped with the interface it names (DOM §4.5.2, UI Events §2).</summary>
    /// <summary>DOM §2.12.7: the legacy spellings are read as the interface they name, and a string
    /// that names no event at all is refused with the sentence the reference writes — the removed
    /// families ('MutationEvents', 'TextEvents') are gone from the list, so they are refused like any
    /// nonsense rather than answered with a generic event (measured).</summary>
    public object? createEvent()
        => throw new Acrux.Core.Dom.DOMException(
            "Failed to execute 'createEvent' on 'Document': 1 argument required, but only 0 present.",
            "TypeError");

    public object? createEvent(string type)
    {
        var given = type ?? "";
        var name = given.ToLowerInvariant() switch
        {
            "event" or "events" or "htmlevent" or "htmlevents" => "Event",
            "customevent" => "CustomEvent",
            "uievent" or "uievents" => "UIEvent",
            "mouseevent" or "mouseevents" => "MouseEvent",
            "keyevent" or "keyevents" or "keyboardevent" or "keyboardevents" => "KeyboardEvent",
            "focusevent" => "FocusEvent",
            "pointerevent" or "pointerevents" => "PointerEvent",
            "wheelevent" => "WheelEvent",
            "inputevent" => "InputEvent",
            "compositionevent" => "CompositionEvent",
            "dragevent" => "DragEvent",
            "touchevent" => "TouchEvent",
            "clipboardevent" => "ClipboardEvent",
            "animationevent" or "animationevents" => "AnimationEvent",
            "transitionevent" or "transitionevents" => "TransitionEvent",
            "mutationevent" => "MutationEvent",
            "closeevent" => "CloseEvent",
            "storageevent" => "StorageEvent",
            "hashchangeevent" => "HashChangeEvent",
            "popstateevent" => "PopStateEvent",
            "pagetransitionevent" => "PageTransitionEvent",
            "beforeunloadevent" => "BeforeUnloadEvent",
            "promiserejectionevent" => "PromiseRejectionEvent",
            "progressevent" => "ProgressEvent",
            _ => given.EndsWith("Event", System.StringComparison.Ordinal) && given.Length > 5
                ? given
                : throw new Acrux.Core.Dom.DOMException(
                    "Failed to execute 'createEvent' on 'Document': The provided event type ("
                    + "'" + given + "') is invalid.", "NotSupportedError")
        };
        // DOM §2.3.5 and HTML §2.8.2: an event a page made for itself is not one the engine raised,
        // and the trusted flag is the member that says which. The constructor paths write the same
        // flag over this one; the engine's own raises build the object directly, so they keep theirs.
        return new ScriptEvent(name, null) { Kind = name, isTrusted = false };
    }

    private ElementHost? WrapElement(Element? element)
    {
        if (element == null) return null;
        var engine = JavaScriptEngine.Current ?? Engine;
        if (engine?.IntegrationService != null)
            return engine.IntegrationService.WrapDomNode(element) as ElementHost;
        var host = new ElementHost(element);
        if (host.Engine == null && engine != null)
            host.Engine = engine;
        return host;
    }

    // ===== Private helpers =====

    private static Element? FindElementById(Element root, string id)
    {
        if (root.Id == id) return root;
        foreach (var child in root.Children.OfType<Element>())
        {
            var found = FindElementById(child, id);
            if (found != null) return found;
        }
        return null;
    }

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

    private static List<Element> GetElementsByNameInternal(Element root, string name)
    {
        var result = new List<Element>();
        foreach (var child in root.Children.OfType<Element>())
        {
            if (child.GetAttribute("name") == name)
                result.Add(child);
            result.AddRange(GetElementsByNameInternal(child, name));
        }
        return result;
    }

}

public class ComputedStyleHost : Acrux.Core.JavaScript.IDomPrototypeHost
{
    private readonly Dictionary<string, string> _properties;
    private readonly ComputedStyle? _style;
    private readonly Acrux.Core.Dom.Element? _owner;
    /// <summary>True when this view reads a generated box rather than the element. A generated
    /// box has no used geometry of its own to report (measured: '::before' of a 30px-wide element
    /// answers 'auto' where the element answers its used width), and its 'content' says 'none'
    /// where an element's says 'normal'.</summary>
    private readonly bool _generatedBox;

    /// <summary>The computed style reads as the interface the page tests it against (measured:
    /// getComputedStyle(el) instanceof CSSStyleDeclaration).</summary>
    public string[] __domTypeChain => new[] { "CSSStyleDeclaration" };

    public ComputedStyleHost(Dictionary<string, string> properties, ComputedStyle? style = null,
        Acrux.Core.Dom.Element? owner = null, bool generatedBox = false)
    {
        _properties = properties ?? new Dictionary<string, string>();
        _style = style;
        _owner = owner;
        _generatedBox = generatedBox;
    }

    /// <summary>The value as this surface reports it. Only 'content' differs: a regular element
    /// that says 'none' is reported as 'normal', because on an element the property generates
    /// nothing and that is the word the reference engine uses for it (measured), while a generated
    /// box keeps the 'none' that says it draws no box at all.</summary>
    private string? ForSurface(string dashed, string? value)
    {
        if (_style != null && !_generatedBox && dashed == "content"
            && (value == null || value == "none"))
            return "normal";
        return value;
    }

    public string? getProperty(string name) => getPropertyValue(name);

    /// <summary>The names a computed style lists, in the order the reference engine lists them:
    /// every property this engine declares under its dashed name, unprefixed first and then the
    /// prefixed spellings, each group in its own order (measured: <c>item(0)</c> is
    /// <c>'accent-color'</c> and the last entry is <c>'-webkit-writing-mode'</c>, so a plain
    /// alphabetical sort over both groups is not it). A computed style is an array-like of these
    /// names rather than of the declarations a page wrote: it answers every property, and
    /// <c>length</c> is the size of this list, not of the element's style attribute.</summary>
    public static readonly string[] PropertyNames = BuildPropertyNames();

    private static string[] BuildPropertyNames()
    {
        var plain = new List<string>();
        var prefixed = new List<string>();
        foreach (var id in System.Enum.GetValues<Acrux.Core.Css.Properties.CssPropertyId>())
        {
            // The enum carries its own bookkeeping members (MaxProperties and the like) at the
            // end of the list; they are counts, not properties, and must not be listed.
            if ((int)id <= 0
                || id >= Acrux.Core.Css.Properties.CssPropertyId.MaxProperties) continue;
            var name = Acrux.Core.Css.Properties.CssPropertyIdExtensions.ToString(id);
            if (string.IsNullOrEmpty(name)) continue;
            (name[0] == '-' ? prefixed : plain).Add(name);
        }
        plain.Sort(System.StringComparer.Ordinal);
        prefixed.Sort(System.StringComparer.Ordinal);
        // 'float' is a reserved word in JavaScript, and the IDL names the member 'cssFloat'.
        plain.Add("float");
        plain.AddRange(prefixed);
        return System.Linq.Enumerable.Distinct(plain).ToArray();
    }

    /// <summary>How many properties a computed style reports. A view that has no style behind it —
    /// a detached element, or a name that is no pseudo-element — reports nothing, and the property
    /// list goes with the values (measured: both answers 0 where an element in the tree lists the
    /// engine's whole property set).</summary>
    public int length => _style == null ? 0 : PropertyNames.Length;

    /// <summary>The name at an index; past either end the empty string, which is what the IDL's
    /// DOMString return gives (measured for an inline block, and the same rule the declaration
    /// object follows).</summary>
    public string item(int index) =>
        _style == null || index < 0 || index >= PropertyNames.Length ? "" : PropertyNames[index];

    /// <summary>Numeric indexing of a computed style: <c>getComputedStyle(el)[0]</c> is
    /// <c>item(0)</c>. An integer indexer is what makes that work through the interop; a string
    /// indexer would have swallowed every other member read, which is a mistake this engine has
    /// made before.</summary>
    public string this[int index] => item(index);

    /// <summary>A computed style has no serialisation of its own (CSSOM §7): the reference engine
    /// answers the empty string, whatever the element's style attribute holds (measured).</summary>
    public string cssText => "";


    /// <summary>CSSOM: a property the declaration block does not carry reads back as the
    /// empty string, never as null.</summary>
    public string getPropertyValue(string name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        // CSS Variables 1 §4: a custom property is a property of the computed style, and what it
        // reads back is the value the cascade substituted — '14pt' for '--a: var(--b)' written beside
        // '--b: 14pt' (measured). A name nothing on the element or its ancestors answers reads back
        // as the empty string, like any property with no value.
        if (name.StartsWith("--", StringComparison.Ordinal) && _style != null)
            return _style.GetCustomProperty(name[2..]) ?? "";
        // A name the reference engine does not declare has no value to read, whatever this engine
        // stores under it: the prefix is part of the property's identity here, and folding it away
        // (as the canonicaliser does for the cascade) would make 'text-security' answer for a page
        // that wrote '-webkit-text-security'. Measured: the unprefixed read is the empty string.
        if (Acrux.Core.Css.Resolver.CssPropertyTraits.IsEngineOnlyName(name)) return "";
        var lower = Acrux.Core.Css.Properties.CssPropertyIdExtensions.CanonicalName(name.ToLowerInvariant());
        // The serialiser is the measured surface for every property it knows, so it answers
        // first; the hand-written map is only a fallback for a name it leaves out. Reading the
        // map first would keep its older spellings ('align-items: flex-end' for an authored
        // 'end', a border width that ignores 'border-style: none') alive.
        if (_style != null)
        {
            var serialized = Acrux.Core.Dom.Animations.ComputedValueSerializer.Get(_style, lower, includeShorthands: true);
            if (serialized != null)
                return ForSurface(lower, UsedValue(lower, serialized) ?? serialized) ?? "";
        }
        return ForSurface(lower, _properties.TryGetValue(lower, out var value) ? value : null) ?? "";
    }

    /// <summary>The value as the reference engine would print it: the serialiser's text, put onto
    /// the box it belongs to. Two kinds of change happen here. Addresses are absolute (see
    /// <see cref="ResolveUrls"/>), which needs the document but no layout. And a few values are
    /// reported as the box's <c>used</c> value rather than the value the page wrote (measured): a
    /// box size left 'auto' answers with the size layout gave it — the content box, so a padded
    /// box still reports its authored content width — and 'transform-origin' answers in pixels
    /// from the border box's top-left corner, the only box a percentage of the origin resolves
    /// against. Those need a layout object, which an inline, a detached element or a read before
    /// the first layout does not have; they keep the serialiser's text.</summary>
    private string? UsedValue(string name, string text)
    {
        // Addresses are still absolute for a generated box, so the url pass runs; what it has no
        // part in is the geometry — a generated box reports no used value, and its sizes are what
        // the page wrote, which for 'width'/'height' is the initial 'auto' (measured).
        if (_generatedBox) return ResolveUrls(text);
        var withAddresses = ResolveUrls(text);
        var box = _owner?.LayoutBox;
        if (box == null) return withAddresses == text ? null : withAddresses;
        switch (name)
        {
            // A box size is the one number the computed surface reports in layout units, and in
            // pixels even when the page wrote a percentage (measured: 'width: 33.3px' reads back
            // '33.2969px', 'width: 25%' of a 400px box reads '100px', and 'width: auto' reads the
            // content box the layout produced). A percentage we cannot resolve yet — the box the
            // reference engine measures it against is the containing block's, which this surface
            // does not look at — stays the authored percentage.
            // The logical pair reports the used value of the physical side it selects, exactly as
            // its twin does (CSS Logical 1 §4.2; measured: 'inline-size: 50%' and 'width: 50%'
            // answer the same number, where the name alone decided whether the layout was asked).
            // Which box the surface reports follows 'box-sizing': a page that asked for its sizes
            // in border boxes gets border boxes back (CSS Sizing 3 §4.1; measured in a 300px block —
            // 'box-sizing: border-box; padding: 8px' reads width '300px' and height '16px' where the
            // same box without the keyword reads its content '284px' and '0px', and a 'width: 50%'
            // border box reads '150px', the box it asked for, not the 134px left for its content).
            case "width": case "inline-size": return SizeUsed(text, UsedInline(box));
            case "height": case "block-size": return SizeUsed(text, UsedBlock(box));
            case "margin-top": case "margin-right": case "margin-bottom": case "margin-left":
            case "padding-top": case "padding-right": case "padding-bottom": case "padding-left":
            case "margin-block-start": case "margin-block-end":
            case "margin-inline-start": case "margin-inline-end":
            case "padding-block-start": case "padding-block-end":
            case "padding-inline-start": case "padding-inline-end":
                return SideUsed(name, text, box);
            // The logical pair shorthand says the two edges its longhands say, so each side is
            // priced the way that longhand is and the pair is then said in the shortest form that
            // means both (measured: 'margin-inline: 5%' of a 300px containing block answers '15px',
            // 'margin-block: 10%' answers '30px', and a pair whose two edges differ keeps both).
            case "margin-block": case "margin-inline":
            case "padding-block": case "padding-inline":
            {
                var sides = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (sides.Length == 0) return null;
                var start = SideUsed(name + "-start", sides[0], box) ?? sides[0];
                var end = sides.Length >= 2
                    ? SideUsed(name + "-end", sides[1], box) ?? sides[1] : start;
                return start == end ? start : start + " " + end;
            }
            // The four-side box shorthand says the four physical edges its longhands say, so each
            // edge is priced the way that longhand is and the four are said in the shortest form
            // that means all (measured: 'margin: calc(10px + 5%)' of a ~1000px containing block
            // answers '60.4px', one value, never 'calc(5% + 10px)' with the '%' left in it).
            case "margin": case "padding":
                // Each edge is priced the way its own longhand is, then the four are said in the
                // shortest form that means all (measured: 'margin: calc(10px + 5%)' of a ~1000px
                // containing block answers '60.4px', one value, never 'calc(5% + 10px)' with the
                // '%' left in it). The split is top-level only, so 'calc(10px + 5%)' stays one
                // token.
                return BoxUsed(name, text, box);            // A positioned box's inset reports the offset layout will apply, so its percentage is
            // priced against the containing block (CSS 2.1 §10.5/§10.6: the vertical pair against
            // its height, the horizontal pair against its width). A static box moves nothing, so its
            // inset keeps the serialiser's text with the '%' left in it (measured).
            case "top": case "bottom":
            case "inset-block-start": case "inset-block-end":
                return InsetUsed(name, text, box, vertical: true);
            case "left": case "right":
            case "inset-inline-start": case "inset-inline-end":
                return InsetUsed(name, text, box, vertical: false);

            case "transform-origin":
            case "perspective-origin":
                return TransformOriginUsed(text, LayoutUnit(box.BorderBox.Width),
                    LayoutUnit(box.BorderBox.Height)) ?? withAddresses;

            case "transform":
            {
                // A translate() percentage is measured against the element's own border box, so the
                // computed matrix is only right once the box has been laid out (CSS Transforms 2 §4;
                // measured: 'translate(10%, 20%)' on a 100x50 box reads
                // 'matrix(1, 0, 0, 1, 10, 10)'). With no percentage in the list the serialiser's own
                // answer needs nothing from here.
                var authored = _style?.Transform;
                if (string.IsNullOrEmpty(authored)
                    || !authored.Contains('%', StringComparison.Ordinal)) return withAddresses;
                return Acrux.Core.Dom.Animations.ComputedValueSerializer.TransformText(
                    Acrux.Core.Css.TransformParser.ResolveTranslatePercentages(authored,
                        box.BorderBox.Width, box.BorderBox.Height));
            }
            default:
                return withAddresses == text ? null : withAddresses;
        }
    }

    /// <summary>The inline size the surface reports for this box: its content box, or its border
    /// box when the page asked for its sizes that way (see the 'width' case above).</summary>
    private float UsedInline(Acrux.Core.Dom.LayoutBox box) =>
        _style != null && _style.BoxSizing == Acrux.Core.Dom.BoxSizingType.BorderBox
            ? box.BorderBox.Width : box.ContentBox.Width;

    private float UsedBlock(Acrux.Core.Dom.LayoutBox box) =>
        _style != null && _style.BoxSizing == Acrux.Core.Dom.BoxSizingType.BorderBox
            ? box.BorderBox.Height : box.ContentBox.Height;

    /// <summary>One box size on the computed surface: the used value where the authored value was
    /// 'auto', a sizing keyword or carried a percentage, the authored pixel value snapped to a
    /// layout unit otherwise. A keyword says which box the layout was told to fill, so it is worth
    /// whatever that produced (measured: 'width: stretch' in a 300px block answers '300px' and
    /// 'height: stretch' answers the block's 100px, exactly as 'auto' answers the box it made).</summary>
    private static string? SizeUsed(string text, float used)
    {
        if (text == "auto" || Acrux.Core.Dom.SizingKeywordLength.For(text) != null)
            return Px(LayoutUnit(used));
        if (text.EndsWith("px") && TryNumber(text.Substring(0, text.Length - 2), out var px))
            return Px(LayoutUnit((float)px));
        // A box size is reported as the number the layout produced whatever the page wrote, so a
        // percentage needs no base of its own once the box exists (measured: 'width: calc(1px + 1%)'
        // answers one number, and 'width: 25%' of a 400px containing block answers '100px').
        if (text.IndexOf('%') >= 0) return Px(LayoutUnit(used));
        return null;
    }

    /// <summary>A margin or padding the page wrote as a percentage: CSS 2.1 §8.3 and §8.5 resolve it
    /// against the containing block's inline size, and the computed surface reports the product
    /// (measured: 'margin-top: calc(10px + 1%)' of a 365.625px containing block is '13.6562px', never
    /// the sum with a '%' left in it). A length with no percentage in it is the serialiser's own
    /// answer and stays untouched.</summary>
    private string? SideUsed(string name, string text, Acrux.Core.Dom.LayoutBox box)
    {
        if (_style == null || text.IndexOf('%') < 0) return null;
        bool rtl = string.Equals(_style.Direction, "rtl", StringComparison.OrdinalIgnoreCase);
        var length = name switch
        {
            "margin-top" or "margin-block-start" => _style.MarginTop,
            "margin-right" => _style.MarginRight,
            "margin-bottom" or "margin-block-end" => _style.MarginBottom,
            "margin-left" => _style.MarginLeft,
            "margin-inline-start" => rtl ? _style.MarginRight : _style.MarginLeft,
            "margin-inline-end" => rtl ? _style.MarginLeft : _style.MarginRight,
            "padding-top" or "padding-block-start" => _style.PaddingTop,
            "padding-right" => _style.PaddingRight,
            "padding-bottom" or "padding-block-end" => _style.PaddingBottom,
            "padding-left" => _style.PaddingLeft,
            "padding-inline-start" => rtl ? _style.PaddingRight : _style.PaddingLeft,
            "padding-inline-end" => rtl ? _style.PaddingLeft : _style.PaddingRight,
            _ => null,
        };
        if (length == null) return null;
        // The box the percentage belongs to: the containing block the layout resolved the box's own
        // size against, its parent when that link is not filled in, and the viewport for a box whose
        // containing block is the initial one.
        var inlineSize = box.ContainingBlock?.ContentBox.Width
            ?? box.Parent?.ContentBox.Width
            ?? _style.ComputedViewportWidth;
        if (inlineSize <= 0) return null;
        return _style.ComputedLengthCss(length, percentageBase: inlineSize);
    }

    /// <summary>A four-side box shorthand the page wrote with a percentage (CSS 2.1 §8.3/§8.5):
    /// each edge is priced the way its own longhand is, then the four are said in the shortest
    /// form that means all (measured: 'margin: calc(10px + 5%)' of a ~1000px containing block
    /// answers '60.4px', one value, never 'calc(5% + 10px)' with the '%' left in it). The text is
    /// split on top-level whitespace only, so 'calc(10px + 5%)' stays one token.</summary>
    private string? BoxUsed(string name, string text, Acrux.Core.Dom.LayoutBox box)
    {
        if (_style == null || text.IndexOf('%') < 0) return null;
        var sides = SplitTopLevelSpaces(text);
        if (sides.Count == 0) return null;
        string Side(int i, string suffix)
        {
            var raw = sides[i];
            return SideUsed(name + "-" + suffix, raw, box) ?? raw;
        }
        var top = Side(0, "top");
        var right = sides.Count >= 2 ? Side(1, "right") : top;
        var bottom = sides.Count >= 3 ? Side(2, "bottom") : top;
        var left = sides.Count >= 4 ? Side(3, "left") : right;
        if (!string.Equals(left, right, StringComparison.Ordinal))
            return $"{top} {right} {bottom} {left}";
        if (string.Equals(bottom, top, StringComparison.Ordinal))
            return string.Equals(top, right, StringComparison.Ordinal) ? top : $"{top} {right}";
        return $"{top} {right} {bottom}";
    }

    /// <summary>Split on whitespace that is not inside parentheses, so a value like
    /// 'calc(10px + 5%)' stays one token while '1px 2px' splits in two.</summary>
    private static List<string> SplitTopLevelSpaces(string text)
    {
        var parts = new List<string>();
        int depth = 0, start = -1;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (char.IsWhiteSpace(c) && depth == 0)
            {
                if (start >= 0) { parts.Add(text[start..i]); start = -1; }
            }
            else if (start < 0) start = i;
        }
        if (start >= 0) parts.Add(text[start..]);
        return parts;
    }

    /// <summary>An inset the page wrote with a percentage on a box that is actually positioned.
    /// cssom-view reports the <em>used</em> offset there, so the percentage is priced against the
    /// containing block — its height for the vertical pair, its width for the horizontal one — while
    /// a static box, which the offset does not move, keeps the authored text (measured:
    /// 'top: calc(10px + 1%)' of an absolutely positioned box in a 200px-tall block is '12px', of a
    /// static one 'calc(1% + 10px)').</summary>
    private string? InsetUsed(string name, string text, Acrux.Core.Dom.LayoutBox box, bool vertical)
    {
        if (_style == null) return null;
        if (_style.Position == Acrux.Core.Dom.PositionType.Static) return null;
        // A side the page WROTE answers the written length resolved against the containing block,
        // which is the value the reference engine prints for it (measured: an absolute box that
        // wrote all four insets '5px 6px 7px 8px' answers 5/6/7/8 — the written side, not the
        // laid-out edge distance the geometry happens to give for the side the box is not
        // anchored by). Only a side left 'auto', or a percentage (which the geometry prices to
        // the same used offset), falls through to the used offset below.
        var written = name switch
        {
            "top" or "inset-block-start" => _style.Top,
            "bottom" or "inset-block-end" => _style.Bottom,
            "left" => _style.Left,
            "right" => _style.Right,
            "inset-inline-start" => string.Equals(_style.Direction, "rtl", StringComparison.OrdinalIgnoreCase) ? _style.Right : _style.Left,
            "inset-inline-end" => string.Equals(_style.Direction, "rtl", StringComparison.OrdinalIgnoreCase) ? _style.Left : _style.Right,
            _ => null,
        };
        if (text.IndexOf('%') < 0)
        {
            // A side the page wrote as a definite length answers that written value; a side left
            // 'auto' carries an AutoLength here (the applier stores 'auto' as an AutoLength, not
            // null), which must fall through to the geometry below (measured: an absolute box
            // with 'right:6px' and no left answers left as the free space, not 'auto').
            if (written is not null and not Acrux.Core.Dom.AutoLength)
            {
                float writeBase = vertical
                    ? box.ContainingBlock?.ContentBox.Height ?? box.Parent?.ContentBox.Height
                      ?? _style.ComputedViewportHeight
                    : box.ContainingBlock?.ContentBox.Width ?? box.Parent?.ContentBox.Width
                      ?? _style.ComputedViewportWidth;
                if (writeBase > 0)
                    return _style.ComputedLengthCss(written, percentageBase: writeBase);
            }
        }
        // A side the page left 'auto' answers the USED offset from the laid-out geometry
        // (CSS 2.1 §10.3.7, measured): an absolute box that wrote only 'left: 30px' answers
        // 'right' as the containing block's content edge past the box, and a relative box
        // answers the negation of the offset it applied. A written percentage also reports the
        // geometry-derived used offset, which is the box's used inset anyway.
        var used = PositionedInsetUsed(name, box);
        if (used != null) return used;
        float baseSize = vertical
            ? box.ContainingBlock?.ContentBox.Height ?? box.Parent?.ContentBox.Height
              ?? _style.ComputedViewportHeight
            : box.ContainingBlock?.ContentBox.Width ?? box.Parent?.ContentBox.Width
              ?? _style.ComputedViewportWidth;
        if (baseSize <= 0) return null;
        bool rtl = string.Equals(_style.Direction, "rtl", StringComparison.OrdinalIgnoreCase);
        var length = name switch
        {
            "top" or "inset-block-start" => _style.Top,
            "bottom" or "inset-block-end" => _style.Bottom,
            "left" => _style.Left,
            "right" => _style.Right,
            "inset-inline-start" => rtl ? _style.Right : _style.Left,
            "inset-inline-end" => rtl ? _style.Left : _style.Right,
            _ => null,
        };
        if (length == null) return null;
        return _style.ComputedLengthCss(length, percentageBase: baseSize);
    }

    /// <summary>The USED inset of a positioned box derived from its laid-out geometry, for a side
    /// the page left 'auto'. Absolute/fixed: the box's border edge vs the containing block's
    /// content edge. Relative: the negation of the authored offset on that axis. Returns null when
    /// there is no laid-out geometry to read, so the caller falls back to the authored text.</summary>
    private string? PositionedInsetUsed(string name, Acrux.Core.Dom.LayoutBox box)
    {
        var position = _style!.Position;
        bool horizontal = name is "left" or "right" or "inset-inline-start" or "inset-inline-end";
        var cb = box.ContainingBlock ?? box.Parent;
        if (cb == null) return null;
        var cbRect = cb.ContentBox;
        var elRect = box.BorderBox;

        if (position == Acrux.Core.Dom.PositionType.Relative)
        {
            // A relative box is displaced from its static position by the offsets it wrote, and the
            // reference reports the written side of each pair POSITIVELY while the unwritten
            // opposite answers the negation of whatever displaced it — or 0 when nothing displaced
            // that axis (measured: 'left:20px' answers left 20px / right -20px; 'right:5px'
            // answers right 5px / left -5px; writing both sides answers both positive, left 20px /
            // right 5px; the axis with nothing written answers 0px on both sides). The rule is
            // per physical side, RTL included: 'right:5px' on a dir=rtl box is still right 5px.
            bool dirRtl = string.Equals(_style.Direction, "rtl", StringComparison.OrdinalIgnoreCase);
            Acrux.Core.Dom.Length? Written(bool horiz, bool end) => horiz
                ? (end ? _style.Right : _style.Left)
                : (end ? _style.Bottom : _style.Top);
            float Price(Acrux.Core.Dom.Length len) => len.ToPixels(_style.FontSize, 16, 0, 0);
            float Side(bool horiz, bool end)
            {
                if (Written(horiz, end) is { } own)
                    return Price(own);
                if (Written(horiz, !end) is { } opposite)
                    return -Price(opposite);
                return 0;
            }

            bool end = name is "right" or "bottom" or "inset-inline-end" or "inset-block-end";
            // inset-inline-* resolves against the direction; the physical pair does not.
            if (name is "inset-inline-start" or "inset-inline-end")
                end = dirRtl ? !end : end;
            return Px(Side(horizontal, end));
        }

        bool rtl = string.Equals(_style.Direction, "rtl", StringComparison.OrdinalIgnoreCase);
        bool fromEnd = name is "right" or "bottom" or "inset-inline-end";
        float inset;
        if (horizontal)
            inset = (name == "inset-inline-end" ? (rtl ? false : true) : fromEnd)
                ? cbRect.Right - elRect.Right
                : elRect.Left - cbRect.Left;
        else
            inset = fromEnd ? cbRect.Bottom - elRect.Bottom : elRect.Top - cbRect.Top;
        return Px(inset);
    }

    /// <summary>The reference engine's layout works in units of 1/64 of a CSS pixel and every
    /// used value it prints is one of those, truncated (measured: a box authored 'width: 33.3px'
    /// answers '33.2969px' — 2131/64 — and 'height: 9.7px' answers '9.6875px' — 620/64). Putting
    /// our float sizes through the same quantisation makes the same box answer the same number.</summary>
    private static double LayoutUnit(float value) => Math.Floor(value * 64) / 64;

    private static string Px(double value) =>
        Acrux.Core.Dom.Animations.CssValueTokenizer.Num(value) + "px";

    /// <summary>Rewrites every url() in a value onto the address it resolves to, in the quoted
    /// spelling the reference engine prints (measured: a layer written 'url(a.png)' reads back
    /// as 'url("file:///…/a.png")' — the address the fetch will use, not the token the page
    /// typed). A value that mentions no url() is returned untouched, so the scan is free for
    /// everything else.
    ///
    /// An address that is only a fragment is the one exception: it names something inside this
    /// document — a '&lt;filter&gt;' or a '&lt;mask&gt;' element — and resolving it against the
    /// page's own URL would describe a different resource to a script that compares the two
    /// (measured, and the same for background-image, mask-image and filter: 'url(#ff)' reads
    /// back as 'url("#ff")', while 'url(a.svg#ff)' is made absolute like any other).</summary>
    private string ResolveUrls(string text)
    {
        if (text.IndexOf("url(", StringComparison.OrdinalIgnoreCase) < 0) return text;
        string? baseText = _owner?.OwnerDocument?.Url;
        if (string.IsNullOrEmpty(baseText)) return text;
        if (!System.Uri.TryCreate(baseText, UriKind.Absolute, out var baseUri)) return text;
        var sb = new System.Text.StringBuilder(text.Length + 32);
        int i = 0;
        while (i < text.Length)
        {
            int at = text.IndexOf("url(", i, StringComparison.OrdinalIgnoreCase);
            if (at < 0) { sb.Append(text, i, text.Length - i); break; }
            sb.Append(text, i, at - i);
            int close = IndexMatchingParen(text, at + 3);
            if (close < 0) { sb.Append(text, at, text.Length - at); break; }
            var inner = text.Substring(at + 4, close - at - 4).Trim();
            if (inner.Length >= 2 && (inner[0] == '"' || inner[0] == '\'') && inner[^1] == inner[0])
                inner = inner.Substring(1, inner.Length - 2);
            sb.Append("url(\"")
              .Append(inner.StartsWith('#') ? inner : Absolute(inner, baseUri))
              .Append("\")");
            i = close + 1;
        }
        return sb.ToString();
    }

    private static string Absolute(string address, System.Uri baseUri)
    {
        if (string.IsNullOrEmpty(address)) return address;
        return System.Uri.TryCreate(baseUri, address, out var resolved)
            ? resolved.AbsoluteUri : address;
    }

    /// <summary>The index of the ')' that closes the '(' at <paramref name="open"/>, or -1.</summary>
    private static int IndexMatchingParen(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '(') depth++;
            else if (text[i] == ')' && --depth == 0) return i;
        }
        return -1;
    }

    /// <summary>The origin as pixels: '50%' of the border box's width, a length unchanged. The
    /// serialiser has already put the value into its positional form with the keywords folded onto
    /// percentages. A third value is the depth, which belongs to no axis and therefore to no box —
    /// it is only re-spelled, never resolved. Each endpoint is a layout unit of its own, so a
    /// percentage of a quantised width is quantised again on the way out (measured: '11.0879px' =
    /// 33.296875 × 33.3%).</summary>
    private static string? TransformOriginUsed(string text, double width, double height)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 4) return PositionedOriginUsed(parts, width, height);
        if (parts.Length != 2 && parts.Length != 3) return null;
        var x = OriginEndpointUsed(parts[0], width);
        var y = OriginEndpointUsed(parts[1], height);
        if (x == null || y == null) return null;
        if (parts.Length == 3)
        {
            // The depth is a <length> by grammar, so a percentage here is somebody else's value
            // and the whole used value falls back to what the serialiser printed.
            var z = OriginEndpointUsed(parts[2], 0);
            return z == null ? null : $"{x} {y} {z}";
        }
        return $"{x} {y}";
    }

    /// <summary>The four-component &lt;position&gt;: each axis is an edge keyword with a length
    /// measured from it, in either order (CSS Position 3 §5.2). Measured against a 200×0 box:
    /// 'right 10px bottom 20px' resolves to '190px -20px', 'left 10px top 20px' to '10px 20px' and
    /// 'left 10% top 20%' to '20px 0px' — so the offset is priced against the axis it sits on, the
    /// same box the keyword names rather than nothing.</summary>
    private static string? PositionedOriginUsed(string[] parts, double width, double height)
    {
        string? x = null, y = null;
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            var keyword = parts[i].ToLowerInvariant();
            bool horizontal = keyword is "left" or "right";
            double size = horizontal ? width : height;
            var length = OriginEndpointUsed(parts[i + 1], size);
            if (length == null || !TryNumber(length[..^2], out var px)) return null;
            double offset = keyword switch
            {
                "left" or "top" => px,
                "right" or "bottom" => size - px,
                "center" => size / 2 + px,
                _ => double.NaN,
            };
            if (double.IsNaN(offset)) return null;
            var resolved = Px(LayoutUnit((float)offset));
            if (horizontal) x = resolved; else y = resolved;
        }
        return x == null || y == null ? null : $"{x} {y}";
    }

    private static string? OriginEndpointUsed(string token, double size)
    {
        // The box it resolves against is a layout unit; the product of the percentage is not
        // snapped again (measured: 33.296875 × 33.3% reads back '11.0879px', not '11.0781px').
        if (token.EndsWith("%"))
        {
            if (!TryNumber(token.Substring(0, token.Length - 1), out var percent)) return null;
            return Px(percent / 100.0 * size);
        }
        if (token.EndsWith("px"))
        {
            return TryNumber(token.Substring(0, token.Length - 2), out var px)
                ? Px(LayoutUnit((float)px)) : null;
        }
        return null;
    }

    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out value);

    /// <summary>Backs the wrapper the shim installs over a computed style: every longhand is
    /// readable as a camelCase property too, and this object only has hand-written members
    /// for the ones the C# side spelled out. Null means the name is not a CSS property at
    /// all, which the wrapper reports as undefined — as distinct from the empty string a
    /// real property with no value gives.</summary>
    public string? __resolve(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        // A custom property is reached the same way as any other member of the computed style, and
        // answers the substituted value (CSS Variables 1 §4, measured). Unlike the dashed read it
        // has no empty string to give: a name nothing answers is no member at all.
        if (name.StartsWith("--", StringComparison.Ordinal))
            return _style?.GetCustomProperty(name[2..]);
        var dashed = Acrux.Core.Css.Properties.CssPropertyIdExtensions
            .CanonicalName(Hyphenate(name));
        // The same refusal the dashed read makes: a name the reference engine does not declare is
        // not a member of a computed style at all, so 'getComputedStyle(el).textSecurity' and
        // 'getComputedStyle(el)["text-security"]' are undefined rather than the value the prefixed
        // property carries (measured both).
        if (Acrux.Core.Css.Resolver.CssPropertyTraits.IsEngineOnlyName(dashed)) return null;
        // The empty block a pseudo-element read that matched nothing answers the empty string for
        // every real property, exactly as its dashed twin does (measured); a name that is no
        // property at all stays undefined.
        if (_style == null && _properties.Count == 0)
            return Acrux.Core.Css.Resolver.CssPropertyTraits.IsDeclaredProperty(dashed) ? "" : null;
        // Same precedence as getPropertyValue: the serialiser is the surface that knows the
        // computed-value model, and a camelCase read must not fall back onto the older
        // spellings the hand-built map still carries.
        if (_style != null)
        {
            var serialized = Acrux.Core.Dom.Animations.ComputedValueSerializer.Get(_style, dashed, includeShorthands: true);
            if (serialized != null) return ForSurface(dashed, UsedValue(dashed, serialized) ?? serialized);
        }
        return ForSurface(dashed, _properties.TryGetValue(dashed, out var value) ? value : null);
    }

    /// <summary>'borderTopColor' to 'border-top-color'. A name that already contains a dash
    /// is either dashed or prefixed, and for both the dash is meaningful, so only its case
    /// needs fixing.</summary>
    private static string Hyphenate(string name)
    {
        if (name.IndexOf('-') >= 0) return name.ToLowerInvariant();
        // Two spellings the IDL gives a property that the dashed form cannot express. 'float'
        // is a reserved word, so the declaration object calls it 'cssFloat'; and a legacy
        // prefixed property is reached as 'webkitAppearance', which hyphenating would put on
        // the wrong side of the dash entirely (measured: both answer the property's value).
        if (name.Equals("cssFloat", StringComparison.OrdinalIgnoreCase)) return "float";
        foreach (var prefix in new[] { "webkit", "moz", "ms", "o" })
        {
            if (name.Length > prefix.Length + 1
                && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && char.IsUpper(name[prefix.Length]))
                // The rest of the member name is camelCase like any other, so it hyphenates the
                // same way: 'webkitTextSecurity' is '-webkit-text-security' and not
                // '-webkit-textsecurity' (measured: the member answers the property's value).
                return "-" + prefix + "-" + Hyphenate(name[prefix.Length..]);
        }
        var sb = new System.Text.StringBuilder(name.Length + 8);
        foreach (var ch in name)
        {
            if (char.IsUpper(ch))
            {
                if (sb.Length > 0) sb.Append('-');
                sb.Append(char.ToLowerInvariant(ch));
            }
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    // Common camelCase shortcuts for JS consumers
    public string? width => getPropertyValue("width");
    public string? height => getPropertyValue("height");
    public string? display => getPropertyValue("display");
    public string? position => getPropertyValue("position");
    public string? boxSizing => getPropertyValue("box-sizing");
    public string? color => getPropertyValue("color");
    public string? fontFamily => getPropertyValue("font-family");
    public string? fontSize => getPropertyValue("font-size");
    public string? fontWeight => getPropertyValue("font-weight");
    public string? fontStyle => getPropertyValue("font-style");
    public string? lineHeight => getPropertyValue("line-height");
    public string? textAlign => getPropertyValue("text-align");
    public string? visibility => getPropertyValue("visibility");
    public string? overflow => getPropertyValue("overflow");
    public string? opacity => getPropertyValue("opacity");
    public string? backgroundColor => getPropertyValue("background-color");
    public string? marginTop => getPropertyValue("margin-top");
    public string? marginRight => getPropertyValue("margin-right");
    public string? marginBottom => getPropertyValue("margin-bottom");
    public string? marginLeft => getPropertyValue("margin-left");
    public string? paddingTop => getPropertyValue("padding-top");
    public string? paddingRight => getPropertyValue("padding-right");
    public string? paddingBottom => getPropertyValue("padding-bottom");
    public string? paddingLeft => getPropertyValue("padding-left");
    public string? borderTopWidth => getPropertyValue("border-top-width");
    public string? borderRightWidth => getPropertyValue("border-right-width");
    public string? borderBottomWidth => getPropertyValue("border-bottom-width");
    public string? borderLeftWidth => getPropertyValue("border-left-width");
}

public class DocumentFragmentHost : IDomPrototypeHost
{
    private readonly DocumentFragment _fragment;

    public DocumentFragmentHost(DocumentFragment fragment) => _fragment = fragment;

    internal DocumentFragment NativeFragment => _fragment;

    public string nodeName => "#document-fragment";
    public int nodeType => 11;
    public string? __domType => "DocumentFragment";
    public string baseURI => NodeBaseUri.For(_fragment);
    // Virtual because the shadow root is the same shape with one more interface on the end of its
    // chain, and it is the chain that decides the prototype the page sees.
    public virtual string[] __domTypeChain => new[] { "EventTarget", "Node", "DocumentFragment" };

    public override string ToString() => DomHostString.Tagged(this);

    /// <summary>HTML §13.2.5.114: the markup is parsed in the context of a nominal parent — a fragment
    /// parses as though it were in the body, a shadow root as though it were in its host's tag, so the
    /// elements the host would not allow are dropped the same way the parser drops them for a host of
    /// that tag. Reading writes back the children the node holds (ParentNode's own rule, §5.5).</summary>
    public string? innerHTML
    {
        get
        {
            var sb = new System.Text.StringBuilder();
            foreach (var child in _fragment.Children)
                ElementHost.SerializeNode(child, sb);
            return sb.ToString();
        }
        set
        {
            _fragment.Children.Clear();
            if (string.IsNullOrEmpty(value)) return;
            foreach (var child in HtmlParser.ParseFragment(value, InnerHtmlContextTag))
                _fragment.AppendChild(child);
        }
    }

    internal virtual string InnerHtmlContextTag => "body";

    public object? querySelector(string selector)
    {
        foreach (var el in EnumerateElements(_fragment))
        {
            var m = CssSelectorMatcher.FirstDescendant(el, selector, el, includeRoot: true);
            if (m != null) return Wrap(m);
        }
        return null;
    }

    public object querySelectorAll(string selector)
    {
        var list = new List<DomElement>();
        foreach (var el in EnumerateElements(_fragment))
            CssSelectorMatcher.CollectDescendants(el, selector, list, el, includeRoot: true);
        return list.Select(e => (object)Wrap(e)!).ToArray();
    }

    /// <summary>DOM §5.5 (ParentNode): every argument is put in at the end — a string becomes a text
    /// node and a fragment contributes the children it holds.</summary>
    public object? append(params object?[] nodes)
    {
        foreach (var n in nodes) InsertIntoFragment(n, atEnd: true);
        return nodes.Length > 0 ? nodes[^1] : null;
    }

    public object? prepend(params object?[] nodes)
    {
        // The list keeps its order at the front of the tree: flattened first, then laid down from its
        // last member to its first (ParentNode, §4.2.6).
        var incoming = new List<Node>();
        foreach (var n in nodes) ElementHost.CollectChildNodes(n, incoming);
        for (var i = incoming.Count - 1; i >= 0; i--)
            _fragment.InsertBefore(incoming[i], _fragment.Children.FirstOrDefault());
        return nodes.Length > 0 ? nodes[^1] : null;
    }

    /// <summary>DOM §5.5: the children the fragment held leave before the arguments are put in.</summary>
    public void replaceChildren(params object?[] nodes)
    {
        for (var i = _fragment.Children.Count - 1; i >= 0; i--) _fragment.RemoveChild(_fragment.Children[i]);
        foreach (var n in nodes) InsertIntoFragment(n, atEnd: true);
    }

    private void InsertIntoFragment(object? child, bool atEnd)
    {
        Node? node = child is string text ? new TextNode(text) : ElementHost.UnwrapNode(child);
        if (node == null) return;
        if (node is Acrux.Core.Dom.DocumentFragment contributed)
        {
            foreach (var moved in contributed.Children.ToList())
            {
                if (atEnd) _fragment.AppendChild(moved);
                else _fragment.InsertBefore(moved, _fragment.Children.FirstOrDefault());
            }
            return;
        }
        if (atEnd) _fragment.AppendChild(node);
        else _fragment.InsertBefore(node, _fragment.Children.FirstOrDefault());
    }

    // A document fragment is a Node, so the whole mutation surface it is used through —
    // building up a subtree before inserting it — has to answer, not just 'append'.
    public object appendChild(object? child)
    {
        var node = ElementHost.UnwrapNode(child);
        if (node == null)
            throw new DOMException("The node to be appended is not a node of this document.", "NotFoundError");
        if (node is Acrux.Core.Dom.DocumentFragment f)
            foreach (var moved in f.Children.ToList()) _fragment.AppendChild(moved);
        else _fragment.AppendChild(node);
        return child!;
    }

    public object insertBefore(object? newChild, object? refChild)
    {
        var node = ElementHost.UnwrapNode(newChild);
        if (node == null)
            throw new DOMException("The node to be inserted is not a node of this document.", "NotFoundError");
        Node? refNode = refChild == null ? null : ElementHost.UnwrapNode(refChild);
        if (node is Acrux.Core.Dom.DocumentFragment f)
            foreach (var moved in f.Children.ToList()) _fragment.InsertBefore(moved, refNode);
        else _fragment.InsertBefore(node, refNode);
        return newChild!;
    }

    public object removeChild(object? child)
    {
        var node = ElementHost.UnwrapNode(child);
        if (node == null)
            throw new DOMException("The node to be removed is not a child of this node.", "NotFoundError");
        _fragment.RemoveChild(node);
        return child!;
    }

    public object replaceChild(object? newChild, object? oldChild)
    {
        var newNode = ElementHost.UnwrapNode(newChild);
        var oldNode = ElementHost.UnwrapNode(oldChild);
        if (newNode == null || oldNode == null)
            throw new DOMException("The node to be replaced is not a child of this node.", "NotFoundError");
        _fragment.ReplaceChild(newNode, oldNode);
        return oldChild!;
    }

    public object? getElementById(string id)
    {
        foreach (var el in EnumerateElements(_fragment))
            if (el.Id == id) return Wrap(el);
        return null;
    }

    public object[] children => EnumerateElements(_fragment).Select(e => (object)Wrap(e)!).ToArray();

    public object[] childNodes
    {
        get
        {
            var r = new List<object>();
            foreach (var n in _fragment.Children)
                r.Add(WrapAnyNode(n)!);
            return r.ToArray();
        }
    }

    public int childElementCount => EnumerateElements(_fragment).Count();

    // A fragment is a Node, so the tree reads a page makes after 'extractContents' or while it
    // builds a subtree up answer the same as an element's do (DOM §3.7).
    public object? ownerDocument => WrapAnyNode(_fragment.OwnerDocument);
    public object? parentElement => _fragment.ParentElement == null ? null : WrapAnyNode(_fragment.ParentElement);
    // ParentNode's element reads, which a template's content is used through more than anywhere
    // else in the platform (§4.12.3): 'content.firstElementChild' is the idiom a page clones by.
    public object? firstElementChild
    {
        get
        {
            foreach (var child in _fragment.Children)
                if (child is DomElement) return WrapAnyNode(child);
            return null;
        }
    }
    public object? lastElementChild
    {
        get
        {
            for (var i = _fragment.Children.Count - 1; i >= 0; i--)
                if (_fragment.Children[i] is DomElement) return WrapAnyNode(_fragment.Children[i]);
            return null;
        }
    }
    public object? firstChild => WrapAnyNode(_fragment.FirstChild);
    public object? lastChild => WrapAnyNode(_fragment.LastChild);
    public object? parentNode => WrapAnyNode(_fragment.ParentNode);
    public object? nextSibling => WrapAnyNode(_fragment.NextSibling);
    public object? previousSibling => WrapAnyNode(_fragment.PreviousSibling);
    public bool hasChildNodes() => _fragment.Children.Count > 0;
    public string? nodeValue { get => null; set { } }
    public void remove() => _fragment.Remove();
    public void normalize() => _fragment.Normalize();

    // DOM §2.7: a fragment — and the shadow root built from one — is an EventTarget like any other node,
    // and the engine's walk now reaches a shadow root of its own. Its listeners are booked here, in the
    // bag the node holds, so the rules the element and the document already keep (the leg a listener
    // belongs to, 'once' taking it out after it ran, an aborted controller taking it out before) are the
    // same bridge for every node rather than a list kept per side (§2.9, §3.4).
    private JsEventListenerBridge? _nodeBridge;

    private JsEventListenerBridge? NodeBridge(JavaScriptEngine? engine)
    {
        if (engine == null) return null;
        return _nodeBridge ??= new JsEventListenerBridge(engine.IntegrationService?.Facade!);
    }

    public void addEventListenerFlags(string type, object callback, bool useCapture, bool once,
        bool passive, int signalToken)
    {
        var engine = JavaScriptEngine.Current;
        NodeBridge(engine)?.AddListener(type, callback, useCapture, once,
            passive: passive, signal: null, signalToken: signalToken);
    }

    public void removeEventListener(string type, object callback)
        => removeEventListener(type, callback, null);

    public void removeEventListener(string type, object callback, object? options)
    {
        var engine = JavaScriptEngine.Current;
        var bridge = NodeBridge(engine);
        if (bridge == null || callback == null) return;
        var capture = options switch
        {
            bool b => b,
            _ => ElementHost.ReadEngineOption(engine, options, "capture"),
        };
        bridge.RemoveListener(type, callback, capture);
    }

    public object dispatchEvent(object evt)
    {
        var engine = JavaScriptEngine.Current;
        if (evt is not ScriptEvent scriptEvt)
            throw new DOMException("Failed to execute 'dispatchEvent' on 'EventTarget': parameter 1 "
                                   + "is not of type 'Event'.", "TypeError");
        // The node is its own target: there is no tree above a fragment to walk, so the one leg runs
        // every listener it was given, in the order they were put down (§2.9, §2.12).
        scriptEvt.BeginDispatch();
        scriptEvt.target = this;
        scriptEvt.currentTarget = this;
        scriptEvt.eventPhase = 2;
        NodeBridge(engine)?.DispatchEvent(scriptEvt.type, scriptEvt);
        scriptEvt.EndDispatch();
        return !scriptEvt.defaultPrevented;
    }

    /// <summary>One leg of a walk that started below this node (DOM §2.9): leg 1 is the way in, leg 2
    /// the node the event was sent to and leg 3 the way back out.</summary>
    internal void InvokeNodeListeners(ScriptEvent evt, int phase)
    {
        var bridge = NodeBridge(JavaScriptEngine.Current);
        if (bridge == null) return;
        if (phase == 1) bridge.InvokeCapturePhase(evt.type, evt);
        else if (phase == 3) bridge.InvokeBubblePhase(evt.type, evt);
        else bridge.DispatchEvent(evt.type, evt);
    }

    public object cloneNode(bool deep = false)
        => JsIntegrationService.WrapAny(_fragment.CloneNode(deep)) ?? this;

    public string? textContent
    {
        get
        {
            var sb = new System.Text.StringBuilder();
            CollectText(_fragment, sb);
            return sb.ToString();
        }
        set
        {
            _fragment.Children.Clear();
            if (!string.IsNullOrEmpty(value))
                _fragment.AppendChild(new Acrux.Core.Dom.TextNode(value));
        }
    }

    private static void CollectText(Acrux.Core.Dom.Node node, System.Text.StringBuilder sb)
    {
        if (node is Acrux.Core.Dom.TextNode tn) sb.Append(tn.TextContent);
        foreach (var child in node.Children) CollectText(child, sb);
    }

    private static IEnumerable<DomElement> EnumerateElements(Acrux.Core.Dom.Node root)
    {
        foreach (var child in root.Children)
        {
            if (child is DomElement el)
            {
                yield return el;
                foreach (var d in EnumerateElements(el)) yield return d;
            }
        }
    }

    private object? Wrap(DomElement? el)
    {
        if (el == null) return null;
        var engine = JavaScriptEngine.Current ?? Acrux.Core.JavaScript.JavaScriptEngine.Current;
        if (engine?.IntegrationService != null)
            return engine.IntegrationService.WrapDomNode(el);
        return new ElementHost(el);
    }

    private object? WrapAnyNode(Acrux.Core.Dom.Node n) => JsIntegrationService.WrapAny(n);
}

/// <summary>DOM §4.3.4: the doctype is a node of the document, not a bundle of strings — it reads
/// its name, public and system identifiers, and it sits in the document's child list with the rest.
/// Its 'nodeValue' and 'textContent' answer null and cannot be written: a doctype has no data.</summary>
public class DocumentTypeHost : IDomPrototypeHost
{
    private readonly DocumentTypeNode _docType;

    public DocumentTypeHost(DocumentTypeNode docType)
    {
        _docType = docType;
    }

    internal DocumentTypeNode NativeNode => _docType;

    public string name => _docType.Name;
    public string publicId => _docType.PublicId ?? "";
    public string systemId => _docType.SystemId ?? "";

    public string nodeName => _docType.Name;
    public int nodeType => 10;
    public string? nodeValue => null;
    public string? textContent => null;
    public string[] __domTypeChain => new[] { "EventTarget", "Node", "DocumentType" };
    public override string ToString() => DomHostString.Tagged(this);
    public string baseURI => NodeBaseUri.For(_docType);
    public object? ownerDocument
        => JsIntegrationService.WrapAny(_docType.OwnerDocument) ?? JavaScriptEngine.Current?.IntegrationService?.Document;
    public object? parentNode => JsIntegrationService.WrapAny(_docType.Parent);
    public object? parentElement => null;
    public object? previousSibling => JsIntegrationService.WrapAny(_docType.PreviousSibling);
    public object? nextSibling => JsIntegrationService.WrapAny(_docType.NextSibling);
    public object[] childNodes => Array.Empty<object>();
    public int length => 0;
    public object? firstChild => null;
    public object? lastChild => null;
    public bool hasChildNodes() => false;
    // The two legacy collections a doctype used to hold its entities and notations in are gone from
    // the interface; the reference still answers null for them, so a page that looks finds nothing
    // rather than an undefined member.
    public object? entities => null;
    public object? notations => null;
    public object? cloneNode(bool deep = false) => JsIntegrationService.WrapAny(_docType.CloneNode(deep));
    public void remove() => _docType.Parent?.RemoveChild(_docType);
    public void normalize() => _docType.Normalize();
}

/// <summary>DOM §4.3.3: the attribute list of an element is live and array-like — 'el.attributes[0]'
/// and 'el.attributes.length' read the current set, and every position answers the same Attr object
/// 'getNamedItem' gives for that name.</summary>
public class NamedNodeMapHost : IList, IDomPrototypeHost
{
    private readonly DomElement _element;

    public NamedNodeMapHost(DomElement element)
    {
        _element = element;
    }

    public int length => Names().Count;
    public int Length => Names().Count;

    public override string ToString() => DomHostString.Tagged("NamedNodeMap");

    public string? __domType => "NamedNodeMap";
    public string[] __domTypeChain => new[] { "NamedNodeMap" };

    public object? this[int index]
    {
        get => item(index);
        set => throw new NotSupportedException();
    }

    public object? item(int index)
    {
        var names = Names();
        return index >= 0 && index < names.Count ? AttributeHost.For(_element, names[index]) : null;
    }

    public object? getNamedItem(string name)
    {
        // NamedNodeMap answers Attr nodes, not the attribute's string value — a page that reads
        // getNamedItem('id').value would otherwise find 'value' on a plain string.
        if (!_element.HasAttribute(name)) return null;
        return AttributeHost.For(_element, name);
    }

    /// <summary>DOM §4.2.1: the namespaced getter is looked up by the namespace and the local name,
    /// not by the spelling the page wrote the attribute in — an attribute put on as 'x:y' under a
    /// namespace is found as 'y' with that namespace, and the same Attr object comes back.</summary>
    public object? getNamedItemNS(string? ns, string name)
    {
        var stored = _element.FindAttributeName(ns, name);
        return stored == null ? null : AttributeHost.For(_element, stored);
    }

    public object? setNamedItem(object attr) => ElementHost.SetAttributeOn(_element, attr);

    /// <summary>DOM §4.2.1: the namespaced setter is the same operation — a name brought without a
    /// prefix is put on under the namespace it carries, and the attribute it replaces is handed back.</summary>
    public object? setNamedItemNS(object attr) => ElementHost.SetAttributeOn(_element, attr);

    public object? removeNamedItem(string name)
    {
        if (!_element.HasAttribute(name))
            throw new DOMException("The named item does not exist.", "NotFoundError");
        var removed = AttributeHost.For(_element, name);
        AttributeHost.Release(removed);
        _element.RemoveAttribute(name);
        return removed;
    }

    public object? removeNamedItemNS(string? ns, string name)
    {
        var stored = _element.FindAttributeName(ns, name);
        if (stored == null)
            throw new DOMException("The named item does not exist.", "NotFoundError");
        var removed = AttributeHost.For(_element, stored);
        AttributeHost.Release(removed);
        _element.RemoveAttribute(stored);
        return removed;
    }

    public IEnumerator GetEnumerator() => Names().Select(n => (object?)AttributeHost.For(_element, n)).ToList().GetEnumerator();

    public int Count => Names().Count;
    public bool IsReadOnly => true;
    public bool IsFixedSize => true;
    public bool IsSynchronized => false;
    public object SyncRoot => this;

    public int Add(object? value) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
    public bool Contains(object? value) => Names().Any(n => ReferenceEquals(AttributeHost.For(_element, n), value));
    public int IndexOf(object? value)
    {
        var names = Names();
        for (var i = 0; i < names.Count; i++)
            if (ReferenceEquals(AttributeHost.For(_element, names[i]), value)) return i;
        return -1;
    }
    public void Insert(int index, object? value) => throw new NotSupportedException();
    public void Remove(object? value) => throw new NotSupportedException();
    public void RemoveAt(int index) => throw new NotSupportedException();
    public void CopyTo(Array array, int index) => ToArray().CopyTo(array, index);

    public object?[] ToArray() => Names().Select(n => (object?)AttributeHost.For(_element, n)).ToArray();

    private List<string> Names()
    {
        // The element keeps its attributes in insertion order, which is the order the list reads.
        return _element.Attributes.Keys.ToList();
    }
}

/// <summary>DOM §4.3: an attribute the page holds is one object per (element, name) for as long
/// as it is attached, and reading or writing 'value' goes to the element's attribute — not to a
/// copy taken when the page looked at it. A removal hands back the attribute it took off, with
/// the value it held, and that one is detached: it answers its own value from then on.</summary>
public class AttributeHost : IDomPrototypeHost
{
    private static readonly ConditionalWeakTable<DomElement, Dictionary<string, AttributeHost>> _views = new();

    private DomElement? _owner;
    private DomDocument? _document;
    private string? _detached;
    private bool _released;

    public string name { get; }
    public bool specified => true;
    public bool isId => name.Equals("id", StringComparison.OrdinalIgnoreCase);
    public string? namespaceURI { get; internal set; }

    public string nodeName => name;

    /// <summary>DOM §4.2: an attribute is a node, and a leaf — the child reads answer the empty the
    /// way every other leaf's do (measured: 'attribute.childNodes.length' is 0), while its parent is
    /// nothing at all and only 'ownerElement' names where it hangs.</summary>
    private JsNodeList? _attrList;
    public JsNodeList childNodes => _attrList ??= new JsNodeList(JavaScriptEngine.Current);
    public object? firstChild => null;
    public object? lastChild => null;
    public bool hasChildNodes() => false;

    // DOM §4.3.3: the two halves of an attribute's name. An attribute that carries a namespace is
    // split at its first ':' — 'x:y' is prefix 'x', local name 'y'; one the parser made in an HTML
    // document is not split at all, so 'xml:lang' keeps its whole local name and has no prefix
    // (measured).
    public string localName => namespaceURI == null ? name : LocalPart(name);
    public string? prefix => namespaceURI == null ? null : PrefixPart(name);
    public int nodeType => 2;
    public string? textContent { get => value; set => this.value = value; }
    /// <summary>DOM §4.3.3: an attribute's node value is the attribute's value — reading it answers the
    /// same string 'value' does, and writing it writes the attribute through the element that holds it.</summary>
    public string? nodeValue { get => value; set => this.value = value; }
    public string[] __domTypeChain => new[] { "EventTarget", "Node", "Attr" };
    // DOM §4.2.1: an attribute's node document is its element's, and the base URI is read from there
    // — an attribute that belongs to no element yet still has the document that made it.
    public string baseURI => NodeBaseUri.For((Acrux.Core.Dom.Node?)_owner ?? _document);
    public object? ownerElement => _owner != null && !_released ? JsIntegrationService.WrapAny(_owner) : null;

    /// <summary>DOM §4.4.1: an attribute carries the same position bitmask any node does, and its
    /// relation to its own element is CONTAINS|FOLLOWING (20) from the element and
    /// CONTAINED_BY|PRECEDING (10) from the attribute. The attribute is not a Node in the engine's
    /// type tree, so it unwraps to its owner element and answers the comparison from there.</summary>
    public int compareDocumentPosition(object? other)
    {
        var self = _owner ?? (Acrux.Core.Dom.Node?)_document;
        if (self == null) return 0;
        return ElementHost.NodePositionOf(self, ElementHost.UnwrapNode(other));
    }

    /// <summary>DOM §4.3.3: an attribute belongs to a document whether or not an element holds it,
    /// and taking it off the element does not take it off the document — 'createAttribute' gives it
    /// the document that made it. It is the page's own 'document', not a second wrapper of it.</summary>
    public object? ownerDocument
        => JsIntegrationService.WrapAny(_owner?.OwnerDocument ?? _document)
           ?? JavaScriptEngine.Current?.IntegrationService?.Document;

    public override string ToString() => DomHostString.Tagged("Attr");

    internal AttributeHost(DomElement? owner, string name, string? ns = null)
    {
        _owner = owner;
        this.name = name;
        namespaceURI = ns;
    }

    /// <summary>A detached attribute: 'document.createAttribute' makes one, and it answers its
    /// own value until an element takes it.</summary>
    public AttributeHost(string name, string? value = null, string? ns = null, DomDocument? document = null)
        : this((DomElement?)null, name, ns)
    {
        _detached = value;
        _document = document;
    }

    public string? value
    {
        get => _released ? _detached : (_owner != null ? _owner.GetAttribute(name) : _detached);
        set
        {
            if (_released || _owner == null) _detached = value;
            else _owner.SetAttribute(name, value ?? "");
        }
    }

    internal DomElement? NativeOwner => _owner;
    internal DomDocument? NativeDocument => _document;
    internal bool IsAttached => _owner != null && !_released && _owner.HasAttribute(name);

    /// <summary>The attribute of an element, the same object every time while it is attached.</summary>
    internal static AttributeHost For(DomElement element, string name)
    {
        var map = _views.GetValue(element, _ => new Dictionary<string, AttributeHost>(StringComparer.Ordinal));
        if (!map.TryGetValue(name, out var view) || view._released)
        {
            // The element remembers which namespace each attribute was set under, and an attribute
            // read back out of the element is the same object whether the page came at it by its
            // qualified name or by its namespace and local name.
            view = new AttributeHost(element, name,
                element.AttributeNamespaces.TryGetValue(name, out var ns) ? ns : null);
            map[name] = view;
        }
        return view;
    }

    private static string LocalPart(string name)
    {
        var at = name.IndexOf(':');
        return at < 0 ? name : name[(at + 1)..];
    }

    private static string? PrefixPart(string name)
    {
        var at = name.IndexOf(':');
        return at <= 0 ? null : name[..at];
    }

    /// <summary>Takes a detached attribute onto an element, so the element answers the very
    /// object the page passed in.</summary>
    internal static void Attach(DomElement element, AttributeHost attr)
    {
        var map = _views.GetValue(element, _ => new Dictionary<string, AttributeHost>(StringComparer.Ordinal));
        attr._owner = element;
        attr._document = element.OwnerDocument;
        attr._detached = null;
        attr._released = false;
        map[attr.name] = attr;
    }

    /// <summary>Takes the attribute off the element that owned it: the page that held the object
    /// keeps reading the value it had.</summary>
    internal static void Release(object? attr)
    {
        if (attr is not AttributeHost host || host._owner == null) return;
        host._detached = host._owner.GetAttribute(host.name);
        host._released = true;
        if (_views.TryGetValue(host._owner, out var map)
            && map.TryGetValue(host.name, out var current) && ReferenceEquals(current, host))
            map.Remove(host.name);
    }
}

/// <summary>The object 'document.implementation' answers (DOM §3.3, HTML). It builds fresh,
/// detached documents — an HTML one with the root/head/body/title a page expects to find.</summary>
public class DOMImplementationHost : IDomPrototypeHost
{
    private readonly JavaScriptEngine? _engine;
    public DOMImplementationHost(JavaScriptEngine? engine) => _engine = engine;

    // The wrapper the page reads carries the interface it belongs to, so the tag, the constructor and
    // the 'instanceof' answer all come from the DOMImplementation level (measured: [object
    // DOMImplementation]).
    public string? __domType => "DOMImplementation";
    string[] IDomPrototypeHost.__domTypeChain => new[] { "DOMImplementation" };

    public override string ToString() => DomHostString.Tagged(this);

    public bool hasFeature(string? feature, object? version = null) => true;

    public DocumentTypeHost createDocumentType(string qualifiedName, string? publicId = null, string? systemId = null)
    {
        DomNames.RequireDocumentTypeName(qualifiedName, "createDocumentType", "DOMImplementation");
        // Wrapped, not built here: the doctype a page hands to 'createDocument' has to be the same
        // object it reads back from 'doc.doctype' and from the child list (DOM §2.8).
        return (DocumentTypeHost)JsIntegrationService.WrapAny(
            new DocumentTypeNode(publicId, systemId, qualifiedName))!;
    }

    public object createDocument(string? ns, string? qualifiedName, object? doctype = null)
    {
        if (!string.IsNullOrEmpty(qualifiedName))
            DomNames.RequireQualifiedName(qualifiedName, "createDocument", "DOMImplementation", element: true);
        var doc = new Document();
        // A document the implementation makes is not navigated to, and the reference still gives it
        // the URL an empty browsing context has — which is what 'baseURI' and 'URL' read back.
        doc.Url = "about:blank";
        // A document made through 'createDocument' is an XML one, and the interface the page reads
        // back ('contentType', and what a CDATA section costs it) follows from that (§3.3).
        doc.ContentType = ns == "http://www.w3.org/1999/xhtml"
            ? "application/xhtml+xml" : "application/xml";
        // The doctype the page hands over is put on before the root element (§3.3).
        if (UnwrapDocumentType(doctype) is DocumentTypeNode dt) doc.AppendChild(dt);
        if (!string.IsNullOrEmpty(qualifiedName))
        {
            var root = doc.CreateElementNS(ns, qualifiedName);
            doc.AppendChild(root);
            doc.DocumentElement = root;
        }
        // Wrapped, not built here, so the document the page holds is the one every node it contains
        // names as its own (DOM §2.8).
        return JsIntegrationService.WrapAny(doc) ?? new DocumentHost(doc) { Engine = _engine };
    }

    private static DocumentTypeNode? UnwrapDocumentType(object? value) => value switch
    {
        DocumentTypeHost host => host.NativeNode,
        DocumentTypeNode node => node,
        _ => null
    };

    public object createHTMLDocument(string? title = null)
    {
        var doc = new Document();
        doc.Url = "about:blank";
        // An HTML document made by the implementation carries its doctype, the way the parser's
        // does — a page that reads 'other.doctype.name' after creating one expects 'html'.
        doc.AppendChild(new DocumentTypeNode(null, null, "html"));
        var html = doc.CreateElement("html");
        doc.AppendChild(html);
        doc.DocumentElement = html;
        var head = doc.CreateElement("head");
        html.AppendChild(head);
        // 'head' is a property of the document like 'body', not something walked out of the tree:
        // a document built here otherwise answered 'other.head' null even though the element was in it.
        doc.Head = head;
        if (!string.IsNullOrEmpty(title))
        {
            var titleEl = doc.CreateElement("title");
            titleEl.TextContent = title;
            head.AppendChild(titleEl);
            doc.Title = title;
        }
        var body = doc.CreateElement("body");
        html.AppendChild(body);
        // The document's body is a property of the document, not something read back out of the tree,
        // so a document built here had no body until it was written down: 'other.body' answered null
        // and every range the page then tried to put in the new document was refused for it.
        doc.Body = body;
        return JsIntegrationService.WrapAny(doc) ?? new DocumentHost(doc) { Engine = _engine };
    }
}
