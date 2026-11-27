namespace Acrux.Core.Dom.Html;

/// <summary>
/// HTML element factory, mirroring Blink's HTMLElementFactory.
/// Maps each HTML tag name to its specialized element class per the HTML spec.
/// Unknown/deprecated tags fall back to HtmlElement or HTMLUnknownElement.
/// </summary>
public static class HtmlElementFactory
{
    public delegate HtmlElement Constructor(string tagName);

    private static readonly Dictionary<string, Constructor> _constructors = new(StringComparer.OrdinalIgnoreCase);

    static HtmlElementFactory()
    {
        Register("a", t => new HTMLAnchorElement(null, t));
        Register("abbr", t => new HtmlElement(t));
        Register("acronym", t => new HtmlElement(t));
        Register("address", t => new HtmlElement(t));
        Register("area", t => new HTMLAreaElement(null, t));
        Register("article", t => new HtmlElement(t));
        Register("aside", t => new HtmlElement(t));
        Register("audio", t => new HTMLAudioElement(null, t));
        Register("b", t => new HtmlElement(t));
        Register("base", t => new HTMLBaseElement(null, t));
        Register("basefont", t => new HtmlElement(t));
        Register("bdi", t => new HtmlElement(t));
        Register("bdo", t => new HtmlElement(t));
        Register("big", t => new HtmlElement(t));
        Register("blockquote", t => new HTMLQuoteElement(null, t));
        Register("body", t => new HTMLBodyElement(null, t));
        Register("br", t => new HTMLBRElement(null, t));
        Register("button", t => new HTMLButtonElement(null, t));
        Register("canvas", t => new HTMLCanvasElement(null, t));
        Register("caption", t => new HTMLTableCaptionElement(null, t));
        Register("center", t => new HtmlElement(t));
        Register("cite", t => new HtmlElement(t));
        Register("code", t => new HtmlElement(t));
        Register("col", t => new HTMLTableColElement(null, t));
        Register("colgroup", t => new HTMLTableColElement(null, t));
        Register("data", t => new HTMLDataElement(null, t));
        Register("datalist", t => new HTMLDataListElement(null, t));
        Register("dd", t => new HtmlElement(t));
        Register("del", t => new HTMLModElement(null, t));
        Register("details", t => new HTMLDetailsElement(null, t));
        Register("dfn", t => new HtmlElement(t));
        Register("dialog", t => new HTMLDialogElement(null, t));
        Register("dir", t => new HtmlElement(t));
        Register("div", t => new HTMLDivElement(null, t));
        Register("dl", t => new HTMLDListElement(null, t));
        Register("dt", t => new HtmlElement(t));
        Register("em", t => new HtmlElement(t));
        Register("embed", t => new HTMLEmbedElement(null, t));
        Register("fieldset", t => new HTMLFieldSetElement(null, t));
        Register("figcaption", t => new HtmlElement(t));
        Register("figure", t => new HtmlElement(t));
        Register("font", t => new HtmlElement(t));
        Register("footer", t => new HtmlElement(t));
        Register("form", t => new HTMLFormElement(null, t));
        Register("frame", t => new HtmlElement(t));
        Register("frameset", t => new HtmlElement(t));
        Register("h1", t => new HTMLHeadingElement(null, t));
        Register("h2", t => new HTMLHeadingElement(null, t));
        Register("h3", t => new HTMLHeadingElement(null, t));
        Register("h4", t => new HTMLHeadingElement(null, t));
        Register("h5", t => new HTMLHeadingElement(null, t));
        Register("h6", t => new HTMLHeadingElement(null, t));
        Register("head", t => new HTMLHeadElement(null, t));
        Register("header", t => new HtmlElement(t));
        Register("hgroup", t => new HtmlElement(t));
        Register("hr", t => new HTMLHRElement(null, t));
        Register("html", t => new HTMLHtmlElement(null, t));
        Register("i", t => new HtmlElement(t));
        Register("iframe", t => new HTMLIFrameElement(null, t));
        Register("img", t => new HTMLImageElement(null, t));
        Register("input", t => new HTMLInputElement(null, t));
        Register("ins", t => new HTMLModElement(null, t));
        Register("kbd", t => new HtmlElement(t));
        Register("label", t => new HTMLLabelElement(null, t));
        Register("legend", t => new HTMLLegendElement(null, t));
        Register("li", t => new HTMLLIElement(null, t));
        Register("link", t => new HTMLLinkElement(null, t));
        Register("listing", t => new HTMLPreElement(null, t));
        Register("main", t => new HtmlElement(t));
        Register("map", t => new HTMLMapElement(null, t));
        Register("mark", t => new HtmlElement(t));
        Register("marquee", t => new HTMLMarqueeElement(null, t));
        Register("menu", t => new HTMLMenuElement(null, t));
        Register("meta", t => new HTMLMetaElement(null, t));
        Register("meter", t => new HTMLMeterElement(null, t));
        Register("nav", t => new HtmlElement(t));
        Register("nobr", t => new HtmlElement(t));
        Register("noembed", t => new HtmlElement(t));
        Register("noframes", t => new HtmlElement(t));
        Register("noscript", t => new HtmlElement(t));
        Register("object", t => new HTMLObjectElement(null, t));
        Register("ol", t => new HTMLOListElement(null, t));
        Register("optgroup", t => new HTMLOptGroupElement(null, t));
        Register("option", t => new HTMLOptionElement(null, t));
        Register("output", t => new HTMLOutputElement(null, t));
        Register("p", t => new HTMLParagraphElement(null, t));
        Register("param", t => new HTMLParamElement(null, t));
        Register("picture", t => new HTMLPictureElement(null, t));
        Register("plaintext", t => new HtmlElement(t));
        Register("pre", t => new HTMLPreElement(null, t));
        Register("progress", t => new HTMLProgressElement(null, t));
        Register("q", t => new HTMLQuoteElement(null, t));
        Register("rp", t => new HtmlElement(t));
        Register("rt", t => new HtmlElement(t));
        Register("ruby", t => new HtmlElement(t));
        Register("s", t => new HtmlElement(t));
        Register("samp", t => new HtmlElement(t));
        Register("script", t => new HTMLScriptElement(null, t));
        Register("search", t => new HtmlElement(t));
        Register("section", t => new HtmlElement(t));
        Register("select", t => new HTMLSelectElement(null, t));
        Register("slot", t => new HTMLSlotElement(null, t));
        Register("small", t => new HtmlElement(t));
        Register("source", t => new HTMLSourceElement(null, t));
        Register("span", t => new HTMLSpanElement(null, t));
        Register("strike", t => new HtmlElement(t));
        Register("strong", t => new HtmlElement(t));
        Register("style", t => new HTMLStyleElement(null, t));
        Register("sub", t => new HtmlElement(t));
        Register("summary", t => new HtmlElement(t));
        Register("sup", t => new HtmlElement(t));
        Register("table", t => new HTMLTableElement(null, t));
        Register("tbody", t => new HTMLTableSectionElement(null, t));
        Register("td", t => new HTMLTableCellElement(null, t));
        Register("template", t => new HTMLTemplateElement(null, t));
        Register("textarea", t => new HTMLTextAreaElement(null, t));
        Register("tfoot", t => new HTMLTableSectionElement(null, t));
        Register("th", t => new HTMLTableCellElement(null, t));
        Register("thead", t => new HTMLTableSectionElement(null, t));
        Register("time", t => new HTMLTimeElement(null, t));
        Register("title", t => new HTMLTitleElement(null, t));
        Register("tr", t => new HTMLTableRowElement(null, t));
        Register("track", t => new HTMLTrackElement(null, t));
        Register("tt", t => new HtmlElement(t));
        Register("u", t => new HtmlElement(t));
        Register("ul", t => new HTMLUListElement(null, t));
        Register("var", t => new HtmlElement(t));
        Register("video", t => new HTMLVideoElement(null, t));
        Register("wbr", t => new HtmlElement(t));
        Register("xmp", t => new HTMLPreElement(null, t));
    }

    private static void Register(string tag, Constructor ctor) => _constructors[tag] = ctor;

    /// <summary>The interface each tag's element class is named for (HTML §4.1), read off the class
    /// the factory itself hands out so the tag→class table stays the only place that knows the
    /// answer, with the chain of interfaces it inherits: the page reads 'input instanceof
    /// HTMLInputElement' and 'Object.prototype.toString.call(input)' from this.</summary>
    private static Dictionary<string, string[]>? _interfaces;

    /// <summary>Built on first read: the tag table is filled by the static constructor, and a field
    /// initializer would run before it.</summary>
    public static Dictionary<string, string[]> Interfaces => _interfaces ??= BuildInterfaces();

    private static string Normalize(System.Type type)
    {
        var name = type.Name;
        if (name == nameof(HtmlElement)) return "HTMLElement";
        return name;
    }

    /// <summary>The interfaces an element of this tag answers, most general first: the chain a
    /// wrapper is stamped with, ending at the tag's own interface.</summary>
    private static string[] ChainFor(string interfaceName)
    {
        var root = new[] { "Object", "EventTarget", "Node", "Element" };
        if (interfaceName is "SVGElement" or "MathMLElement") return root;
        if (interfaceName == "SVGSVGElement") return root.Append("SVGElement").ToArray();
        var html = root.Append("HTMLElement").ToArray();
        return interfaceName is "HTMLAudioElement" or "HTMLVideoElement" or "HTMLTrackElement"
            ? html.Append("HTMLMediaElement").ToArray()
            : html;
    }

    private static Dictionary<string, string[]> BuildInterfaces()
    {
        var found = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var entry in _constructors)
        {
            string name;
            try { name = Normalize(entry.Value(entry.Key).GetType()); }
            catch { continue; }
            if (!found.ContainsKey(name)) found[name] = ChainFor(name);
        }
        // The generic element and the unknown one are interfaces of their own whether or not a tag
        // happened to be registered with them, and a page checks both.
        found.TryAdd("HTMLElement", ChainFor("HTMLElement"));
        found.TryAdd("HTMLUnknownElement", ChainFor("HTMLUnknownElement"));
        found.TryAdd("SVGElement", ChainFor("SVGElement"));
        found.TryAdd("SVGSVGElement", ChainFor("SVGSVGElement"));
        found.TryAdd("MathMLElement", ChainFor("MathMLElement"));
        return found;
    }

    /// <summary>The interface name a page reads an element of this tag as. A tag the table does not
    /// know is an unknown element, which is what the factory builds for it.</summary>
    public static string InterfaceNameFor(string localName)
    {
        var lower = localName.ToLowerInvariant();
        if (_constructors.TryGetValue(lower, out var ctor))
        {
            try { return Normalize(ctor(lower).GetType()); } catch { }
        }
        return lower.Length > 0 && lower[0] >= 'a' && lower[0] <= 'z' && lower.Contains('-')
            ? "HTMLElement" : "HTMLUnknownElement";
    }

    /// <summary>Creates the appropriate element class for the given tag name.</summary>
    public static HtmlElement Create(string tagName)
    {
        var lower = tagName.ToLowerInvariant();
        if (_constructors.TryGetValue(lower, out var ctor))
            return ctor(lower);
        return new HTMLUnknownElement(null, lower);
    }

    /// <summary>The SVG namespace. An element AngleSharp built inside an inline <c>&lt;svg&gt;</c>
    /// carries this, not the HTML one, and the whole SVG surface keys on it: presentation attributes
    /// become CSS declarations, the casing rules differ, and namespace selectors match.</summary>
    public const string SvgNamespace = "http://www.w3.org/2000/svg";

    /// <summary>Creates an element preserving the namespace the parser gave it. HTML keeps its
    /// defaults; an SVG element is recorded in the SVG namespace and its tag name is the lowercase
    /// local name (HTML §4.8.2: inline SVG is foreign content, and its adjusted tag name is lowercase
    /// — measured: 'rect.tagName' is 'rect', not 'RECT').</summary>
    public static HtmlElement Create(string tagName, string? namespaceUri)
    {
        var el = Create(tagName);
        if (namespaceUri == SvgNamespace)
        {
            el.NamespaceUri = SvgNamespace;
            el.TagName = tagName.ToLowerInvariant();
        }
        return el;
    }

    /// <summary>HTML §4.13.2: ':defined' matches a known HTML element. A tag the parser built as an
    /// HTMLUnknownElement (measured: a <code>&lt;unknown-el&gt;</code>) does not match it — the
    /// reference only answers true for tags that name a real interface.</summary>
    public static bool IsKnown(string tagName)
        => _constructors.ContainsKey(tagName.ToLowerInvariant());
}